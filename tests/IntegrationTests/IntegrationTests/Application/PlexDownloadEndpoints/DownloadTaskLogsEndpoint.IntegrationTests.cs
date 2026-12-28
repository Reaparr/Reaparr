namespace Reaparr.IntegrationTests;

public class DownloadTaskLogsEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(DownloadTaskType.Movie)]
    [Arguments(DownloadTaskType.MovieData)]
    public async Task ShouldReadAndClearOnlyLogsMatchingTheCompleteTaskKey(DownloadTaskType type)
    {
        // Arrange
        using var container = await CreateContainer(62331, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieDownloadTasksCount = 2;
            };
        });
        using var db = container.DbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        files.Length.ShouldBe(2);
        var target = files[0];
        var sibling = files[1];
        target.ParentId.ShouldNotBe(sibling.ParentId);
        foreach (var file in files)
            (await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused)).ShouldBe(1);
        await db.CreateDownloadClientLog(
            target.ToKey(),
            NotificationLevel.Information,
            DownloadStatus.Paused,
            "target"
        );
        await db.CreateDownloadClientLog(sibling.ToKey(), NotificationLevel.Warning, DownloadStatus.Error, "sibling");
        var logs = await db.DownloadTaskMovieFileLogs.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.Message)).ShouldBe([(target.Id, "target"), (sibling.Id, "sibling")]);
        var key = type == DownloadTaskType.Movie ? target.ToParentKey() : target.ToKey();
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        foreach (
            var request in new[]
            {
                key with
                {
                    PlexServerId = key.PlexServerId + 1,
                },
                key with
                {
                    PlexLibraryId = key.PlexLibraryId + 1,
                },
                key,
            }
        )
        {
            var route =
                $"{ApiRoutes.DownloadController}/logs/{request.Id}/?type={request.Type}&plexServerId={request.PlexServerId}&plexLibraryId={request.PlexLibraryId}";
            using var read = await client.GetAsync(route, CancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await read.Content.ReadFromJsonAsync<ResultDTO<List<DownloadTaskLogDTO>>>(
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            );
            body.ShouldNotBeNull();
            body.IsSuccess.ShouldBeTrue();
            body.Errors.ShouldBeEmpty();
            body.Value.ShouldNotBeNull();
            if (request == key)
            {
                var entry = body.Value.Single();
                (entry.Id, entry.Message, entry.Status, entry.LogLevel).ShouldBe(
                    (logs[0].Id, "target", DownloadStatus.Paused, NotificationLevel.Information)
                );
            }
            else
                body.Value.ShouldBeEmpty();

            using var delete = await client.DeleteAsync(route, CancellationToken);
            delete.StatusCode.ShouldBe(HttpStatusCode.OK);
            var result = await delete.Content.ReadFromJsonAsync<ResultDTO<int>>(CancellationToken);
            result.ShouldNotBeNull();
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            result.Value.ShouldBe(request == key ? 1 : 0);
        }

        // Assert
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var survivor = await after.DownloadTaskMovieFileLogs.SingleAsync(CancellationToken);
        (survivor.Id, survivor.DownloadTaskFileId, survivor.DownloadTaskMovieId, survivor.Message).ShouldBe(
            (logs[1].Id, sibling.Id, sibling.ParentId, "sibling")
        );
        var remaining = await after.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(files.Select(x => (x.Id, x.ParentId, DownloadStatus.Paused)));
    }

    [Test]
    public async Task ShouldRejectUnknownTaskTypesWithoutReadingOrClearingExistingLogs()
    {
        // Arrange
        using var container = await CreateContainer(62332, config =>
        {
            config.DatabaseOptions = options => options.MovieDownloadTasksCount = 1;
        });
        using var db = container.DbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Paused)).ShouldBe(1);
        await db.CreateDownloadClientLog(key, NotificationLevel.Information, DownloadStatus.Paused, "retain");
        var log = await db.DownloadTaskMovieFileLogs.SingleAsync(CancellationToken);
        (log.DownloadTaskFileId, log.DownloadTaskMovieId, log.Message).ShouldBe((key.Id, file.ParentId, "retain"));
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        // 13 was retired. Combining None and MovieData could otherwise resolve to the real file type.
        foreach (var type in new[] { "None", "13", "MovieData,None", "MovieData&type=None" })
        {
            var route =
                $"{ApiRoutes.DownloadController}/logs/{key.Id}/?type={type}&plexServerId={key.PlexServerId}&plexLibraryId={key.PlexLibraryId}";
            using var read = await client.GetAsync(route, CancellationToken);
            using var delete = await client.DeleteAsync(route, CancellationToken);

            // Assert
            foreach (var response in new[] { read, delete })
            {
                response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
                var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(CancellationToken);
                body.GetProperty("isSuccess").GetBoolean().ShouldBeFalse();
                var metadata = body.GetProperty("errors").EnumerateArray().Single().GetProperty("metadata");
                metadata.GetProperty(ResultExtensions.StatusCodeName).GetInt32().ShouldBe(400);
                metadata.GetProperty("type").GetString().ShouldNotBeNullOrWhiteSpace();
            }
        }

        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var retained = await after.DownloadTaskMovieFileLogs.SingleAsync(CancellationToken);
        (retained.Id, retained.DownloadTaskFileId, retained.DownloadTaskMovieId, retained.Message).ShouldBe(
            (log.Id, key.Id, file.ParentId, "retain")
        );
    }

    [Test]
    public async Task ShouldPageSeasonLogsAndClearOnlyTheSelectedEpisode_WhenPartsAndSeasonsAreInterleaved()
    {
        // Arrange
        using var container = await CreateContainer(62333, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexTvShowLibraryCount = 1;
                options.TvShowDownloadTasksCount = 1;
                options.TvShowSeasonDownloadTasksCount = 2;
                options.TvShowEpisodeDownloadTasksCount = 2;
                options.IncludeMultiPartEpisodes = true;
            };
        });
        using var db = container.DbContext;
        var files = await db
            .DownloadTaskTvShowEpisodeFile.Include(x => x.Parent)
            .OrderBy(x => x.Parent!.ParentId)
            .ThenBy(x => x.ParentId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(8);
        var first = files[0];
        var second = files[1];
        var sibling = files[2];
        var otherSeason = files[4];
        var episode = first.ToParentKey();
        var season = first.Parent!.ToParentKey();
        second.ParentId.ShouldBe(episode.Id);
        sibling.ParentId.ShouldNotBe(episode.Id);
        sibling.Parent!.ParentId.ShouldBe(season.Id);
        otherSeason.Parent!.ParentId.ShouldNotBe(season.Id);
        foreach (var file in files)
            (await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused)).ShouldBe(1);
        await db.CreateDownloadClientLog(first.ToKey(), NotificationLevel.Information, DownloadStatus.Queued, "queued");
        await db.CreateDownloadClientLog(otherSeason.ToKey(), NotificationLevel.Warning, DownloadStatus.Error, "other");
        await db.CreateDownloadClientLog(second.ToKey(), NotificationLevel.Warning, DownloadStatus.Paused, "part two");
        await db.CreateDownloadClientLog(sibling.ToKey(), NotificationLevel.Error, DownloadStatus.Error, "sibling");
        await db.CreateDownloadClientLog(first.ToKey(), NotificationLevel.Information, DownloadStatus.Paused, "paused");
        await db
            .DownloadTaskTvShowEpisodeFileLogs.Where(x => x.Message == "sibling")
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.CreatedAt, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                CancellationToken
            );
        var logs = await db.DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        logs.Select(x => x.DownloadTaskFileId).ShouldBe([first.Id, otherSeason.Id, second.Id, sibling.Id, first.Id]);
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.DownloadController}/logs";
        var scope = $"plexServerId={season.PlexServerId}&plexLibraryId={season.PlexLibraryId}";
        var seasonRoute = $"{route}/{season.Id}/?type=Season&{scope}";

        // Act
        using var initial = await client.GetAsync($"{seasonRoute}&take=2", CancellationToken);
        initial.StatusCode.ShouldBe(HttpStatusCode.OK);
        var firstPage = await initial.Deserialize<List<DownloadTaskLogDTO>>();
        (firstPage.IsSuccess, firstPage.Errors.Count).ShouldBe((true, 0));
        var entries = firstPage.Value.ShouldNotBeNull();
        entries.Select(x => (x.Id, x.Message)).ShouldBe([(logs[0].Id, "queued"), (logs[2].Id, "part two")]);
        using var next = await client.GetAsync($"{seasonRoute}&sinceId={entries[^1].Id}&take=2", CancellationToken);
        next.StatusCode.ShouldBe(HttpStatusCode.OK);
        var secondPage = await next.Deserialize<List<DownloadTaskLogDTO>>();
        (secondPage.IsSuccess, secondPage.Errors.Count).ShouldBe((true, 0));
        secondPage
            .Value.ShouldNotBeNull()
            .Select(x => (x.Id, x.Message))
            .ShouldBe([(logs[3].Id, "sibling"), (logs[4].Id, "paused")]);
        using var page = await client.GetAsync($"{seasonRoute}&sinceId={logs[0].Id}&take=2", CancellationToken);
        using var tail = await client.GetAsync($"{seasonRoute}&sinceId={logs[3].Id}", CancellationToken);
        using var delete = await client.DeleteAsync($"{route}/{episode.Id}/?type=Episode&{scope}", CancellationToken);
        using var refresh = await client.GetAsync(seasonRoute, CancellationToken);

        // Assert
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        var batch = await page.Deserialize<List<DownloadTaskLogDTO>>();
        (batch.IsSuccess, batch.Errors.Count).ShouldBe((true, 0));
        batch
            .Value.ShouldNotBeNull()
            .Select(x => (x.Id, x.Message, x.Status, x.LogLevel, x.CreatedAt))
            .ShouldBe([
                (logs[2].Id, "part two", DownloadStatus.Paused, NotificationLevel.Warning, logs[2].CreatedAt),
                (logs[3].Id, "sibling", DownloadStatus.Error, NotificationLevel.Error, logs[3].CreatedAt),
            ]);
        tail.StatusCode.ShouldBe(HttpStatusCode.OK);
        var poll = await tail.Deserialize<List<DownloadTaskLogDTO>>();
        (poll.IsSuccess, poll.Errors.Count).ShouldBe((true, 0));
        poll.Value.ShouldNotBeNull().Select(x => (x.Id, x.Message)).ShouldBe([(logs[4].Id, "paused")]);
        delete.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cleared = await delete.Deserialize<int>();
        (cleared.IsSuccess, cleared.Errors.Count, cleared.Value).ShouldBe((true, 0, 3));
        refresh.StatusCode.ShouldBe(HttpStatusCode.OK);
        var remaining = await refresh.Deserialize<List<DownloadTaskLogDTO>>();
        (remaining.IsSuccess, remaining.Errors.Count).ShouldBe((true, 0));
        remaining.Value.ShouldNotBeNull().Select(x => (x.Id, x.Message)).ShouldBe([(logs[3].Id, "sibling")]);
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var survivors = await after.DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        survivors
            .Select(x => (x.Id, x.DownloadTaskFileId, x.DownloadTaskTvShowEpisodeId, x.DownloadTaskTvShowSeasonId))
            .ShouldBe([
                (logs[1].Id, otherSeason.Id, otherSeason.ParentId, otherSeason.Parent.ParentId),
                (logs[3].Id, sibling.Id, sibling.ParentId, season.Id),
            ]);
        var retained = await after.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        retained
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(files.OrderBy(x => x.Id).Select(x => (x.Id, x.ParentId, DownloadStatus.Paused)));
    }

    [Test]
    public async Task ShouldClearOnlyMatchingAlbumLogs_WhenServerOrLibraryWasWrongOnEarlierRequests()
    {
        using var container = await CreateContainer(62338, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexMusicLibraryCount = 1;
                options.MusicArtistDownloadTasksCount = 2;
                options.MusicAlbumDownloadTasksCount = 2;
                options.MusicTrackDownloadTasksCount = 2;
                options.MusicTrackFileDownloadTasksCount = 2;
            };
        });
        using var db = container.DbContext;
        await db.DownloadTaskMusicTrackFiles.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused),
            CancellationToken
        );
        var files = await db
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.Parent!.Parent!.ParentId)
            .ThenBy(x => x.Parent!.ParentId)
            .ThenBy(x => x.ParentId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(16);
        var album = files[0].Parent!.Parent!;
        foreach (var index in new[] { 0, 1, 2, 4, 8 })
            await db.CreateDownloadClientLog(
                files[index].ToKey(),
                NotificationLevel.Information,
                DownloadStatus.Paused,
                $"part {index}"
            );
        var logs = await db.DownloadTaskTrackFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        logs.Select(x => x.DownloadTaskFileId)
            .ShouldBe([files[0].Id, files[1].Id, files[2].Id, files[4].Id, files[8].Id]);
        using var client = container.GetApiClient();
        await client.SignIn();
        string Route(int server, int library) =>
            $"{ApiRoutes.DownloadController}/logs/{album.Id}/?type=MusicAlbum&plexServerId={server}&plexLibraryId={library}";

        foreach (
            var wrong in new[]
            {
                Route(album.PlexServerId + 1, album.PlexLibraryId),
                Route(album.PlexServerId, album.PlexLibraryId + 1),
            }
        )
        {
            using var response = await client.DeleteAsync(wrong, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var result = await response.Deserialize<int>();
            (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, 0));
            (
                await db.DownloadTaskTrackFileLogs.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)
            ).ShouldBe(logs.Select(x => x.Id));
        }
        using var delete = await client.DeleteAsync(Route(album.PlexServerId, album.PlexLibraryId), CancellationToken);
        delete.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cleared = await delete.Deserialize<int>();
        (cleared.IsSuccess, cleared.Errors.Count, cleared.Value).ShouldBe((true, 0, 3));
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var survivors = await after.DownloadTaskTrackFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        survivors
            .Select(x =>
                (x.Id, x.DownloadTaskFileId, x.DownloadTaskTrackId, x.DownloadTaskAlbumId, x.DownloadTaskArtistId)
            )
            .ShouldBe(
                logs.Skip(3)
                    .Select(x =>
                        (
                            x.Id,
                            x.DownloadTaskFileId,
                            x.DownloadTaskTrackId,
                            x.DownloadTaskAlbumId,
                            x.DownloadTaskArtistId
                        )
                    )
            );
        var retained = await after
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        retained
            .Select(x => (x.Id, x.ParentId, x.Parent!.ParentId, x.Parent.Parent!.ParentId, x.DownloadStatus))
            .ShouldBe(
                files
                    .OrderBy(x => x.Id)
                    .Select(x =>
                        (x.Id, x.ParentId, x.Parent!.ParentId, x.Parent.Parent!.ParentId, DownloadStatus.Paused)
                    )
            );
    }

    [Test]
    public async Task ShouldReadAndClearOnlyNestedPhotoFolderLogs_WhenWrongScopesAndSiblingRootsExist()
    {
        // Arrange
        using var container = await CreateContainer(62334, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexPhotoLibraryCount = 1;
                options.PhotoFolderDownloadTasksCount = 2;
                options.PhotoImageDownloadTasksCount = 1;
            };
        });
        using var db = container.DbContext;
        var roots = await db
            .DownloadTaskPhotoFolders.AsTracking()
            .Include(x => x.Files)
            .Where(x => x.ParentId == null)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        var root = roots[0];
        var siblingRoot = roots[1];
        root.Files.Count.ShouldBe(1);
        siblingRoot.Files.Count.ShouldBe(1);

        var child = FakeData.GetDownloadTaskPhotoFolder(new Seed(90201)).Generate();
        child.ParentId = root.Id;
        child.Parent = root;
        child.RelativePath = "nested";
        var grandchild = FakeData.GetDownloadTaskPhotoFolder(new Seed(90202)).Generate();
        grandchild.ParentId = child.Id;
        grandchild.Parent = child;
        grandchild.RelativePath = "nested/deeper";
        child.Children.Add(grandchild);
        new List<DownloadTaskPhotoFolder> { child }.SetRelationshipIds(root.PlexServerId, root.PlexLibraryId);
        db.DownloadTaskPhotoFolders.Add(child);
        await db.SaveChangesAsync(CancellationToken);
        child.Files.Count.ShouldBe(1);
        grandchild.Files.Count.ShouldBe(1);
        var rootFile = root.Files.Single();
        var childFile = child.Files.Single();
        var grandchildFile = grandchild.Files.Single();
        var siblingFile = siblingRoot.Files.Single();

        var files = new[] { rootFile, childFile, grandchildFile, siblingFile };
        foreach (var file in files)
            (await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused)).ShouldBe(1);
        await db.CreateDownloadClientLog(
            rootFile.ToKey(),
            NotificationLevel.Information,
            DownloadStatus.Paused,
            "root"
        );
        await db.CreateDownloadClientLog(childFile.ToKey(), NotificationLevel.Warning, DownloadStatus.Paused, "child");
        await db.CreateDownloadClientLog(
            grandchildFile.ToKey(),
            NotificationLevel.Error,
            DownloadStatus.Error,
            "grandchild"
        );
        await db.CreateDownloadClientLog(
            siblingFile.ToKey(),
            NotificationLevel.Warning,
            DownloadStatus.Error,
            "sibling"
        );
        await db.CreateDownloadClientLog(
            rootFile.ToKey(),
            NotificationLevel.Information,
            DownloadStatus.Paused,
            "root latest"
        );
        var logs = await db.DownloadTaskPhotoImageFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        logs.Select(x => x.Message).ShouldBe(["root", "child", "grandchild", "sibling", "root latest"]);
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.DownloadController}/logs";
        var scope = $"plexServerId={root.PlexServerId}&plexLibraryId={root.PlexLibraryId}";
        var rootRoute = $"{route}/{root.Id}/?type=PhotoFolder&{scope}";
        var childRoute = $"{route}/{child.Id}/?type=PhotoFolder&{scope}";
        var siblingRoute = $"{route}/{siblingRoot.Id}/?type=PhotoFolder&{scope}";

        // Act
        foreach (
            var wrongRoute in new[]
            {
                $"{route}/{root.Id}/?type=PhotoFolder&plexServerId={root.PlexServerId + 1}&plexLibraryId={root.PlexLibraryId}",
                $"{route}/{root.Id}/?type=PhotoFolder&plexServerId={root.PlexServerId}&plexLibraryId={root.PlexLibraryId + 1}",
                $"{route}/{root.Id}/?type=PhotoAsset&{scope}",
                $"{route}/{rootFile.Id}/?type=PhotoFolder&{scope}",
            }
        )
        {
            using var read = await client.GetAsync(wrongRoute, CancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await read.Deserialize<List<DownloadTaskLogDTO>>();
            (body.IsSuccess, body.Errors.Count).ShouldBe((true, 0));
            body.Value.ShouldNotBeNull().ShouldBeEmpty();
            using var delete = await client.DeleteAsync(wrongRoute, CancellationToken);
            delete.StatusCode.ShouldBe(HttpStatusCode.OK);
            var result = await delete.Deserialize<int>();
            (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, 0));
        }
        using var childRead = await client.GetAsync(childRoute, CancellationToken);
        using var rootPage = await client.GetAsync($"{rootRoute}&sinceId={logs[0].Id}&take=2", CancellationToken);
        using var childDelete = await client.DeleteAsync(childRoute, CancellationToken);
        using var childAfterDelete = await client.GetAsync(childRoute, CancellationToken);
        using var rootAfterChildDelete = await client.GetAsync(rootRoute, CancellationToken);
        using var rootDelete = await client.DeleteAsync(rootRoute, CancellationToken);
        using var siblingRead = await client.GetAsync(siblingRoute, CancellationToken);

        // Assert
        childRead.StatusCode.ShouldBe(HttpStatusCode.OK);
        var nested = await childRead.Deserialize<List<DownloadTaskLogDTO>>();
        (nested.IsSuccess, nested.Errors.Count).ShouldBe((true, 0));
        nested
            .Value.ShouldNotBeNull()
            .Select(x => (x.Id, x.Message))
            .ShouldBe([(logs[1].Id, "child"), (logs[2].Id, "grandchild")]);
        rootPage.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await rootPage.Deserialize<List<DownloadTaskLogDTO>>();
        (page.IsSuccess, page.Errors.Count).ShouldBe((true, 0));
        page.Value.ShouldNotBeNull()
            .Select(x => (x.Id, x.Message))
            .ShouldBe([(logs[1].Id, "child"), (logs[2].Id, "grandchild")]);
        childDelete.StatusCode.ShouldBe(HttpStatusCode.OK);
        var clearedChild = await childDelete.Deserialize<int>();
        (clearedChild.IsSuccess, clearedChild.Errors.Count, clearedChild.Value).ShouldBe((true, 0, 2));
        childAfterDelete.StatusCode.ShouldBe(HttpStatusCode.OK);
        var emptyChild = await childAfterDelete.Deserialize<List<DownloadTaskLogDTO>>();
        (emptyChild.IsSuccess, emptyChild.Errors.Count).ShouldBe((true, 0));
        emptyChild.Value.ShouldNotBeNull().ShouldBeEmpty();
        rootAfterChildDelete.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rootSurvivors = await rootAfterChildDelete.Deserialize<List<DownloadTaskLogDTO>>();
        (rootSurvivors.IsSuccess, rootSurvivors.Errors.Count).ShouldBe((true, 0));
        rootSurvivors
            .Value.ShouldNotBeNull()
            .Select(x => (x.Id, x.Message))
            .ShouldBe([(logs[0].Id, "root"), (logs[4].Id, "root latest")]);
        rootDelete.StatusCode.ShouldBe(HttpStatusCode.OK);
        var clearedRoot = await rootDelete.Deserialize<int>();
        (clearedRoot.IsSuccess, clearedRoot.Errors.Count, clearedRoot.Value).ShouldBe((true, 0, 2));
        siblingRead.StatusCode.ShouldBe(HttpStatusCode.OK);
        var siblingLogs = await siblingRead.Deserialize<List<DownloadTaskLogDTO>>();
        (siblingLogs.IsSuccess, siblingLogs.Errors.Count).ShouldBe((true, 0));
        siblingLogs.Value.ShouldNotBeNull().Select(x => (x.Id, x.Message)).ShouldBe([(logs[3].Id, "sibling")]);

        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var survivor = await after.DownloadTaskPhotoImageFileLogs.SingleAsync(CancellationToken);
        (survivor.Id, survivor.DownloadTaskFileId, survivor.Message).ShouldBe((logs[3].Id, siblingFile.Id, "sibling"));
        var retainedFolders = await after.DownloadTaskPhotoFolders.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        retainedFolders
            .Select(x => (x.Id, x.ParentId, x.RelativePath))
            .ShouldBe(
                new[] { root, siblingRoot, child, grandchild }
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.ParentId, x.RelativePath))
            );
        var retainedFiles = await after.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        retainedFiles
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(files.OrderBy(x => x.Id).Select(x => (x.Id, x.ParentId, DownloadStatus.Paused)));
    }
}
