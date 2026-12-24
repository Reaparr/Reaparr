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
}
