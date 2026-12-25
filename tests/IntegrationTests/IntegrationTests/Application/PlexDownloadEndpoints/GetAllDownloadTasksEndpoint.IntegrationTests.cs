namespace Reaparr.IntegrationTests;

public class GetAllDownloadTasksEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldHaveAllDownloadTasksNested_WhenTasksAreAvailable()
    {
        // Arrange
        var tvShowDownloadTasksCount = 5;
        var tvShowSeasonDownloadTasksCount = 2;
        var tvShowEpisodeDownloadTasksCount = 3;

        using var container = await CreateContainer(45485864, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 2;
                x.TvShowCount = 5;
                x.TvShowDownloadTasksCount = tvShowDownloadTasksCount;
                x.TvShowSeasonDownloadTasksCount = tvShowSeasonDownloadTasksCount;
                x.TvShowEpisodeDownloadTasksCount = tvShowEpisodeDownloadTasksCount;
            };
        });
        using var beforeContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var beforeTasks = await beforeContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var expectedDownloads = beforeTasks.ToServerDownloadProgressDTOList();
        expectedDownloads.ShouldNotBeEmpty();

        var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var testResult = await client.GETAsync<GetAllDownloadTasksEndpoint, ResultDTO<DownloadSnapshotDTO>>();

        // Assert
        testResult.Response.IsSuccessStatusCode.ShouldBeTrue();
        var result = testResult.Result;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.Downloads.ShouldBeEquivalentTo(expectedDownloads);
        result.Value.PatchSequenceByServer.ShouldBeEmpty();

        var plexServer = result.Value.Downloads.Single();
        plexServer.Downloads.Count.ShouldBe(tvShowDownloadTasksCount);
        foreach (var downloadProgressDto in plexServer.Downloads)
        {
            downloadProgressDto.Children.Count.ShouldBe(tvShowSeasonDownloadTasksCount);
            foreach (var child in downloadProgressDto.Children)
                child.Children.Count.ShouldBe(tvShowEpisodeDownloadTasksCount);
        }

        using var afterContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var afterTasks = await afterContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        afterTasks.ToServerDownloadProgressDTOList().ShouldBeEquivalentTo(expectedDownloads);
    }

    [Test]
    public async Task ShouldReturnTheSameCatalogSourceForEveryRowInATvDownload()
    {
        using var container = await CreateContainer(45485867, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexTvShowLibraryCount = 1;
                options.TvShowCount = 1;
                options.TvShowDownloadTasksCount = 1;
                options.TvShowSeasonDownloadTasksCount = 1;
                options.TvShowEpisodeDownloadTasksCount = 1;
            };
        });
        using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var source = await dbContext.PlexTvShows.SingleAsync(CancellationToken);
        var task = await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken);
        task.PlexLibraryId.ShouldBe(source.PlexLibraryId);
        task.PlexServerId.ShouldBe(source.PlexServerId);
        var updated = await dbContext
            .DownloadTaskTvShow.Where(row => row.Id == task.Id)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.PlexApiRatingKey, source.PlexApiRatingKey),
                CancellationToken
            );
        updated.ShouldBe(1);
        using var client = container.GetApiClient();
        await client.SignIn();

        var response = await client.GETAsync<GetAllDownloadTasksEndpoint, ResultDTO<DownloadSnapshotDTO>>();

        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.ShouldBeEmpty();
        var root = response.Result.Value.ShouldNotBeNull().Downloads.Single().Downloads.Single();
        root.Id.ShouldBe(task.Id);
        var season = root.Children.Single();
        var episode = season.Children.Single();
        var file = episode.Children.Single();
        foreach (var row in new[] { root, season, episode, file })
        {
            row.MediaId.ShouldBe(source.Id);
            row.PlexLibraryId.ShouldBe(source.PlexLibraryId);
        }
    }

    [Test]
    public async Task ShouldLinkOnlyUniqueLocalSources_WhenServersShareAMovieRatingKey()
    {
        // Arrange
        using var container = await CreateContainer(45485868, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 2;
                options.PlexMovieLibraryCount = 2;
                options.MovieCount = 2;
                options.MovieDownloadTasksCount = 3;
                options.IncludeMultiPartMovies = true;
            };
        });
        using var db = container.DbContext;
        var tasks = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        var linked = tasks[0];
        var ambiguous = tasks[1];
        var missing = tasks[2];
        var movies = await db.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var local = movies.First(x => x.PlexLibraryId == linked.PlexLibraryId);
        var remote = movies.First(x => x.PlexServerId != linked.PlexServerId);
        var otherLibrary = movies.First(x =>
            x.PlexServerId == linked.PlexServerId && x.PlexLibraryId != linked.PlexLibraryId
        );
        ambiguous.PlexServerId = remote.PlexServerId;
        ambiguous.PlexLibraryId = remote.PlexLibraryId;
        missing.PlexLibraryId = otherLibrary.PlexLibraryId;
        foreach (var task in tasks)
        {
            task.DownloadStatus = DownloadStatus.MovePaused;
            task.Children.Count.ShouldBe(2);
            foreach (var part in task.Children)
            {
                part.PlexServerId = task.PlexServerId;
                part.PlexLibraryId = task.PlexLibraryId;
                part.DownloadStatus = DownloadStatus.MovePaused;
                part.DataTotal = part.DataReceived = 100;
                part.FileDataTransferred = 25;
                part.TimeRemaining = 12;
            }
        }
        await db.SaveChangesAsync(CancellationToken);
        var ratingKey = local.PlexApiRatingKey;
        (
            await db.DownloadTaskMovie.ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.PlexApiRatingKey, ratingKey),
                CancellationToken
            )
        ).ShouldBe(3);
        (
            await db
                .PlexMovies.Where(x => x.PlexLibraryId == remote.PlexLibraryId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(x => x.PlexApiRatingKey, ratingKey),
                    CancellationToken
                )
        ).ShouldBe(2);
        var matches = await db
            .PlexMovies.Where(x => x.PlexApiRatingKey == ratingKey)
            .Select(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        matches.Order().ShouldBe(new[] { local.PlexLibraryId, remote.PlexLibraryId, remote.PlexLibraryId }.Order());
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var response = await client.GETAsync<GetAllDownloadTasksEndpoint, ResultDTO<DownloadSnapshotDTO>>();

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (response.Result.IsSuccess, response.Result.Errors.Count).ShouldBe((true, 0));
        var snapshot = response.Result.Value.ShouldNotBeNull();
        snapshot.PatchSequenceByServer.ShouldBeEmpty();
        var servers = snapshot.Downloads.ToDictionary(x => x.Id);
        servers.Count.ShouldBe(2);
        servers[linked.PlexServerId].DownloadableTasksCount.ShouldBe(4);
        servers[ambiguous.PlexServerId].DownloadableTasksCount.ShouldBe(2);
        foreach (var task in tasks)
        {
            var root = servers[task.PlexServerId].Downloads.Single(x => x.Id == task.Id);
            root.Children.Select(x => x.Id).Order().ShouldBe(task.Children.Select(x => x.Id).Order());
            (root.DataReceived, root.DataTotal).ShouldBe((200L, 200L));
            foreach (var row in root.Children.Prepend(root))
            {
                row.MediaId.ShouldBe(task.Id == linked.Id ? local.Id : null);
                row.PlexLibraryId.ShouldBe(task.Id == linked.Id ? local.PlexLibraryId : null);
                (row.Status, row.Percentage, row.DownloadSpeed, row.TimeRemaining).ShouldBe(
                    (DownloadStatus.MovePaused, 25m, 0L, 0)
                );
            }
        }
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var files = await after.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files
            .Select(x => (x.Id, x.ParentId, x.PlexServerId, x.PlexLibraryId, x.FileDataTransferred, x.TimeRemaining))
            .ShouldBe(
                tasks
                    .SelectMany(x => x.Children)
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.ParentId, x.PlexServerId, x.PlexLibraryId, 25L, 12))
            );
    }

    [Test]
    public async Task ShouldReturnEmptySnapshotWithoutMutatingPersistence_WhenNoTasksAreAvailable()
    {
        // Arrange
        using var container = await CreateContainer(45485865, config =>
        {
            config.DatabaseOptions = x => x.PlexServerCount = 1;
        });
        using var beforeContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var beforeTasks = await beforeContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        beforeTasks.ShouldBeEmpty();

        var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var testResult = await client.GETAsync<GetAllDownloadTasksEndpoint, ResultDTO<DownloadSnapshotDTO>>();

        // Assert
        testResult.Response.IsSuccessStatusCode.ShouldBeTrue();
        var result = testResult.Result;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.Downloads.ShouldBeEmpty();
        result.Value.PatchSequenceByServer.ShouldBeEmpty();

        using var afterContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var afterTasks = await afterContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        afterTasks.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldReturnDispatcherSequenceWatermark_WhenPatchWasPublishedBeforeHostedGet()
    {
        // Arrange
        using var container = await CreateContainer(45485866, config =>
        {
            config.DatabaseOptions = x => x.PlexServerCount = 1;
        });
        var key = new DownloadTaskKey
        {
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 0,
            Type = DownloadTaskType.MovieData,
        };
        await container
            .Resolve<IDownloadTaskUpdateDispatcher>()
            .OnStatusChangedAsync(key, DownloadStatus.Deleted, CancellationToken);
        container.MockDownloadHubService.DownloadPatchList.TryTake(out var patch).ShouldBeTrue();
        patch.ServerId.ShouldBe(1);
        patch.Sequence.ShouldBe(1);
        patch.Upserts.ShouldBeEmpty();
        patch.DeletedIds.ShouldBe([key.Id]);

        var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var testResult = await client.GETAsync<GetAllDownloadTasksEndpoint, ResultDTO<DownloadSnapshotDTO>>();

        // Assert
        testResult.Response.IsSuccessStatusCode.ShouldBeTrue();
        var result = testResult.Result;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.Downloads.ShouldBeEmpty();
        result.Value.PatchSequenceByServer.ShouldBe(new Dictionary<int, long> { [1] = 1 });
    }
}
