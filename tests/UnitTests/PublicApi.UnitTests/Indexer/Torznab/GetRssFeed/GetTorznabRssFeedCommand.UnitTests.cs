using Reaparr.Settings.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.PublicAPI.UnitTests;

public class GetTorznabRssFeedCommandUnitTests : BaseCommandUnitTest<GetTorznabRssFeedCommand>
{
    public GetTorznabRssFeedCommandUnitTests()
    {
        Mock.Mock<INetworkSettings>().SetupGet(x => x.Url).Returns("http://localhost");
    }

    [Test]
    public async Task ShouldPageMoviesByCanonicalOrder_WhenCatalogIsUnchanged()
    {
        // Arrange
        await SetupDatabase(7631, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 5;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var expected = await IDbContext
            .PlexMovieData.OrderByDescending(x => x.PlexMovie!.AddedAt)
            .ThenByDescending(x => x.PlexMovie!.PlexServerId)
            .ThenByDescending(x => x.PlexMovie!.PlexApiRatingKey)
            .Select(x => !string.IsNullOrEmpty(x.GeneratedFilename) ? x.GeneratedFilename : x.OriginalFilename)
            .ToListAsync(CancellationToken);
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 3,
            Offset = 1,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Response.Offset.ShouldBe(1);
        result.Value.Channel.Response.Total.ShouldBe(expected.Count);
        result.Value.Channel.Items.Select(x => x.Title).ShouldBe(expected.Skip(1).Take(3));
        result.Value.Channel.Items.Select(x => x.Guid.Value).Distinct().Count().ShouldBe(3);
        result.Value.Channel.Items.All(x => x.Guid.Value != x.Link).ShouldBeTrue();
        result.Value.Channel.Items.All(x => x.Attributes.Any(a => a.Name == "size")).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnFinalAvailableMovie_WhenPageBeginsAtFinalItem()
    {
        // Arrange
        await SetupDatabase(7654, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 4;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var dbContext = IDbContext;
        var expected = await dbContext
            .PlexMovieData.OrderByDescending(x => x.PlexMovie!.AddedAt)
            .ThenByDescending(x => x.PlexMovie!.PlexServerId)
            .ThenByDescending(x => x.PlexMovie!.PlexApiRatingKey)
            .Select(x => !string.IsNullOrEmpty(x.GeneratedFilename) ? x.GeneratedFilename : x.OriginalFilename)
            .Skip(3)
            .SingleAsync(CancellationToken);
        var integration = (await dbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 1,
            Offset = 3,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Response.Offset.ShouldBe(3);
        result.Value.Channel.Response.Total.ShouldBe(4);
        result.Value.Channel.Items.Select(x => x.Title).ShouldBe([expected]);
    }

    [Test]
    public async Task ShouldReturnSameGuidAndPublicationDate_WhenFeedIsReadAgain()
    {
        // Arrange
        await SetupDatabase(7632, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
            config.SonarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.SonarrIntegrations.SingleAsync(CancellationToken)).Id.ToSonarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [5000],
            IncludeMovies = false,
            IncludeEpisodes = true,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var first = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);
        var second = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        first.IsSuccess.ShouldBeTrue();
        second.IsSuccess.ShouldBeTrue();
        first
            .Value.Channel.Items.Select(x => (x.Guid.Value, x.PubDate))
            .ShouldBe(second.Value.Channel.Items.Select(x => (x.Guid.Value, x.PubDate)));
        first.Value.Channel.Items.All(x => x.Attributes.Any(a => a.Name == "category")).ShouldBeTrue();
        first.Value.Channel.Items.All(x => x.Attributes.Any(a => a.Name == "season")).ShouldBeTrue();
        first.Value.Channel.Items.All(x => x.Attributes.Any(a => a.Name == "episode")).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldPageEpisodesGlobally_WhenMultipleLibrariesAreAccessible()
    {
        // Arrange
        await SetupDatabase(7652, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 2;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
            config.SonarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var dbContext = IDbContext;
        var episodeIds = await dbContext
            .PlexTvShowEpisodes.OrderBy(x => x.PlexLibraryId)
            .ThenBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        episodeIds.Count.ShouldBe(4);

        // Assign one deterministic timeline across both library branches so the expected page requires a global merge.
        var baseAddedAt = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < episodeIds.Count; i++)
        {
            var episodeId = episodeIds[i];
            var addedAt = baseAddedAt.AddMinutes(i);
            await dbContext
                .PlexTvShowEpisodes.Where(x => x.Id == episodeId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.AddedAt, addedAt), CancellationToken);
        }

        var expectedTitles = await dbContext
            .PlexTvShowEpisodeData.OrderByDescending(x => x.PlexTvShowEpisode!.AddedAt)
            .ThenByDescending(x => x.PlexTvShowEpisode!.PlexServerId)
            .ThenByDescending(x => x.PlexTvShowEpisode!.PlexApiRatingKey)
            .Select(x => !string.IsNullOrEmpty(x.GeneratedFilename) ? x.GeneratedFilename : x.OriginalFilename)
            .Skip(1)
            .Take(2)
            .ToListAsync(CancellationToken);
        var expectedTotal = await dbContext.PlexTvShowEpisodeData.CountAsync(CancellationToken);
        var integration = (await dbContext.SonarrIntegrations.SingleAsync(CancellationToken)).Id.ToSonarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.TV],
            IncludeMovies = false,
            IncludeEpisodes = true,
            Limit = 2,
            Offset = 1,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Response.Offset.ShouldBe(1);
        result.Value.Channel.Response.Total.ShouldBe(expectedTotal);
        result.Value.Channel.Items.Select(x => x.Title).ShouldBe(expectedTitles);
    }

    [Test]
    public async Task ShouldContinueFromKeysetCursor_WhenFirstParentBatchHasNoMatchingMedia()
    {
        // Arrange
        await SetupDatabase(7653, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 257;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var dbContext = IDbContext;

        // With 257 parents, the oldest movie is excluded from the first 256-row parent batch.
        // Making only that movie UHD proves the second keyset batch is queried and projected.
        var oldestMovieId = await dbContext
            .PlexMovies.OrderBy(x => x.AddedAt)
            .ThenBy(x => x.PlexServerId)
            .ThenBy(x => x.PlexApiRatingKey)
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);
        await dbContext.PlexMovieData.ExecuteUpdateAsync(
            setters =>
                setters
                    .SetProperty(x => x.Source, ReleaseSource.WebDl)
                    .SetProperty(x => x.VideoQuality, VideoQuality.SD),
            CancellationToken
        );
        await dbContext
            .PlexMovieData.Where(x => x.PlexMovieId == oldestMovieId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.VideoQuality, VideoQuality.UHD_4K),
                CancellationToken
            );
        var expectedTitles = await dbContext
            .PlexMovieData.Where(x => x.PlexMovieId == oldestMovieId)
            .OrderByDescending(x => x.PlexMovie!.AddedAt)
            .ThenByDescending(x => x.PlexMovie!.PlexServerId)
            .ThenByDescending(x => x.PlexMovie!.PlexApiRatingKey)
            .Select(x => !string.IsNullOrEmpty(x.GeneratedFilename) ? x.GeneratedFilename : x.OriginalFilename)
            .ToListAsync(CancellationToken);
        var integration = (await dbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.Movies_UHD],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Response.Offset.ShouldBe(0);
        result.Value.Channel.Response.Total.ShouldBe(expectedTitles.Count);
        result.Value.Channel.Items.Select(x => x.Title).ShouldBe(expectedTitles);
    }

    [Test]
    public async Task ShouldReturnEmptyFeed_WhenOnlyUnknownCategoriesAreRequested()
    {
        // Arrange
        await SetupDatabase(7633, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [9999],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Response.Total.ShouldBe(0);
        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldGloballyPageMoviesAndEpisodes_WhenAddedAtTies()
    {
        // Arrange
        await SetupDatabase(7634, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 4;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 4;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var tiedAddedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await IDbContext.PlexMovies.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.AddedAt, tiedAddedAt),
            CancellationToken
        );
        await IDbContext.PlexTvShowEpisodes.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.AddedAt, tiedAddedAt),
            CancellationToken
        );
        var movieRows = await IDbContext
            .PlexMovieData.Select(x => new
            {
                x.PlexMovie!.AddedAt,
                x.PlexMovie.PlexServerId,
                x.PlexMovie.PlexApiRatingKey,
                x.Id,
                Title = x.GetFileName,
            })
            .ToListAsync(CancellationToken);
        var episodeRows = await IDbContext
            .PlexTvShowEpisodeData.Select(x => new
            {
                x.PlexTvShowEpisode!.AddedAt,
                x.PlexTvShowEpisode.PlexServerId,
                x.PlexTvShowEpisode.PlexApiRatingKey,
                x.Id,
                Title = x.GetFileName,
            })
            .ToListAsync(CancellationToken);
        var expectedTitles = movieRows
            .Concat(episodeRows)
            .OrderByDescending(x => x.AddedAt)
            .ThenByDescending(x => x.PlexServerId)
            .ThenByDescending(x => x.PlexApiRatingKey)
            .ThenByDescending(x => x.Id)
            .Skip(1)
            .Take(2)
            .Select(x => x.Title)
            .ToList();
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = true,
            Limit = 2,
            Offset = 1,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };
        using var logContext = TestCorrelator.CreateContext();

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Response.Total.ShouldBe(8);
        result.Value.Channel.Response.Offset.ShouldBe(1);
        result.Value.Channel.Items.Select(x => x.Title).ShouldBe(expectedTitles);
        var projectionCounts = TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Where(x => x.Properties.ContainsKey("ProjectionCount"))
            .Select(x => ((ScalarValue)x.Properties["ProjectionCount"]).Value)
            .ToArray();
        projectionCounts.ShouldBe(new object[] { 3, 3 });
    }

    [Test]
    public void ShouldAcceptMaximumPaginationWindow()
    {
        // Arrange
        var validator = new GetTorznabRssFeedCommandValidator();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = new IntegrationIdentity(IntegrationType.Radarr, Guid.NewGuid()),
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 100,
            Offset = 9_900,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Test]
    public void ShouldRejectLimitAboveMaximumPageSize()
    {
        // Arrange
        var validator = new GetTorznabRssFeedCommandValidator();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = new IntegrationIdentity(IntegrationType.Radarr, Guid.NewGuid()),
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = TorznabSearchHelpers.MaxPageSize + 1,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
    }

    [Test]
    public void ShouldRejectPaginationWindowBeyondMaximum()
    {
        // Arrange
        var validator = new GetTorznabRssFeedCommandValidator();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = new IntegrationIdentity(IntegrationType.Radarr, Guid.NewGuid()),
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 1,
            Offset = 10_000,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
    }

    [Test]
    [Arguments(VideoQuality.SubSD_144p, true)]
    [Arguments(VideoQuality.SubSD_CIF, true)]
    [Arguments(VideoQuality.nHD, true)]
    [Arguments(VideoQuality.SubSD_144p, false)]
    [Arguments(VideoQuality.SubSD_CIF, false)]
    [Arguments(VideoQuality.nHD, false)]
    [Arguments(VideoQuality.Unknown, false)]
    [Arguments(VideoQuality.None, false)]
    public async Task ShouldSeparateLowResolutionReleasesFromHd_WhenFilteringMixedFeed(VideoQuality low, bool requestSd)
    {
        // Arrange
        await SetupDatabase(7654, config =>
        {
            ConfigureMovieFeed(config);
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        using var db = IDbContext;
        var movieId = await db.PlexMovieData.MinAsync(x => x.Id, CancellationToken);
        var episodeId = await db.PlexTvShowEpisodeData.MinAsync(x => x.Id, CancellationToken);
        var movies = await db.PlexMovieData.ExecuteUpdateAsync(
            setters =>
                setters
                    .SetProperty(x => x.Source, ReleaseSource.None)
                    .SetProperty(x => x.VideoQuality, x => x.Id == movieId ? low : VideoQuality.HD)
                    .SetProperty(x => x.GeneratedFilename, x => x.Id == movieId ? "sd-movie.mkv" : "hd-movie.mkv"),
            CancellationToken
        );
        var episodes = await db.PlexTvShowEpisodeData.ExecuteUpdateAsync(
            setters =>
                setters
                    .SetProperty(x => x.Source, ReleaseSource.None)
                    .SetProperty(x => x.VideoQuality, x => x.Id == episodeId ? low : VideoQuality.HD)
                    .SetProperty(
                        x => x.GeneratedFilename,
                        x => x.Id == episodeId ? "sd-episode.mkv" : "hd-episode.mkv"
                    ),
            CancellationToken
        );
        movies.ShouldBe(2);
        episodes.ShouldBe(2);
        var movieCategory = requestSd ? TorznabCategoryId.Movies_SD : TorznabCategoryId.Movies_HD;
        var episodeCategory = requestSd ? TorznabCategoryId.TV_SD : TorznabCategoryId.TV_HD;
        var command = (await CreateMovieFeedCommand()) with
        {
            IncludeEpisodes = true,
            Categories = [(int)movieCategory, (int)episodeCategory],
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var channel = result.Value.Channel;
        channel.Response.Total.ShouldBe(2);
        channel.Response.Offset.ShouldBe(0);
        channel.Items.Count.ShouldBe(2);
        var quality = requestSd ? "sd" : "hd";
        var movie = channel.Items.Single(x => x.Title == $"{quality}-movie.mkv");
        var episode = channel.Items.Single(x => x.Title == $"{quality}-episode.mkv");
        movie
            .Attributes.Where(x => x.Name == "category")
            .Select(x => x.Value)
            .ShouldBe([((int)TorznabCategoryId.Movies).ToString(), ((int)movieCategory).ToString()]);
        episode
            .Attributes.Where(x => x.Name == "category")
            .Select(x => x.Value)
            .ShouldBe([((int)TorznabCategoryId.TV).ToString(), ((int)episodeCategory).ToString()]);
    }

    [Test]
    public async Task ShouldUseKnownCategory_WhenKnownAndUnknownCategoriesAreRequested()
    {
        // Arrange
        await SetupDatabase(7635, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var targetId = await IDbContext.PlexMovieData.MinAsync(x => x.Id, CancellationToken);
        await IDbContext.PlexMovieData.ExecuteUpdateAsync(
            setters =>
                setters
                    .SetProperty(x => x.Source, ReleaseSource.None)
                    .SetProperty(x => x.VideoQuality, x => x.Id == targetId ? VideoQuality.SD : VideoQuality.HD)
                    .SetProperty(x => x.GeneratedFilename, x => x.Id == targetId ? "selected.mkv" : "excluded.mkv"),
            CancellationToken
        );
        const int category = (int)TorznabCategoryId.Movies_SD;
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [category, 9999],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Response.Total.ShouldBe(1);
        result.Value.Channel.Response.Offset.ShouldBe(0);
        var item = result.Value.Channel.Items.Single();
        item.Title.ShouldBe("selected.mkv");
        item.Attributes.ShouldContain(a => a.Name == "category" && a.Value == category.ToString());
    }

    [Test]
    public async Task ShouldNotDuplicateItems_WhenParentAndChildCategoriesAreRequested()
    {
        // Arrange
        await SetupDatabase(7636, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var totalParts = await IDbContext.PlexMovieData.CountAsync(CancellationToken);
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.Movies, (int)TorznabCategoryId.Movies_HD],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Response.Total.ShouldBe(totalParts);
        result.Value.Channel.Items.Select(x => x.Guid.Value).Distinct().Count().ShouldBe(totalParts);
    }

    [Test]
    public async Task ShouldReturnEmpty_WhenMovieSearchUsesOnlyTvCategories()
    {
        // Arrange
        await SetupDatabase(7637, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.TV],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Response.Total.ShouldBe(0);
        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldReturnExactTotal_WhenMoreFilteredItemsExist()
    {
        // Arrange
        await SetupDatabase(7638, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 4;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var expectedTotal = await IDbContext.PlexMovieData.CountAsync(CancellationToken);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 1,
            Offset = 1,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Response.Total.ShouldBe(expectedTotal);
        result.Value.Channel.Items.ShouldHaveSingleItem();
    }

    [Test]
    public async Task ShouldReturnEmptyPage_WhenOffsetExceedsFilteredTotal()
    {
        // Arrange
        await SetupDatabase(7640, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 4;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var dvdId = await IDbContext.PlexMovieData.MinAsync(x => x.Id, CancellationToken);
        await IDbContext.PlexMovieData.ExecuteUpdateAsync(
            setters =>
                setters
                    .SetProperty(x => x.Source, x => x.Id == dvdId ? ReleaseSource.DVD : ReleaseSource.None)
                    .SetProperty(x => x.VideoQuality, VideoQuality.FullHD),
            CancellationToken
        );
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.Movies_HD],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 1,
            Offset = 4,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Items.ShouldBeEmpty();
        result.Value.Channel.Response.Total.ShouldBe(3);
        result.Value.Channel.Response.Offset.ShouldBe(4);
    }

    [Test]
    public async Task ShouldReturnEmpty_WhenTvSearchUsesOnlyMovieCategories()
    {
        // Arrange
        await SetupDatabase(7639, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
            config.SonarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.SonarrIntegrations.SingleAsync(CancellationToken)).Id.ToSonarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.Movies],
            IncludeMovies = false,
            IncludeEpisodes = true,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Response.Total.ShouldBe(0);
        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldReturnOnlyRequestedAttributes_WhenExtendedIsDisabled()
    {
        // Arrange
        await SetupDatabase(7640, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = ["category", "SIZE", "unknown"],
            IncludeAllAttributes = false,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Items.ShouldNotBeEmpty();
        result
            .Value.Channel.Items.All(x =>
                x.Attributes.All(a => a.Name is "category" or "size")
                && x.Attributes.Any(a => a.Name == "category")
                && x.Attributes.Count(a => a.Name == "size") == 1
            )
            .ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnAllAttributes_WhenExtendedIsEnabled()
    {
        // Arrange
        await SetupDatabase(7641, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        var dbContext = IDbContext;
        var dataId = await dbContext.PlexMovieData.Select(x => x.Id).SingleAsync(CancellationToken);
        dbContext.PlexMovieDataStreams.Add(
            new PlexMovieDataStream
            {
                MediaDataId = dataId,
                PlexApiStreamId = 701,
                StreamType = StreamType.Audio,
                LanguageId = 0,
                Language = new StreamLanguage { LanguageCode = "fra", LanguageTag = "fr-ca" },
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = ["category"],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Channel.Items.Single().Attributes.Single(x => x.Name == "language").Value.ShouldBe("French");
        var names = result.Value.Channel.Items.Single().Attributes.Select(x => x.Name).ToList();
        names.ShouldBe([
            "size",
            "category",
            "category",
            "category",
            "seeders",
            "peers",
            "type",
            "language",
            "downloadvolumefactor",
            "uploadvolumefactor",
            "resolution",
            "source",
            "videoCodec",
            "audioCodec",
            "tmdbid",
            "imdb",
        ]);
    }

    [Test]
    public async Task ShouldHideUnavailableMedia_AndRestoreSameReleaseAfterRecovery()
    {
        await SetupDatabase(7642, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        var beforeOutage = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);
        var expected = beforeOutage.Value.Channel.Items.Select(x => (x.Guid.Value, x.PubDate)).ToList();

        using (var dbContext = IDbContext)
        {
            await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.IsSuccessful, false),
                CancellationToken
            );
        }

        var duringOutage = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        using (var dbContext = IDbContext)
        {
            await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.IsSuccessful, true),
                CancellationToken
            );
        }

        var afterRecovery = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        expected.ShouldNotBeEmpty();
        duringOutage.Value.Channel.Items.ShouldBeEmpty();
        afterRecovery.Value.Channel.Items.Select(x => (x.Guid.Value, x.PubDate)).ShouldBe(expected);
    }

    [Test]
    public async Task ShouldHideMedia_WhenDownloadsArePaused()
    {
        await SetupDatabase(7643, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        using (var dbContext = IDbContext)
        {
            await dbContext.PlexServers.ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            );
        }

        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldHideMedia_WhenServerAccessIsRemoved()
    {
        await SetupDatabase(7644, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        using (var dbContext = IDbContext)
            await dbContext.PlexAccountServers.ExecuteDeleteAsync(CancellationToken);

        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldHideMedia_WhenLibraryAccessIsRemoved()
    {
        await SetupDatabase(7645, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        using (var dbContext = IDbContext)
            await dbContext.PlexAccountLibraries.ExecuteDeleteAsync(CancellationToken);

        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldNotTrackOrModifyEntities_WhenFeedIsRead()
    {
        await SetupDatabase(7646, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        using var dbContext = IDbContext;
        dbContext.ClearChangeTracker();
        var mediaIdsBefore = await dbContext.PlexMovieData.Select(x => x.Id).ToListAsync(CancellationToken);
        var handler = new GetTorznabRssFeedCommandHandler(
            Serilog.Log.Logger,
            dbContext,
            Mock.Mock<INetworkSettings>().Object
        );

        var result = await handler.ExecuteAsync(command, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        (await dbContext.SaveChangesAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.PlexMovieData.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(mediaIdsBefore);
    }

    [Test]
    public async Task ShouldReturnCancelledResult_WhenFeedReadIsCancelled()
    {
        // Arrange
        await SetupDatabase(7655, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();
        var handler = new GetTorznabRssFeedCommandHandler(
            Serilog.Log.Logger,
            IDbContext,
            Mock.Mock<INetworkSettings>().Object
        );

        // Act
        var result = await handler.ExecuteAsync(command, cancellationTokenSource.Token);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
    }

    [Test]
    [Arguments(PlexGenreType.Anime, TorznabCategoryId.TV_Anime)]
    [Arguments(PlexGenreType.Documentary, TorznabCategoryId.TV_Documentary)]
    [Arguments(PlexGenreType.Sport, TorznabCategoryId.TV_Sport)]
    public async Task ShouldFilterAndEmitTvGenreCategory_WhenGenreTypeMatches(
        PlexGenreType genreType,
        TorznabCategoryId category
    )
    {
        // Arrange
        await SetupDatabase(7647, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.SonarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        using (var dbContext = IDbContext)
        {
            var tvShow = await dbContext.PlexTvShows.SingleAsync(CancellationToken);
            var genre = new PlexGenreVideo
            {
                Name = genreType.ToString(),
                Key = $"torznab-{genreType}",
                Type = genreType,
            };
            dbContext.PlexGenresVideo.Add(genre);
            await dbContext.SaveChangesAsync(CancellationToken);
            dbContext.PlexTvShowGenres.Add(new PlexTvShowGenres(genre.Id, tvShow.PlexLibraryId, tvShow.Id));
            await dbContext.SaveChangesAsync(CancellationToken);
        }

        var integration = (await IDbContext.SonarrIntegrations.SingleAsync(CancellationToken)).Id.ToSonarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)category],
            IncludeMovies = false,
            IncludeEpisodes = true,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Items.ShouldHaveSingleItem();
        result
            .Value.Channel.Items.Single()
            .Attributes.ShouldContain(x => x.Name == "category" && x.Value == ((int)category).ToString());
    }

    [Test]
    public async Task ShouldNotEmitSpecificTvGenreCategory_WhenGenreTypeIsGroup()
    {
        // Arrange
        await SetupDatabase(7648, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.SonarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        using (var dbContext = IDbContext)
        {
            var tvShow = await dbContext.PlexTvShows.SingleAsync(CancellationToken);
            var genre = new PlexGenreVideo
            {
                Name = "Sport / Documentary",
                Key = "torznab-group",
                Type = PlexGenreType.Group,
            };
            dbContext.PlexGenresVideo.Add(genre);
            await dbContext.SaveChangesAsync(CancellationToken);
            dbContext.PlexTvShowGenres.Add(new PlexTvShowGenres(genre.Id, tvShow.PlexLibraryId, tvShow.Id));
            await dbContext.SaveChangesAsync(CancellationToken);
        }

        var integration = (await IDbContext.SonarrIntegrations.SingleAsync(CancellationToken)).Id.ToSonarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [(int)TorznabCategoryId.TV_Sport],
            IncludeMovies = false,
            IncludeEpisodes = true,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Items.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldKeepMovieAndEpisodeGenresSeparate_WhenMediaIdsOverlap()
    {
        // Arrange
        await SetupDatabase(7649, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.RadarrIntegrationCount = 1;
        });
        await SetOwnedOverrideAsync(1, false);
        using (var dbContext = IDbContext)
        {
            var movie = await dbContext.PlexMovies.SingleAsync(CancellationToken);
            var tvShow = await dbContext.PlexTvShows.SingleAsync(CancellationToken);
            var foreign = new PlexGenreVideo
            {
                Name = "Foreign",
                Key = "mixed-foreign",
                Type = PlexGenreType.Foreign,
            };
            var anime = new PlexGenreVideo
            {
                Name = "Anime",
                Key = "mixed-anime",
                Type = PlexGenreType.Anime,
            };
            dbContext.PlexGenresVideo.AddRange(foreign, anime);
            await dbContext.SaveChangesAsync(CancellationToken);
            dbContext.PlexMovieGenres.Add(new PlexMovieGenres(foreign.Id, movie.PlexLibraryId, movie.Id));
            dbContext.PlexTvShowGenres.Add(new PlexTvShowGenres(anime.Id, tvShow.PlexLibraryId, tvShow.Id));
            await dbContext.SaveChangesAsync(CancellationToken);
        }

        var integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity();
        var command = new GetTorznabRssFeedCommand
        {
            Integration = integration,
            Categories = [],
            IncludeMovies = true,
            IncludeEpisodes = true,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var movieItem = result.Value.Channel.Items.Single(x =>
            x.Attributes.Any(a => a.Name == "type" && a.Value == "movie")
        );
        var episodeItem = result.Value.Channel.Items.Single(x =>
            x.Attributes.Any(a => a.Name == "type" && a.Value == "series")
        );
        movieItem.Attributes.ShouldContain(x =>
            x.Name == "category" && x.Value == ((int)TorznabCategoryId.Movies_Foreign).ToString()
        );
        movieItem.Attributes.ShouldNotContain(x =>
            x.Name == "category" && x.Value == ((int)TorznabCategoryId.TV_Anime).ToString()
        );
        episodeItem.Attributes.ShouldContain(x =>
            x.Name == "category" && x.Value == ((int)TorznabCategoryId.TV_Anime).ToString()
        );
        episodeItem.Attributes.ShouldNotContain(x =>
            x.Name == "category" && x.Value == ((int)TorznabCategoryId.Movies_Foreign).ToString()
        );
    }

    [Test]
    public async Task ShouldHideDisabledServer_AndRestoreSameReleaseIdentityWhenEnabled()
    {
        // Arrange
        await SetupDatabase(7650, ConfigureMovieFeed);
        var command = await CreateMovieFeedCommand();
        var first = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);
        var expected = first.Value.Channel.Items.Select(x => x.Guid.Value).ToList();
        using (var dbContext = IDbContext)
        {
            await dbContext
                .PlexServers.IgnoreQueryFilters()
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.IsEnabled, false), CancellationToken);
            ((DbContext)dbContext).ChangeTracker.Clear();
        }

        // Act
        var disabled = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);
        using (var dbContext = IDbContext)
        {
            await dbContext
                .PlexServers.IgnoreQueryFilters()
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.IsEnabled, true), CancellationToken);
            ((DbContext)dbContext).ChangeTracker.Clear();
        }

        var restored = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        expected.ShouldNotBeEmpty();
        disabled.Value.Channel.Items.ShouldBeEmpty();
        restored.Value.Channel.Items.Select(x => x.Guid.Value).ShouldBe(expected);
    }

    [Test]
    public async Task ShouldDenyAccess_WhenServerAndLibraryAccessBelongToDifferentAccounts()
    {
        // Arrange
        await SetupDatabase(7651, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.RadarrIntegrationCount = 1;
        });
        using (var dbContext = IDbContext)
        {
            var accounts = await dbContext
                .PlexAccounts.OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken);
            await dbContext
                .PlexAccountServers.Where(x => x.PlexAccountId == accounts[1])
                .ExecuteDeleteAsync(CancellationToken);
            await dbContext
                .PlexAccountLibraries.Where(x => x.PlexAccountId == accounts[0])
                .ExecuteDeleteAsync(CancellationToken);
        }

        var command = await CreateMovieFeedCommand();

        // Act
        var result = await TestHandlerExecuteAsync<TorznabMediaSearchResponseDTO>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Channel.Items.ShouldBeEmpty();
    }

    private static void ConfigureMovieFeed(FakeDataConfig config)
    {
        config.PlexServerCount = 1;
        config.PlexAccountCount = 1;
        config.PlexMovieLibraryCount = 1;
        config.MovieCount = 2;
        config.RadarrIntegrationCount = 1;
    }

    private async Task<GetTorznabRssFeedCommand> CreateMovieFeedCommand()
    {
        await SetOwnedOverrideAsync(1, false);
        return new()
        {
            Integration = (await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken)).Id.ToRadarrIdentity(),
            Categories = [(int)TorznabCategoryId.Movies],
            IncludeMovies = true,
            IncludeEpisodes = false,
            Limit = 50,
            Offset = 0,
            TorznabApiKey = "rss-key",
            Attributes = [],
            IncludeAllAttributes = true,
        };
    }
}
