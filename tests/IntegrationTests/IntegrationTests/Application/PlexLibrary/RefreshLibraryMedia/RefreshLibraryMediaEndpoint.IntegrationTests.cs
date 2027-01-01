using System.Xml.Linq;
using Moq.Contrib.HttpClient;

namespace Reaparr.IntegrationTests;

public class RefreshLibraryMediaEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldNotReturnHistoricalAdmission_WhenLibraryAccessWasRevoked()
    {
        var seed = new Seed(8933);
        using var container = await CreateContainer(seed, config =>
        {
            config.HttpClientOptions = (x, _) => x.SetupIdentityRequest(seed);
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexMovieLibraryCount = 1;
            };
        });
        var client = container.GetApiClient();
        await client.SignIn();
        var db = container.DbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var createdAt = new DateTime(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexLibraryId = library.Id,
                PlexServerId = library.PlexServerId,
                Priority = 1,
                Status = LibrarySyncJobStatus.Cancelled,
                CreatedAt = createdAt,
                CompletedAt = createdAt.AddMinutes(1),
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        (
            await db
                .PlexAccountLibraries.Where(x => x.PlexLibraryId == library.Id)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);

        var response = await client.POSTAsync<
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

        response.Response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var result = await response.Response.Deserialize<object>();
        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe((int)HttpStatusCode.NotFound);
        result.Errors.Single().Metadata[ResultExtensions.StatusCodeName].ShouldBe((int)HttpStatusCode.NotFound);
        result.Value.ShouldBeNull();
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var retained = await after.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        (retained.PlexLibraryId, retained.PlexServerId).ShouldBe((library.Id, library.PlexServerId));
        retained.Status.ShouldBe(LibrarySyncJobStatus.Cancelled);
        retained.CreatedAt.ShouldBe(createdAt);
        retained.CompletedAt.ShouldBe(createdAt.AddMinutes(1));
        retained.ForceMediaRefresh.ShouldBeFalse();
        var unchanged = await after.PlexLibraries.SingleAsync(CancellationToken);
        unchanged.Outdated.ShouldBe(library.Outdated);
        unchanged.SyncedAt.ShouldBe(library.SyncedAt);
    }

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
            .ShouldBe([("2", false), ("2", true), ("3", false), ("3", true), ("4", false), ("4", true)]);
        var storedShow = catalog.TvShows.Single();
        storedShow.PlexApiRatingKey.ShouldBe(int.Parse(show.RatingKey!));
        var storedSeason = storedShow.Seasons.Single();
        storedSeason.PlexApiRatingKey.ShouldBe(int.Parse(season.RatingKey!));
        storedSeason.Episodes.Single().PlexApiRatingKey.ShouldBe(int.Parse(episode.RatingKey!));
    }

    [Test]
    public async Task ShouldRemoveQueuedAndRunningSyncsAndFinishNextLibrary_WhenLibrariesAreDisabled()
    {
        // Arrange
        var seed = new Seed(8935);
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = database =>
            {
                database.PlexAccountCount = 1;
                database.PlexServerCount = 1;
                database.PlexMovieLibraryCount = 3;
                database.MovieCount = 0;
            };
            config.BaseMockHttpClientOptions = plex =>
            {
                plex.GenerateFromDatabase = true;
                plex.MoviesPerLibraryCount = 2;
            };
            config.HttpClientOptions = (http, _) => http.SetupIdentityRequest(seed);
        });
        var contexts = container.Resolve<IReaparrDbContextFactory>();
        using var db = await contexts.CreateAsync();
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var running = libraries[0];
        var queued = libraries[1];
        var next = libraries[2];
        libraries.ShouldAllBe(x => x.PlexServerId == running.PlexServerId && x.IsEnabled);
        using var client = container.GetApiClient();
        await client.SignIn();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = container.Resolve<Mock<HttpMessageHandler>>();
        http.SetupRequest(HttpMethod.Get, request =>
                request.RequestUri!.AbsolutePath == $"/library/sections/{running.Key}/all"
                && request.ParseQueryToDictionary()["X-Plex-Container-Size"] != "0"
            )
            .Returns(
                (HttpRequestMessage _, CancellationToken ct) =>
                {
                    started.TrySetResult(ct);
                    return page.Task.WaitAsync(ct);
                }
            );
        var executor = container.Resolve<ICommandExecutor>();
        try
        {
            var first = await executor.Send(
                new QueueLibrarySyncJobCommand([running.Id], ForceLibrarySync: true),
                CancellationToken
            );
            first.IsSuccess.ShouldBeTrue();
            first.Errors.Count.ShouldBe(0);
            var requestToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            var pending = await executor.Send(
                new QueueLibrarySyncJobCommand([queued.Id, next.Id], ForceLibrarySync: true),
                CancellationToken
            );
            pending.IsSuccess.ShouldBeTrue();
            pending.Errors.Count.ShouldBe(0);
            var jobs = await db.LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
            jobs.Select(x => (x.PlexLibraryId, x.Status))
                .ShouldBe([
                    (running.Id, LibrarySyncJobStatus.Processing),
                    (queued.Id, LibrarySyncJobStatus.Queued),
                    (next.Id, LibrarySyncJobStatus.Queued),
                ]);

            // Act
            foreach (var library in new[] { queued, running })
            {
                requestToken.IsCancellationRequested.ShouldBeFalse();
                var disable = await client.PUTAsync<
                    SetLibraryEnabledEndpoint,
                    SetLibraryEnabledRequest,
                    ResultDTO<PlexLibraryDTO>
                >(new SetLibraryEnabledRequest { PlexLibraryId = library.Id, IsEnabled = false });
                disable.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
                disable.Result.IsSuccess.ShouldBeTrue();
                disable.Result.Errors.Count.ShouldBe(0);
                var disabled = disable.Result.Value.ShouldNotBeNull();
                (disabled.Id, disabled.IsEnabled).ShouldBe((library.Id, false));
                using var current = await contexts.CreateAsync();
                (
                    await current
                        .LibrarySyncJobQueues.Where(x => x.PlexLibraryId == library.Id)
                        .ToListAsync(CancellationToken)
                ).ShouldBeEmpty();
            }

            // Assert
            requestToken.IsCancellationRequested.ShouldBeTrue();
            var key = LibrarySyncJob.GetJobKey(running.PlexServerId, running.Id, jobs[0].CreatedAt);
            (await container.BackgroundJobScheduler.IsJobScheduledOrExecuting(key, CancellationToken)).ShouldBeFalse();
            await WaitForDatabaseConditionAsync(async () =>
            {
                using var current = await contexts.CreateAsync();
                return await current.LibrarySyncJobQueues.AnyAsync(
                    x => x.PlexLibraryId == next.Id && x.CompletedAt != null,
                    CancellationToken
                );
            });
            using var after = await contexts.CreateAsync();
            var completed = await after.LibrarySyncJobQueues.SingleAsync(CancellationToken);
            (completed.PlexLibraryId, completed.CreatedAt, completed.Status).ShouldBe(
                (next.Id, jobs[2].CreatedAt, LibrarySyncJobStatus.Completed),
                completed.ErrorMessage
            );
            (await after.PlexLibraries.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([next.Id]);
            (await after.PlexMovies.Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)).ShouldBe([
                next.Id,
                next.Id,
            ]);
            http.Invocations.SelectMany(call => call.Arguments)
                .OfType<HttpRequestMessage>()
                .Where(request => request.RequestUri!.AbsolutePath == $"/library/sections/{queued.Key}/all")
                .ShouldBeEmpty();
        }
        finally
        {
            page.TrySetCanceled(CancellationToken);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldUseNewRefreshMode_WhenQueuedFullResetWasCancelled(bool requestFullAgain)
    {
        // Arrange
        var seed = new Seed(8934);
        var notifications = new Mock<INotificationIntegration>();
        notifications.Setup(x => x.SetupAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Result.Ok());
        notifications.Setup(x => x.StopAsync(CancellationToken.None)).ReturnsAsync(Result.Ok());
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = database =>
            {
                database.PlexAccountCount = 1;
                database.PlexServerCount = 1;
                database.PlexMovieLibraryCount = 2;
                database.MovieCount = 0;
            };
            config.BaseMockHttpClientOptions = plex =>
            {
                plex.GenerateFromDatabase = true;
                plex.MoviesPerLibraryCount = 2;
            };
            config.HttpClientOptions = (http, _) => http.SetupIdentityRequest(seed);
            config.OverrideServices = builder =>
                builder.RegisterInstance(notifications.Object).As<INotificationIntegration>();
        });
        var contexts = container.Resolve<IReaparrDbContextFactory>();
        using var db = await contexts.CreateAsync();
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var library = libraries[0];
        var busy = libraries[1];
        busy.PlexServerId.ShouldBe(library.PlexServerId);
        var prime = await container
            .Resolve<ICommandExecutor>()
            .Send(new RefreshLibraryMediaCommand(library.Id), CancellationToken);
        prime.IsSuccess.ShouldBeTrue();
        prime.Errors.Count.ShouldBe(0);
        var before = await db
            .PlexMovies.OrderBy(x => x.PlexApiRatingKey)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.PlexApiRatingKey,
                x.Id,
            })
            .ToListAsync(CancellationToken);
        before.Count.ShouldBe(2);
        before.ShouldAllBe(x => x.PlexLibraryId == library.Id);
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexLibraryId = busy.Id,
                PlexServerId = busy.PlexServerId,
                Priority = 1,
                CreatedAt = DateTime.UtcNow,
                Status = LibrarySyncJobStatus.Processing,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        var full = new RefreshLibraryMediaEndpointRequest
        {
            PlexLibraryId = library.Id,
            ForceLibrarySync = true,
            ForceMediaRefresh = true,
        };
        var queued = await client.POSTAsync<
            RefreshLibraryMediaEndpoint,
            RefreshLibraryMediaEndpointRequest,
            ResultDTO<LibrarySyncJobQueueDTO>
        >(full);
        queued.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        queued.Result.IsSuccess.ShouldBeTrue();
        queued.Result.Errors.Count.ShouldBe(0);
        var admission = queued.Result.Value.ShouldNotBeNull();
        (admission.PlexServerId, admission.PlexLibraryId, admission.Status).ShouldBe(
            (library.PlexServerId, library.Id, LibrarySyncJobStatus.Queued)
        );
        var pending = db.LibrarySyncJobQueues.Where(x => x.PlexLibraryId == library.Id);
        (await pending.SingleAsync(CancellationToken)).ForceMediaRefresh.ShouldBeTrue();
        var http = container.Resolve<Mock<HttpMessageHandler>>();
        var beforeCancel = http.Invocations.Count;

        // Act
        using var cancel = await client.DeleteAsync(
            $"{ApiRoutes.PlexLibraryController}/cancel/{library.Id}",
            CancellationToken
        );
        cancel.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cancelled = (await cancel.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken)).ShouldNotBeNull();
        cancelled.IsSuccess.ShouldBeTrue();
        cancelled.Errors.Count.ShouldBe(0);
        var stopped = await pending.SingleAsync(CancellationToken);
        (stopped.CreatedAt, stopped.Status, stopped.ForceMediaRefresh).ShouldBe(
            (admission.CreatedAt, LibrarySyncJobStatus.Cancelled, false)
        );
        (
            await db
                .LibrarySyncJobQueues.Where(x =>
                    x.PlexLibraryId == busy.Id && x.Status == LibrarySyncJobStatus.Processing
                )
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);
        var resumed = await client.POSTAsync<
            RefreshLibraryMediaEndpoint,
            RefreshLibraryMediaEndpointRequest,
            ResultDTO<LibrarySyncJobQueueDTO>
        >(full with { ForceMediaRefresh = requestFullAgain });

        // Assert
        resumed.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        resumed.Result.IsSuccess.ShouldBeTrue();
        resumed.Result.Errors.Count.ShouldBe(0);
        var next = resumed.Result.Value.ShouldNotBeNull();
        (next.PlexServerId, next.PlexLibraryId).ShouldBe((library.PlexServerId, library.Id));
        next.CreatedAt.ShouldNotBe(admission.CreatedAt);
        await WaitForDatabaseConditionAsync(async () =>
        {
            using var context = await contexts.CreateAsync();
            return await context.LibrarySyncJobQueues.AnyAsync(
                x => x.PlexLibraryId == library.Id && x.CreatedAt == next.CreatedAt && x.CompletedAt != null,
                CancellationToken
            );
        });
        var finished = await container.BackgroundJobScheduler.AwaitJobCompletion(
            LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, next.CreatedAt),
            CancellationToken
        );
        finished.IsSuccess.ShouldBeTrue();
        finished.Errors.Count.ShouldBe(0);
        using var after = await contexts.CreateAsync();
        var completed = await after.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        (completed.PlexLibraryId, completed.CreatedAt, completed.Status, completed.ForceMediaRefresh).ShouldBe(
            (library.Id, next.CreatedAt, LibrarySyncJobStatus.Completed, false),
            completed.ErrorMessage
        );
        var current = await after
            .PlexMovies.OrderBy(x => x.PlexApiRatingKey)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.PlexApiRatingKey,
                x.Id,
            })
            .ToListAsync(CancellationToken);
        if (requestFullAgain)
        {
            current
                .Select(x => (x.PlexLibraryId, x.PlexApiRatingKey))
                .ShouldBe(before.Select(x => (x.PlexLibraryId, x.PlexApiRatingKey)));
            current.Select(x => x.Id).Intersect(before.Select(x => x.Id)).ShouldBeEmpty();
        }
        else
            current.ShouldBe(before);
        var expected = requestFullAgain
            ? new CrudMoviesReport { CreatedMovies = 2, DeletedMovies = 2 }
            : new CrudMoviesReport { UnchangedMovies = 2 };
        notifications.Verify(x => x.TrackLibraryMediaChanged(new CrudMoviesReport { CreatedMovies = 2 }), Times.Once());
        notifications.Verify(x => x.TrackLibraryMediaChanged(expected), Times.Once());
        notifications.Verify(x => x.TrackLibraryMediaChanged(It.IsAny<CrudMoviesReport>()), Times.Exactly(2));
        notifications.Verify(x => x.TrackLibrarySyncStartedAsync(library.Id), Times.Once());
        notifications.Verify(x => x.TrackLibrarySyncCompletedAsync(library.Id), Times.Once());
        http.Invocations.Skip(beforeCancel)
            .SelectMany(call => call.Arguments)
            .OfType<HttpRequestMessage>()
            .Where(request => request.RequestUri!.AbsolutePath == $"/library/sections/{library.Key}/all")
            .Select(request => (request.Method, request.ParseQueryToDictionary()["X-Plex-Container-Size"] == "0"))
            .ShouldBe([(HttpMethod.Get, true), (HttpMethod.Get, false)]);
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
