using System.Xml.Linq;
using Moq.Contrib.HttpClient;

namespace Reaparr.IntegrationTests;

public class RefreshLibraryMediaEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldFullyRefreshLibraryMedia_WhenPlexLibraryIsOfTypeMovieAndCommandIsSent()
    {
        // Arrange
        var seed = new Seed(8932);
        const int serverCount = 1;
        const int libraryCount = 1;
        const int movieCount = 50;
        const int roleCount = 2;
        const int genreCount = 1;
        const int countryCount = 1;
        using var container = await CreateContainer(seed, config =>
        {
            config.HttpClientOptions = (x, _) =>
            {
                x.SetupIdentityRequest(seed);
            };

            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 0;
                x.RadarrIntegrationCount = 1;
            };

            config.BaseMockHttpClientOptions = x =>
            {
                x.GenerateFromDatabase = true;
                x.PlexServerAccessCount = serverCount;
                x.MovieLibraryCount = libraryCount;
                x.MoviesPerLibraryCount = movieCount;
                x.RolePerMediaItemCount = roleCount;
                x.CountriesPerMediaItemCount = countryCount;
                x.GenrePerMediaItemCount = genreCount;
            };
        });

        // The only account must be able to sync shared media that the indexer can offer.
        await container.DbContext.PlexAccountServers.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.IsServerOwned, false),
            CancellationToken
        );
        await container.DbContext.PlexAccountLibraries.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.IsLibraryOwned, false),
            CancellationToken
        );
        var plexLibrary = await container.DbContext.PlexLibraries.SingleAsync(CancellationToken);
        (await container.DbContext.LibrarySyncJobQueues.ToListAsync(CancellationToken)).ShouldBeEmpty();
        var radarrIntegration = await container.DbContext.RadarrIntegrations.SingleAsync(CancellationToken);
        var rssUrl =
            $"/api/public/integrations/{radarrIntegration.Id}/indexer/api?t=search&cat=2000&limit=100&offset=0&apikey={radarrIntegration.TorznabApiKey}";

        // Act
        var client = container.GetApiClient();
        await client.SignIn();
        (await GetRssTotal(client, rssUrl)).ShouldBe(0);

        var testResult = await client.POSTAsync<
            RefreshLibraryMediaEndpoint,
            RefreshLibraryMediaEndpointRequest,
            ResultDTO<LibrarySyncJobQueueDTO>
        >(new RefreshLibraryMediaEndpointRequest() { PlexLibraryId = plexLibrary.Id });

        // Assert
        var result = testResult.Result;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.PlexLibraryId.ShouldBe(plexLibrary.Id);
        result.Value.PlexServerId.ShouldBe(plexLibrary.PlexServerId);
        new[] { LibrarySyncJobStatus.Queued, LibrarySyncJobStatus.Processing }.ShouldContain(result.Value.Status);
        result.Value.StartedAt.HasValue.ShouldBe(result.Value.Status == LibrarySyncJobStatus.Processing);
        result.Value.CompletedAt.ShouldBeNull();
        result.Value.ErrorMessage.ShouldBeNull();
        result.Value.IsServerOffline.ShouldBeFalse();
        testResult.Response.StatusCode.ShouldBe(HttpStatusCode.OK);

        // AwaitScheduler can observe an idle scheduler before the queued library job starts.
        await WaitForDatabaseConditionAsync(
            async () =>
            {
                using var context = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
                return await context.LibrarySyncJobQueues.AnyAsync(
                    x => x.PlexLibraryId == plexLibrary.Id && x.Status == LibrarySyncJobStatus.Completed,
                    CancellationToken
                );
            },
            maxRetries: 60,
            delayMs: 200
        );

        // Verify the library was refreshed
        using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var completed = await dbContext.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        completed.PlexServerId.ShouldBe(plexLibrary.PlexServerId);
        completed.PlexLibraryId.ShouldBe(plexLibrary.Id);
        completed.CreatedAt.ShouldBe(result.Value.CreatedAt);
        completed.Priority.ShouldBe(1);
        result.Value.Priority.ShouldBe(completed.Priority);
        completed.Status.ShouldBe(LibrarySyncJobStatus.Completed);
        completed.StartedAt.ShouldNotBeNull();
        completed.CompletedAt.ShouldNotBeNull();
        completed.ErrorMessage.ShouldBeNull();
        completed.IsServerOffline.ShouldBeFalse();
        completed.ForceMediaRefresh.ShouldBeFalse();
        var refreshedLibrary = await dbContext
            .PlexLibraries.Include(x => x.Movies)
            .FirstOrDefaultAsync(x => x.Id == plexLibrary.Id, CancellationToken);

        refreshedLibrary.ShouldNotBeNull();
        refreshedLibrary.MovieCount.ShouldBe(movieCount);
        refreshedLibrary.Movies.Count.ShouldBe(movieCount);
        refreshedLibrary.SyncedAt.ShouldNotBeNull();
        refreshedLibrary.ActorsCount.ShouldBeGreaterThan(0);
        refreshedLibrary.ActorsCount.ShouldBeLessThanOrEqualTo(roleCount * movieCount);
        refreshedLibrary.GenresCount.ShouldBeGreaterThan(0);
        refreshedLibrary.GenresCount.ShouldBeLessThanOrEqualTo(genreCount * movieCount);
        refreshedLibrary.CountriesCount.ShouldBeGreaterThan(0);
        refreshedLibrary.CountriesCount.ShouldBeLessThanOrEqualTo(countryCount * movieCount);

        var movieActorCount = await dbContext.PlexMovieActors.CountAsync(CancellationToken);
        movieActorCount.ShouldBe(roleCount * movieCount);

        var genreMovieCount = await dbContext.PlexMovieGenres.CountAsync(CancellationToken);
        genreMovieCount.ShouldBe(genreCount * movieCount);

        var countryMovieCount = await dbContext.PlexMovieCountries.CountAsync(CancellationToken);
        countryMovieCount.ShouldBe(countryCount * movieCount);

        // Verify media data
        var movies = await dbContext.PlexMovies.IncludeMediaData().ToListAsync(CancellationToken);
        movies.ShouldNotBeEmpty();
        movies.Count.ShouldBe(movieCount);

        var mediaList = movies.SelectMany(x => x.MediaDataList).ToList();
        mediaList.Count.ShouldBeGreaterThanOrEqualTo(movieCount);
        (await GetRssTotal(client, rssUrl)).ShouldBe(mediaList.Count);
    }

    [Test]
    public async Task ShouldFullyRefreshLibraryMedia_WhenPlexLibraryIsOfTypeTvShowAndCommandIsSent()
    {
        // Arrange
        var seed = new Seed(8932);
        const int serverCount = 1;
        const int libraryCount = 1;
        const int tvShowCount = 20;
        const int seasonCount = 2;
        const int episodeCount = 4;
        const int roleCount = 2;
        const int genreCount = 1;
        const int countryCount = 1;
        const int totalEpisodeCount = tvShowCount * seasonCount * episodeCount;

        using var container = await CreateContainer(seed, config =>
        {
            config.HttpClientOptions = (x, _) => x.SetupIdentityRequest(seed);

            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexTvShowLibraryCount = 1;
                x.TvShowCount = 0;
                x.SonarrIntegrationCount = 1;
            };

            config.BaseMockHttpClientOptions = x =>
            {
                x.GenerateFromDatabase = true;
                x.PlexServerAccessCount = serverCount;
                x.TvShowLibraryCount = libraryCount;
                x.TvShowsPerLibraryCount = tvShowCount;
                x.SeasonsPerTvShowCount = seasonCount;
                x.EpisodesPerSeasonCount = episodeCount;
                x.RolePerMediaItemCount = roleCount;
                x.CountriesPerMediaItemCount = countryCount;
                x.GenrePerMediaItemCount = genreCount;
            };
        });

        // The only account must be able to sync shared media that the indexer can offer.
        await container.DbContext.PlexAccountServers.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.IsServerOwned, false),
            CancellationToken
        );
        await container.DbContext.PlexAccountLibraries.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.IsLibraryOwned, false),
            CancellationToken
        );
        var plexLibrary = await container.DbContext.PlexLibraries.SingleAsync(CancellationToken);
        (await container.DbContext.LibrarySyncJobQueues.ToListAsync(CancellationToken)).ShouldBeEmpty();
        var sonarrIntegration = await container.DbContext.SonarrIntegrations.SingleAsync(CancellationToken);
        var rssUrl =
            $"/api/public/integrations/{sonarrIntegration.Id}/indexer/api?t=tvsearch&cat=5000&limit=100&offset=0&apikey={sonarrIntegration.TorznabApiKey}";

        // Act
        var client = container.GetApiClient();
        await client.SignIn();
        (await GetRssTotal(client, rssUrl)).ShouldBe(0);

        var testResult = await client.POSTAsync<
            RefreshLibraryMediaEndpoint,
            RefreshLibraryMediaEndpointRequest,
            ResultDTO<LibrarySyncJobQueueDTO>
        >(new RefreshLibraryMediaEndpointRequest { PlexLibraryId = plexLibrary.Id });

        // Assert
        var result = testResult.Result;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.PlexLibraryId.ShouldBe(plexLibrary.Id);
        result.Value.PlexServerId.ShouldBe(plexLibrary.PlexServerId);
        new[] { LibrarySyncJobStatus.Queued, LibrarySyncJobStatus.Processing }.ShouldContain(result.Value.Status);
        result.Value.StartedAt.HasValue.ShouldBe(result.Value.Status == LibrarySyncJobStatus.Processing);
        result.Value.CompletedAt.ShouldBeNull();
        result.Value.ErrorMessage.ShouldBeNull();
        result.Value.IsServerOffline.ShouldBeFalse();
        testResult.Response.StatusCode.ShouldBe(HttpStatusCode.OK);

        // AwaitScheduler can observe an idle scheduler before the queued library job starts.
        await WaitForDatabaseConditionAsync(
            async () =>
            {
                using var context = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
                return await context.LibrarySyncJobQueues.AnyAsync(
                    x => x.PlexLibraryId == plexLibrary.Id && x.Status == LibrarySyncJobStatus.Completed,
                    CancellationToken
                );
            },
            maxRetries: 60,
            delayMs: 200
        );

        // Verify the library was refreshed
        using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var completed = await dbContext.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        completed.PlexServerId.ShouldBe(plexLibrary.PlexServerId);
        completed.PlexLibraryId.ShouldBe(plexLibrary.Id);
        completed.CreatedAt.ShouldBe(result.Value.CreatedAt);
        completed.Priority.ShouldBe(2);
        result.Value.Priority.ShouldBe(completed.Priority);
        completed.Status.ShouldBe(LibrarySyncJobStatus.Completed);
        completed.StartedAt.ShouldNotBeNull();
        completed.CompletedAt.ShouldNotBeNull();
        completed.ErrorMessage.ShouldBeNull();
        completed.IsServerOffline.ShouldBeFalse();
        completed.ForceMediaRefresh.ShouldBeFalse();
        var refreshedLibrary = await dbContext
            .PlexLibraries.Include(x => x.TvShows)
                .ThenInclude(x => x.Seasons)
                    .ThenInclude(x => x.Episodes)
            .FirstOrDefaultAsync(x => x.Id == plexLibrary.Id, CancellationToken);

        refreshedLibrary.ShouldNotBeNull();
        refreshedLibrary.TvShowCount.ShouldBe(tvShowCount);
        refreshedLibrary.EpisodeCount.ShouldBe(totalEpisodeCount);
        refreshedLibrary.TvShows.Count.ShouldBe(tvShowCount);
        refreshedLibrary.TvShows.Sum(x => x.Seasons.Count).ShouldBe(tvShowCount * seasonCount);
        refreshedLibrary.TvShows.Sum(x => x.Seasons.Sum(s => s.Episodes.Count)).ShouldBe(totalEpisodeCount);
        refreshedLibrary.SyncedAt.ShouldNotBeNull();
        refreshedLibrary.ActorsCount.ShouldBeGreaterThan(0);
        refreshedLibrary.GenresCount.ShouldBeGreaterThan(0);
        refreshedLibrary.CountriesCount.ShouldBeGreaterThan(0);

        var tvShowActorCount = await dbContext.PlexTvShowActors.CountAsync(CancellationToken);
        tvShowActorCount.ShouldBe(roleCount * tvShowCount);

        var genreTvShowCount = await dbContext.PlexTvShowGenres.CountAsync(CancellationToken);
        genreTvShowCount.ShouldBe(genreCount * tvShowCount);

        var countryTvShowCount = await dbContext.PlexTvShowCountries.CountAsync(CancellationToken);
        countryTvShowCount.ShouldBe(countryCount * tvShowCount);

        // Verify media data
        var episodes = await dbContext.PlexTvShowEpisodes.IncludeMediaData().ToListAsync(CancellationToken);
        episodes.ShouldNotBeEmpty();
        episodes.Count.ShouldBe(totalEpisodeCount);

        var mediaList = episodes.SelectMany(x => x.MediaDataList).ToList();
        mediaList.Count.ShouldBeGreaterThanOrEqualTo(totalEpisodeCount);
        (await GetRssTotal(client, rssUrl)).ShouldBe(mediaList.Count);
    }

    [Test]
    [Arguments("owner-only")]
    [Arguments("shared")]
    [Arguments("revoked")]
    [Arguments("disabled")]
    public async Task ShouldUseCurrentLibraryGrantsAcrossTheEntireTvRefresh(string scenario)
    {
        // Arrange
        var seed = new Seed(8933);
        using var container = await CreateContainer(seed, config =>
        {
            config.HttpClientOptions = (http, _) => http.SetupIdentityRequest(seed);
            config.DatabaseOptions = database =>
            {
                database.PlexAccountCount = 2;
                database.PlexServerCount = 1;
                database.PlexTvShowLibraryCount = 1;
                database.PlexMovieLibraryCount = 1;
                database.TvShowCount = 1;
                database.TvShowSeasonCount = 1;
                database.TvShowEpisodeCount = 1;
            };
        });
        var contexts = container.Resolve<IReaparrDbContextFactory>();
        using var db = await contexts.CreateAsync();
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var owner = accounts[0];
        var secondary = accounts[1];
        var libraries = await db.PlexLibraries.ToListAsync(CancellationToken);
        var library = libraries.Single(x => x.Type == PlexMediaType.TvShow);
        var section = library.ToPlexApiDTO();
        var previousEpisode = await db.PlexTvShowEpisodes.SingleAsync(CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == secondary.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsMain, false), CancellationToken);
        await db.PlexAccountServers.ExecuteUpdateAsync(
            update =>
                update
                    .SetProperty(x => x.AuthToken, x => x.PlexAccountId == owner.Id ? "owner" : "secondary")
                    .SetProperty(x => x.IsServerOwned, x => x.PlexAccountId == owner.Id),
            CancellationToken
        );
        await db
            .PlexAccountLibraries.Where(x => x.PlexAccountId == secondary.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsLibraryOwned, false), CancellationToken);
        if (scenario != "shared")
        {
            var removed = await db
                .PlexAccountLibraries.Where(x => x.PlexAccountId == secondary.Id && x.PlexLibraryId == library.Id)
                .ExecuteDeleteAsync(CancellationToken);
            removed.ShouldBe(1);
        }

        var show = FakePlexApiData.GetMediaMetaDataMetadata(seed, PlexMediaType.TvShow).Generate();
        var season = FakePlexApiData.GetMediaMetaDataMetadata(seed, PlexMediaType.Season).Generate();
        season.SetParentValues(show);
        var episode = FakePlexApiData.GetMediaMetaDataMetadata(seed, PlexMediaType.Episode).Generate();
        episode.SetParentValues(season);
        episode.SetGrandparentValues(show);
        var requests = new List<(string Token, string Type, bool Count)>();
        var http = container.Resolve<Mock<HttpMessageHandler>>();
        http.SetupRequest(HttpMethod.Get, request => request.RequestUri!.AbsolutePath == "/library/sections/all")
            .Returns(
                async (HttpRequestMessage request, CancellationToken ct) =>
                {
                    var token = request.Headers.GetValues("X-Plex-Token").Single();
                    requests.Add((token, "sections", false));
                    var response = FakePlexApiData.GetAllLibrariesResponse(HttpStatusCode.OK, seed, request).Object!;
                    var visible = libraries
                        .Where(x => token == "owner" || scenario == "shared" || x.Id != library.Id)
                        .ToList();
                    response.MediaContainer!.Directory = visible.ToPlexApiDTO();
                    response.MediaContainer.Size = response.MediaContainer.TotalSize = visible.Count;
                    if (scenario is "revoked" or "disabled")
                    {
                        using var updateDb = await contexts.CreateAsync();
                        if (scenario == "revoked")
                            await updateDb
                                .PlexAccountLibraries.Where(x => x.PlexLibraryId == library.Id)
                                .ExecuteDeleteAsync(ct);
                        else
                            await updateDb
                                .PlexAccounts.Where(x => x.Id == owner.Id)
                                .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsEnabled, false), ct);
                    }
                    return response.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            );
        http.SetupRequest(HttpMethod.Get, request =>
                request.RequestUri!.AbsolutePath == $"/library/sections/{library.Key}/all"
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    var query = request.ParseQueryToDictionary();
                    var type = query["type"];
                    var count = query["X-Plex-Container-Size"] == "0";
                    requests.Add((request.Headers.GetValues("X-Plex-Token").Single(), type, count));
                    var response = FakePlexApiData.GetLibrarySectionsAllResponseBody(seed, section);
                    var item = type switch
                    {
                        "2" => show,
                        "3" => season,
                        "4" => episode,
                        _ => throw new InvalidOperationException(type),
                    };
                    response.MediaContainer!.Metadata = count ? [] : [item];
                    response.MediaContainer.Offset = 0;
                    response.MediaContainer.Size = count ? 0 : 1;
                    response.MediaContainer.TotalSize = 1;
                    return response.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            );
        var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var refresh = await client.POSTAsync<
            RefreshLibraryMediaEndpoint,
            RefreshLibraryMediaEndpointRequest,
            ResultDTO<LibrarySyncJobQueueDTO>
        >(
            new RefreshLibraryMediaEndpointRequest
            {
                PlexLibraryId = library.Id,
                ForceLibrarySync = true,
                ForceMediaRefresh = true,
            }
        );

        // Assert
        refresh.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        refresh.Result.IsSuccess.ShouldBeTrue();
        refresh.Result.Errors.ShouldBeEmpty();
        refresh.Result.Value!.PlexLibraryId.ShouldBe(library.Id);
        refresh.Result.Value.PlexServerId.ShouldBe(library.PlexServerId);
        await WaitForDatabaseConditionAsync(
            async () =>
            {
                using var context = await contexts.CreateAsync();
                return await context.LibrarySyncJobQueues.AnyAsync(
                    x => x.PlexLibraryId == library.Id && x.CompletedAt != null,
                    CancellationToken
                );
            },
            maxRetries: 60,
            delayMs: 200
        );
        using var after = await contexts.CreateAsync();
        var queue = await after.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        var catalog = await after
            .PlexLibraries.Include(x => x.TvShows)
                .ThenInclude(x => x.Seasons)
                    .ThenInclude(x => x.Episodes)
            .SingleAsync(x => x.Id == library.Id, CancellationToken);
        var expectedToken = scenario == "shared" ? "secondary" : "owner";
        requests.ShouldNotBeEmpty(queue.ErrorMessage);
        requests[0].ShouldBe((expectedToken, "sections", false));
        if (scenario is "revoked" or "disabled")
        {
            requests.Count.ShouldBe(1);
            queue.Status.ShouldBe(LibrarySyncJobStatus.Failed);
            queue.ErrorMessage!.ShouldContain("No authorized Plex account");
            catalog.SyncedAt.ShouldBe(library.SyncedAt);
            catalog.TvShows.Single().Seasons.Single().Episodes.Single().Id.ShouldBe(previousEpisode.Id);
            return;
        }

        queue.Status.ShouldBe(LibrarySyncJobStatus.Completed, queue.ErrorMessage);
        queue.ForceMediaRefresh.ShouldBeFalse();
        requests.ShouldAllBe(x => x.Token == expectedToken);
        requests
            .Skip(1)
            .Select(x => (x.Type, x.Count))
            .Order()
            .ShouldBe([
                ("2", false),
                ("2", true),
                ("2", true),
                ("3", false),
                ("3", true),
                ("3", true),
                ("4", false),
                ("4", true),
                ("4", true),
            ]);
        var storedShow = catalog.TvShows.Single();
        storedShow.PlexApiRatingKey.ShouldBe(int.Parse(show.RatingKey!));
        var storedSeason = storedShow.Seasons.Single();
        storedSeason.PlexApiRatingKey.ShouldBe(int.Parse(season.RatingKey!));
        storedSeason.Episodes.Single().PlexApiRatingKey.ShouldBe(int.Parse(episode.RatingKey!));
    }

    private async Task<int> GetRssTotal(HttpClient client, string url)
    {
        var response = await client.GetAsync(url, CancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue();
        var xml = await response.Content.ReadAsStringAsync(CancellationToken);
        var channel = XDocument.Parse(xml).Root!.Element("channel")!;
        var metadata = channel.Elements().Single(x => x.Name.LocalName == "response");
        return int.Parse(metadata.Attribute("total")!.Value);
    }
}
