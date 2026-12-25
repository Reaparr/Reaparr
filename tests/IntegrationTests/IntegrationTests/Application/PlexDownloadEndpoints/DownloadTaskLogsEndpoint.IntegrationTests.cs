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
        var logs = await db.DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        logs.Select(x => x.DownloadTaskFileId).ShouldBe([first.Id, otherSeason.Id, second.Id, sibling.Id, first.Id]);
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.DownloadController}/logs";
        var scope = $"plexServerId={season.PlexServerId}&plexLibraryId={season.PlexLibraryId}";
        var seasonRoute = $"{route}/{season.Id}/?type=Season&{scope}";

        // Act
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
}
