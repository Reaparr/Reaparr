namespace Reaparr.IntegrationTests;

public class RestartDownloadTaskEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.StorageError)]
    public async Task ShouldRestartMovieAndPreservePublishedFiles_WhenStorageIsAvailable(DownloadStatus status)
    {
        // Arrange
        var seed = new Seed(5594564);
        using var container = await CreateContainer(5594564, config =>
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
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
                x.DownloadFileSizeInMb = 1;
            };
        });

        using var db = container.DbContext;
        var source = await db.PlexMovieData.Include(x => x.PlexMovie).SingleAsync(CancellationToken);
        var movie = source.PlexMovie.ShouldNotBeNull();
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        (key.PlexServerId, key.PlexLibraryId).ShouldBe((movie.PlexServerId, movie.PlexLibraryId));
        db.Entry(file)
            .CurrentValues.SetValues(
                new
                {
                    movie.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    FileLocationUrl = "/old/part",
                }
            );
        file.Title = "previous.mkv";
        source.GetFileName.ShouldNotBe(file.Title);
        file.FileName = "previous.mkv";
        file.DownloadStatus = status;
        file.DataReceived = status == DownloadStatus.Completed ? file.DataTotal : 0;
        var downloadRoot = file.DirectoryMeta.DownloadRootPath;
        var destinationRoot = file.DirectoryMeta.DestinationRootPath;
        if (status == DownloadStatus.StorageError)
        {
            db.Entry(file).Property(nameof(DownloadTaskFileBase.DirectoryMeta)).CurrentValue = file.DirectoryMeta with
            {
                DestinationSource = DownloadDestinationSource.Library,
                DownloadRootPath = Path.Combine(downloadRoot, "old"),
                DestinationRootPath = Path.Combine(destinationRoot, "old"),
            };
        }
        await db.SaveChangesAsync(CancellationToken);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(status);
        var destination = Path.Combine(destinationRoot, movie.Title.SanitizeFolderName(), source.GetFileName);
        var fileSystem = container.Resolve<IFileSystem>();
        var previous =
            status == DownloadStatus.Completed ? file.DownloadFilePath.RemoveReapTempSuffix() : file.DownloadFilePath;
        byte[] completedBytes = [1, 4, 7];
        fileSystem.Directory.CreateDirectory(file.DownloadDirectory);
        await fileSystem.File.WriteAllBytesAsync(previous, completedBytes, CancellationToken);
        fileSystem.File.Exists(destination).ShouldBeFalse();
        var jobs = container.MockProgressHubService.JobStatusUpdateList;
        using var client = container.GetApiClient();
        await client.SignIn();
        jobs.Where(x => x.JobType is JobTypes.DownloadJob or JobTypes.MoveDownloadFileJob).ShouldBeEmpty();
        var refreshes = (
            (MockNotificationHubService)container.Resolve<INotificationHubService>()
        ).RefreshNotificationList;
        var beforeRefresh = refreshes.Count(x => x == RefreshDataType.DownloadTasks);

        // Act
        var testResult = await client.PUTAsync<
            RestartDownloadTaskEndpoint,
            RestartDownloadTaskEndpointRequest,
            BaseResultDTO
        >(new RestartDownloadTaskEndpointRequest { DownloadTaskGuid = key.Id });

        // Assert
        testResult.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        testResult.Result.IsSuccess.ShouldBeTrue();
        testResult.Result.StatusCode.ShouldBe(200);
        testResult.Result.Errors.ShouldBeEmpty();
        refreshes.Count(x => x == RefreshDataType.DownloadTasks).ShouldBe(beforeRefresh + 1);
        var patches = container.MockDownloadHubService.DownloadPatchList;
        await WaitForDatabaseConditionAsync(
            () =>
                jobs.Any(x => x.JobType == JobTypes.DownloadJob && x.Status == JobStatus.Completed)
                && jobs.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Completed)
                && patches.Any(p => p.Upserts.Any(x => x.Id == key.Id && x.Status == DownloadStatus.Completed)),
            maxRetries: 40
        );
        foreach (var type in new[] { JobTypes.DownloadJob, JobTypes.MoveDownloadFileJob })
        {
            var updates = jobs.Where(x => x.JobType == type).ToList();
            updates.Select(x => x.Status).ShouldBe([JobStatus.Started, JobStatus.Completed]);
            updates[1].Id.ShouldBe(updates[0].Id);
            foreach (var update in updates)
            {
                var options = DefaultJsonSerializerOptions.ConfigStandard;
                var payloadKey =
                    type == JobTypes.DownloadJob
                        ? System
                            .Text.Json.JsonSerializer.Deserialize<DownloadJobPayload>(update.JsonString, options)
                            ?.DownloadTaskKey
                        : System
                            .Text.Json.JsonSerializer.Deserialize<MoveDownloadFileJobPayload>(
                                update.JsonString,
                                options
                            )
                            ?.DownloadTaskKey;
                payloadKey.ShouldBe(key);
            }
        }

        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var saved = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.ParentId, saved.DownloadStatus).ShouldBe((key, file.ParentId, DownloadStatus.Completed));
        saved.Title.ShouldBe(source.GetFileName);
        var snapshot = await container.Resolve<IDownloadTaskUpdateDispatcher>().GetSnapshotAsync(CancellationToken);
        var root = snapshot.Downloads.Single(x => x.Id == key.PlexServerId).Downloads.Single();
        root.Id.ShouldBe(file.ParentId);
        var leaf = root.Children.Single();
        (leaf.Id, leaf.Title, leaf.Status).ShouldBe((key.Id, source.GetFileName, DownloadStatus.Completed));
        (await after.DownloadTaskMovie.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
        (saved.FileName, saved.FileLocationUrl, saved.DestinationFilePath).ShouldBe(
            (source.GetFileName, source.Key, destination)
        );
        const long size = 1024 * 1024;
        (saved.DataTotal, saved.DataReceived, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (size, size, size, size)
        );
        saved.Percentage.ShouldBe(100);
        fileSystem.FileInfo.New(destination).Length.ShouldBe(size);
        (saved.DirectoryMeta.DownloadRootPath, saved.DirectoryMeta.DestinationRootPath).ShouldBe(
            (downloadRoot, destinationRoot)
        );
        if (status == DownloadStatus.Completed)
            (await fileSystem.File.ReadAllBytesAsync(previous, CancellationToken)).ShouldBe(completedBytes);
        else
            fileSystem.File.Exists(previous).ShouldBeFalse();
        fileSystem.File.Exists(saved.DownloadFilePath).ShouldBeFalse();
        fileSystem.File.Exists(saved.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeFalse();
        var last = patches
            .Where(p => p.ServerId == key.PlexServerId)
            .SelectMany(p => p.Upserts)
            .Last(x => x.Id == key.Id);
        (last.ParentId, last.Status, last.DataReceived, last.DataTotal, last.Percentage).ShouldBe(
            (file.ParentId, DownloadStatus.Completed, size, size, 100m)
        );
        patches.SelectMany(p => p.DeletedIds).ShouldNotContain(key.Id);
    }
}
