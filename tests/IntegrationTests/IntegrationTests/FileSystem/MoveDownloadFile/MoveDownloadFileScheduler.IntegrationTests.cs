namespace Reaparr.IntegrationTests;

public class MoveDownloadFileSchedulerIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldFinishMergingDownloadTaskAsFileTaskJobAndSetToCompleted_WhenDownloadTaskHasFinishedDownloading()
    {
        // Arrange
        using var container = await CreateContainer(235689, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 3;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
            };
        });
        var dbContext = container.DbContext;
        var movie = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .SingleAsync(CancellationToken);
        var downloadTask = movie.Children.Single();
        byte[] content = [1, 3, 5, 7, 9, 11, 13, 15];
        movie.DownloadStatus = downloadTask.DownloadStatus = DownloadStatus.DownloadFinished;
        movie.DataTotal = downloadTask.DataTotal = downloadTask.DataReceived = content.Length;
        downloadTask.FileTransferSpeed = 4096;
        downloadTask.TimeRemaining = 15;
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedSourcePath = downloadTask.DownloadFilePath;
        var expectedDownloadFolderFinalNamePath = expectedSourcePath.RemoveReapTempSuffix();
        var expectedDestinationPath = downloadTask.DestinationFilePath;
        var fileSystem = container.Resolve<IFileSystem>();
        byte[] previous = [2, 4, 6, 8, 10, 12, 14, 16];
        fileSystem.Directory.CreateDirectory(downloadTask.DownloadDirectory);
        await fileSystem.File.WriteAllBytesAsync(expectedSourcePath, content, CancellationToken);
        fileSystem.Directory.CreateDirectory(downloadTask.DestinationDirectory);
        await fileSystem.File.WriteAllBytesAsync(expectedDestinationPath, previous, CancellationToken);

        // Act
        var startResult = await container.MoveDownloadFileScheduler.StartMoveDownloadFileJob(
            downloadTask.ToKey(),
            CancellationToken
        );
        await container.BackgroundJobScheduler.AwaitScheduler(CancellationToken);

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        startResult.Errors.Count.ShouldBe(0);

        var patchDeadline = DateTime.UtcNow.AddSeconds(5);
        var completedPatchReceived = false;
        while (DateTime.UtcNow < patchDeadline)
        {
            if (container.MockDownloadHubService.DownloadPatchList.TryTake(out var patch, 100, CancellationToken))
            {
                completedPatchReceived = patch.Upserts.Any(x =>
                    x.Id == downloadTask.Id && x.Status == DownloadStatus.Completed
                );
                if (completedPatchReceived)
                    break;
            }
        }

        completedPatchReceived.ShouldBeTrue();

        var verificationDbContext = container.Resolve<IReaparrDbContext>();
        var downloadTaskDb = await verificationDbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
        downloadTaskDb.ShouldNotBeNull();
        downloadTaskDb.DownloadStatus.ShouldBe(DownloadStatus.Completed);

        fileSystem
            .File.Exists(expectedSourcePath)
            .ShouldBeFalse("Source .reaptemp file should have been removed after move");
        fileSystem
            .File.Exists(expectedDownloadFolderFinalNamePath)
            .ShouldBeFalse("Download folder should not keep a duplicate final media file");
        (await fileSystem.File.ReadAllBytesAsync(expectedDestinationPath, CancellationToken)).ShouldBe(content);
        fileSystem.Directory.GetFiles(downloadTask.DestinationDirectory).ShouldBe([expectedDestinationPath]);
        var saved = await verificationDbContext.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        saved.Id.ShouldBe(downloadTask.Id);
        saved.FileDataTransferred.ShouldBe(content.Length);
        saved.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
        saved.Percentage.ShouldBe(100);
        saved.FileTransferSpeed.ShouldBe(0);
        saved.TimeRemaining.ShouldBe(0);
    }

    [Test]
    [Arguments(5)]
    [Arguments(8)]
    public async Task ShouldCompleteRecoveredMove_WhenDestinationIsAheadOfSavedOffset(int length)
    {
        using var container = await CreateContainer(235694, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
            };
        });
        using var db = container.DbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var task = movie.Children.Single();
        var key = task.ToKey();
        byte[] content = [1, 3, 5, 7, 9, 11, 13, 15];
        movie.DownloadStatus = task.DownloadStatus = DownloadStatus.Moving;
        movie.DataTotal = task.DataTotal = task.DataReceived = content.Length;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = 3;
        await db.SaveChangesAsync(CancellationToken);
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(task.DownloadDirectory);
        fs.Directory.CreateDirectory(task.DestinationDirectory);
        await fs.File.WriteAllBytesAsync(task.DownloadFilePath, content, CancellationToken);
        await fs.File.WriteAllBytesAsync(task.DestinationFilePath, content[..length], CancellationToken);

        var recovery = await container
            .Resolve<ICommandExecutor>()
            .Send(new RecoverInterruptedDownloadsCommand(), CancellationToken);
        recovery.IsSuccess.ShouldBeTrue();
        recovery.Errors.ShouldBeEmpty();
        var paused = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
        paused.DownloadStatus.ShouldBe(DownloadStatus.AutoMovePaused);
        paused.CurrentFileTransferBytesOffset.ShouldBe(3);
        var queued = await container.Resolve<IMoveDownloadFileQueue>().CheckMoveDownloadFileJobQueue(CancellationToken);
        queued.IsSuccess.ShouldBeTrue();
        queued.Errors.ShouldBeEmpty();

        var updates = container.MockProgressHubService.JobStatusUpdateList;
        await WaitForDatabaseConditionAsync(() =>
            updates.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Completed)
        );
        var moves = updates.Where(x => x.JobType == JobTypes.MoveDownloadFileJob).ToList();
        moves.Select(x => x.Status).ShouldBe([JobStatus.Started, JobStatus.Completed]);
        moves[1].Id.ShouldBe(moves[0].Id);
        moves[1].JsonString.ShouldContain(key.Id.ToString());
        using var verification = container.DbContext;
        var saved = await verification.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        saved.Id.ShouldBe(key.Id);
        saved.ParentId.ShouldBe(movie.Id);
        saved.DownloadStatus.ShouldBe(DownloadStatus.Completed);
        saved.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
        saved.FileDataTransferred.ShouldBe(content.Length);
        saved.Percentage.ShouldBe(100);
        (await verification.DownloadTaskMovie.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
        fs.File.Exists(task.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(content);
        fs.Directory.GetFiles(task.DestinationDirectory).ShouldBe([task.DestinationFilePath]);
        var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(
            MoveDownloadFileJob.GetJobKey(key.Id),
            CancellationToken
        );
        triggers.ShouldNotContain(x => x.JobDataMap.ContainsKey("MoveRetryCount"));
    }

    [Test]
    public async Task ShouldKeepResumablePrefixWithoutRetry_WhenCopyIsCancelled()
    {
        // Arrange: stop at a known write boundary rather than racing a timer against Quartz.
        var content = new byte[1024 * 1024 + 3];
        new Random(235693).NextBytes(content);
        var prefix = content[..(1024 * 1024)];
        using var container = await CreateContainer(235693, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
            };
            config.OverrideServices = builder =>
                builder
                    .Register(ctx =>
                    {
                        var handler = new MoveFileWithResumeCommandHandler(
                            ctx.Resolve<ILogger>(),
                            ctx.Resolve<IFile>()
                        );
                        return new FakeCommandExecutor().Intercept<MoveFileWithResumeCommand, Result>(
                            async (move, ct) =>
                            {
                                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
                                Action cancel = cancellation.Cancel;
                                return await handler.ExecuteAsync(
                                    move with
                                    {
                                        Progress = progress =>
                                        {
                                            move.Progress(progress);
                                            cancel();
                                        },
                                    },
                                    cancellation.Token
                                );
                            }
                        );
                    })
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
        });
        var db = container.DbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var fileTask = movie.Children.Single();
        movie.DownloadStatus = fileTask.DownloadStatus = DownloadStatus.DownloadFinished;
        movie.DataTotal = fileTask.DataTotal = content.Length;
        fileTask.DataReceived = content.Length;
        await db.SaveChangesAsync(CancellationToken);
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(fileTask.DownloadFilePath)!);
        await fs.File.WriteAllBytesAsync(fileTask.DownloadFilePath, content, CancellationToken);
        fs.File.Exists(fileTask.DestinationFilePath).ShouldBeFalse();
        var key = fileTask.ToKey();

        // Act
        var start = await container.MoveDownloadFileScheduler.StartMoveDownloadFileJob(key, CancellationToken);

        // Assert
        start.IsSuccess.ShouldBeTrue();
        start.Errors.Count.ShouldBe(0);
        var updates = container.MockProgressHubService.JobStatusUpdateList;
        await WaitForDatabaseConditionAsync(() =>
            updates.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Cancelled)
        );
        var moves = updates.Where(x => x.JobType == JobTypes.MoveDownloadFileJob).ToList();
        moves.Select(x => x.Status).ShouldBe([JobStatus.Started, JobStatus.Cancelled]);
        moves[1].Id.ShouldBe(moves[0].Id);
        moves[1].JsonString.ShouldContain(key.Id.ToString());
        var persisted = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        persisted.Id.ShouldBe(key.Id);
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MovePaused);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(prefix.Length);
        (await fs.File.ReadAllBytesAsync(fileTask.DownloadFilePath, CancellationToken)).ShouldBe(content);
        fs.File.Exists(fileTask.DestinationFilePath).ShouldBeFalse();
        var stage = Path.Combine(fileTask.DestinationDirectory, $".{key.Id:N}.new.reaptemp");
        (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(prefix);
        var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(
            MoveDownloadFileJob.GetJobKey(key.Id),
            CancellationToken
        );
        triggers.ShouldNotContain(x => x.JobDataMap.ContainsKey("MoveRetryCount"));

        var retained = fileTask.DownloadFilePath.RemoveReapTempSuffix();
        await fs.File.WriteAllBytesAsync(retained, [31, 32], CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(new[] { movie.Id }),
        };
        using var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var removed = (await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken)).ShouldNotBeNull();
        (removed.IsSuccess, removed.Errors.Count).ShouldBe((true, 0));
        (await db.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        fs.File.Exists(stage).ShouldBeFalse();
        fs.File.Exists(fileTask.DownloadFilePath).ShouldBeFalse();
        fs.File.Exists(fileTask.DestinationFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(retained, CancellationToken)).ShouldBe(new byte[] { 31, 32 });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepPausedPrefixUntilExplicitStart_WhenAutomaticMoveArrivesAfterPause(bool stillQueued)
    {
        using var container = await CreateContainer(235694, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieDownloadTasksCount = 1;
            };
        });
        using var db = container.DbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var file = movie.Children.Single();
        var key = file.ToKey();
        byte[] content = [1, 3, 5, 7, 9, 11, 13, 15];
        var prefix = content[..3];
        movie.DownloadStatus = file.DownloadStatus = DownloadStatus.AutoMovePaused;
        movie.DataTotal = file.DataTotal = file.DataReceived = content.Length;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = prefix.Length;
        await db.SaveChangesAsync(CancellationToken);
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(file.DownloadDirectory);
        fs.Directory.CreateDirectory(file.DestinationDirectory);
        await fs.File.WriteAllBytesAsync(file.DownloadFilePath, content, CancellationToken);
        await fs.File.WriteAllBytesAsync(file.DestinationFilePath, prefix, CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        var pause = await client.PUTAsync<PauseDownloadTaskEndpoint, PauseDownloadTaskEndpointRequest, BaseResultDTO>(
            new PauseDownloadTaskEndpointRequest { DownloadTaskGuid = file.Id }
        );
        pause.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        pause.Result.IsSuccess.ShouldBeTrue();
        pause.Result.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MovePaused);

        // The queue had already selected this file before the pause was committed.
        var updates = container.MockProgressHubService.JobStatusUpdateList;
        if (stillQueued)
            await container.BackgroundJobScheduler.Standby(CancellationToken);
        var stale = await container.MoveDownloadFileScheduler.StartMoveDownloadFileJob(key, CancellationToken);
        stale.IsSuccess.ShouldBeTrue();
        stale.Errors.ShouldBeEmpty();
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        if (stillQueued)
            (await container.BackgroundJobScheduler.Exists(jobKey, CancellationToken)).ShouldBeTrue();
        else
            await WaitForDatabaseConditionAsync(
                async token =>
                    updates.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Completed)
                    && !await container.BackgroundJobScheduler.Exists(jobKey, token),
                CancellationToken
            );
        var paused = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            paused.ToKey(),
            paused.DownloadStatus,
            paused.FileDataTransferred,
            paused.CurrentFileTransferBytesOffset
        ).ShouldBe((key, DownloadStatus.MovePaused, 3L, 3L));
        (await fs.File.ReadAllBytesAsync(file.DownloadFilePath, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(file.DestinationFilePath, CancellationToken)).ShouldBe(prefix);
        var patches = container.MockDownloadHubService.DownloadPatchList;
        patches
            .SelectMany(x => x.Upserts)
            .ShouldNotContain(x => x.Id == file.Id && x.Status == DownloadStatus.Completed);

        var start = await client.PUTAsync<StartDownloadTaskEndpoint, StartDownloadTaskEndpointRequest, BaseResultDTO>(
            new StartDownloadTaskEndpointRequest { DownloadTaskGuid = movie.Id }
        );
        start.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        start.Result.IsSuccess.ShouldBeTrue();
        start.Result.Errors.ShouldBeEmpty();
        if (stillQueued)
        {
            var repeated = await client.PUTAsync<
                StartDownloadTaskEndpoint,
                StartDownloadTaskEndpointRequest,
                BaseResultDTO
            >(new StartDownloadTaskEndpointRequest { DownloadTaskGuid = movie.Id });
            repeated.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
            repeated.Result.IsSuccess.ShouldBeTrue();
            repeated.Result.Errors.ShouldBeEmpty();
            (await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken)).Count.ShouldBe(2);
            await container.BackgroundJobScheduler.Start(CancellationToken);
        }
        await WaitForDatabaseConditionAsync(() =>
            updates.Count(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Completed) == 2
            && patches.Any(p => p.Upserts.Any(x => x.Id == file.Id && x.Status == DownloadStatus.Completed))
        );
        var jobs = updates.Where(x => x.JobType == JobTypes.MoveDownloadFileJob).ToList();
        jobs.Select(x => x.Status)
            .ShouldBe([JobStatus.Started, JobStatus.Completed, JobStatus.Started, JobStatus.Completed]);
        jobs[0].Id.ShouldBe(jobs[1].Id);
        jobs[2].Id.ShouldBe(jobs[3].Id);
        jobs[0].Id.ShouldNotBe(jobs[2].Id);
        var expectedJson = System.Text.Json.JsonSerializer.Serialize(
            new DownloadJobPayload(key),
            DefaultJsonSerializerOptions.ConfigStandard
        );
        foreach (var job in jobs)
            job.JsonString.ShouldBe(expectedJson);
        updates.ShouldNotContain(x => x.JobType == JobTypes.DownloadJob);
        (await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken)).ShouldBeEmpty();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.ParentId,
            saved.DownloadStatus,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, movie.Id, DownloadStatus.Completed, 8L, 8L));
        (await db.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
        fs.File.Exists(file.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(file.DestinationFilePath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    [Arguments("direct", false)]
    [Arguments("replacement", false)]
    [Arguments("full-stage", false)]
    [Arguments("direct", true)]
    [Arguments("replacement", true)]
    [Arguments("full-stage", true)]
    public async Task ShouldSetMoveErrorAndKeepSourceFile_WhenMoveFailsAfterCopy(string strategy, bool accessDenied)
    {
        // Arrange
        var moveFile = new Mock<IFile>(MockBehavior.Strict);
        var offsets = new List<long>();
        using var container = await CreateContainer(235690, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
            };
            config.OverrideServices = builder =>
                builder
                    .Register(ctx =>
                    {
                        var handler = new MoveFileWithResumeCommandHandler(ctx.Resolve<ILogger>(), moveFile.Object);
                        return new FakeCommandExecutor().Intercept<MoveFileWithResumeCommand, Result>(
                            (command, token) =>
                            {
                                offsets.Add(command.CurrentOffset);
                                return handler.ExecuteAsync(command, token);
                            }
                        );
                    })
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
        });
        using var setupDbContext = container.DbContext;
        var movie = await setupDbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .SingleAsync(CancellationToken);
        var downloadTask = movie.Children.Single();
        byte[] content = [42, 16, 79, 21, 99];
        movie.DownloadStatus = downloadTask.DownloadStatus = DownloadStatus.DownloadFinished;
        movie.DataTotal = downloadTask.DataTotal = downloadTask.DataReceived = content.Length;
        await setupDbContext.SaveChangesAsync(CancellationToken);
        var sourcePath = downloadTask.DownloadFilePath;
        var destinationPath = downloadTask.DestinationFilePath;
        var fileSystem = container.Resolve<IFileSystem>();
        fileSystem.Directory.CreateDirectory(downloadTask.DownloadDirectory);
        await fileSystem.File.WriteAllBytesAsync(sourcePath, content, CancellationToken);
        fileSystem.File.Exists(destinationPath).ShouldBeFalse();
        var overwrite = strategy != "direct";
        var stage = Path.Combine(
            downloadTask.DestinationDirectory,
            overwrite ? $".{downloadTask.Id:N}.reaptemp" : $".{downloadTask.Id:N}.new.reaptemp"
        );
        if (overwrite)
        {
            fileSystem.Directory.CreateDirectory(downloadTask.DestinationDirectory);
            await fileSystem.File.WriteAllBytesAsync(destinationPath, [9, 8, 7], CancellationToken);
            if (strategy == "full-stage")
                await fileSystem.File.WriteAllBytesAsync(stage, content, CancellationToken);
        }
        // Read-only files can still be unlinked on Unix. Fail only the final delete, after real sandbox I/O.
        moveFile.SetupGet(x => x.FileSystem).Returns(fileSystem);
        moveFile.Setup(x => x.Exists(stage)).Returns(() => fileSystem.File.Exists(stage));
        moveFile
            .Setup(x => x.Move(stage, destinationPath, overwrite))
            .Callback(() => fileSystem.File.Move(stage, destinationPath, overwrite));
        moveFile
            .Setup(x => x.Open(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(
                (string path, FileMode mode, FileAccess access, FileShare share) =>
                    fileSystem.File.Open(path, mode, access, share)
            );
        Exception failure = accessDenied ? new UnauthorizedAccessException(sourcePath) : new IOException(sourcePath);
        moveFile.Setup(x => x.Delete(sourcePath)).Throws(failure);

        // Act
        var startResult = await container.MoveDownloadFileScheduler.StartMoveDownloadFileJob(
            downloadTask.ToKey(),
            CancellationToken
        );
        await container.BackgroundJobScheduler.AwaitScheduler(CancellationToken);

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        startResult.Errors.Count.ShouldBe(0);

        await WaitForDatabaseConditionAsync(async () =>
        {
            using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
            var task = await dbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
            return task?.DownloadStatus == DownloadStatus.MoveError;
        });

        using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var downloadTaskDb = await dbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
        downloadTaskDb.ShouldNotBeNull();
        downloadTaskDb.DownloadStatus.ShouldBe(DownloadStatus.MoveError);

        moveFile.Verify(x => x.Delete(sourcePath), Times.Once());
        (await fileSystem.File.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await fileSystem.File.ReadAllBytesAsync(destinationPath, CancellationToken)).ShouldBe(content);
        var saved = await dbContext.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        saved.Id.ShouldBe(downloadTask.Id);
        saved.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
        saved.FileDataTransferred.ShouldBe(content.Length);
        var jobs = container.MockProgressHubService.JobStatusUpdateList;
        var notifications = ((MockNotificationHubService)container.Resolve<INotificationHubService>()).NotificationList;
        await WaitForDatabaseConditionAsync(() =>
            jobs.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Failed)
        );
        jobs.Where(x => x.JobType == JobTypes.MoveDownloadFileJob)
            .Select(x => x.Status)
            .ShouldBe([JobStatus.Started, JobStatus.Failed]);
        var jobKey = MoveDownloadFileJob.GetJobKey(downloadTask.Id);
        var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken);
        fileSystem.File.Exists(stage).ShouldBeFalse();
        saved.FileTransferSpeed.ShouldBe(0);
        saved.TimeRemaining.ShouldBe(0);
        var firstOffset = strategy == "full-stage" ? content.LongLength : 0L;
        offsets.ShouldBe([firstOffset]);
        var retries = triggers.Where(x => x.JobDataMap.ContainsKey("MoveRetryCount"));
        if (accessDenied)
        {
            await WaitForDatabaseConditionAsync(() => notifications.Count >= 2);
            notifications
                .Select(x => x.Message)
                .ShouldBe([failure.Message, $"Failed to delete source file after move: {sourcePath}"]);
            retries.ShouldBeEmpty();
            return;
        }

        notifications.ShouldBeEmpty();
        var retry = retries.ShouldHaveSingleItem();
        retry.JobDataMap.GetInt("MoveRetryCount").ShouldBe(1);
        // Run the scheduled retry now. It must verify the published bytes, not allocate a second staging file.
        moveFile.Setup(x => x.Delete(sourcePath)).Callback(() => fileSystem.File.Delete(sourcePath));
        var rescheduled = await container.BackgroundJobScheduler.RescheduleJob(
            retry.Key,
            retry.GetTriggerBuilder().StartNow().Build(),
            CancellationToken
        );
        rescheduled.ShouldNotBeNull();
        await WaitForDatabaseConditionAsync(
            async token =>
                jobs.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Completed)
                && !await container.BackgroundJobScheduler.Exists(jobKey, token),
            CancellationToken
        );
        jobs.Where(x => x.JobType == JobTypes.MoveDownloadFileJob)
            .Select(x => x.Status)
            .ShouldBe([JobStatus.Started, JobStatus.Failed, JobStatus.Started, JobStatus.Completed]);
        notifications.ShouldBeEmpty();
        offsets.ShouldBe([firstOffset, content.LongLength]);
        moveFile.Verify(x => x.Move(stage, destinationPath, overwrite), Times.Once());
        moveFile.Verify(x => x.Delete(sourcePath), Times.Exactly(2));
        fileSystem.File.Exists(sourcePath).ShouldBeFalse();
        fileSystem.Directory.GetFiles(downloadTask.DestinationDirectory).ShouldBe([destinationPath]);
        (await fileSystem.File.ReadAllBytesAsync(destinationPath, CancellationToken)).ShouldBe(content);
        var completed = await dbContext.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            completed.ToKey(),
            completed.DownloadStatus,
            completed.FileDataTransferred,
            completed.CurrentFileTransferBytesOffset
        ).ShouldBe((downloadTask.ToKey(), DownloadStatus.Completed, content.LongLength, content.LongLength));
        (await dbContext.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
    }

    [Test]
    public async Task ShouldScheduleSingleDeferredRetryWithIncrementingCountAndKeepSourceFile_WhenMoveFails()
    {
        // Arrange
        using var container = await CreateContainer(235691, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 3;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
                x.DownloadFileSizeInMb = 10;
            };

            config.FileSystemOptions = (system, dbContext) =>
            {
                var downloadTask = dbContext.DownloadTaskMovieFile.First();
                downloadTask.DownloadFilePath.ShouldNotBeNullOrEmpty();

                var directoryPath = system.Path.GetDirectoryName(downloadTask.DownloadFilePath);
                directoryPath.ShouldNotBeNullOrEmpty();
                system.Directory.CreateDirectory(directoryPath);
                using var file = system.File.Create(downloadTask.DownloadFilePath);
                file.SetLength(downloadTask.DataTotal);
            };

            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor().Intercept<MoveFileWithResumeCommand, Result>(
                            (moveCmd, _) =>
                                Task.FromResult(
                                    Result.Fail("Simulated move failure for {MoveCmdSourcePath}", moveCmd.SourcePath)
                                )
                        )
                    )
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
        });

        using var setupDbContext = container.DbContext;
        var downloadTasks = setupDbContext.DownloadTaskMovie.AsTracking().Include(x => x.Children).ToList();
        downloadTasks.ShouldNotBeNull();

        downloadTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        await setupDbContext.SaveChangesAsync(CancellationToken);

        var downloadTask = setupDbContext.DownloadTaskMovieFile.First();
        var sourcePath = downloadTask.DownloadFilePath;
        var jobKey = MoveDownloadFileJob.GetJobKey(downloadTask.Id);
        var before = DateTimeOffset.UtcNow;

        // Act
        var startResult = await container.MoveDownloadFileScheduler.StartMoveDownloadFileJob(
            downloadTask.ToKey(),
            CancellationToken
        );
        await container.BackgroundJobScheduler.AwaitScheduler(CancellationToken);

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        startResult.Errors.Count.ShouldBe(0);

        await WaitForDatabaseConditionAsync(async () =>
        {
            using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
            var task = await dbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
            return task?.DownloadStatus == DownloadStatus.MoveError;
        });

        using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var downloadTaskDb = await dbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
        downloadTaskDb.ShouldNotBeNull();
        downloadTaskDb.DownloadStatus.ShouldBe(DownloadStatus.MoveError);

        container
            .Resolve<IFileSystem>()
            .File.Exists(sourcePath)
            .ShouldBeTrue("Source file should remain when move fails");

        var jobs = container.MockProgressHubService.JobStatusUpdateList;
        await WaitForDatabaseConditionAsync(() =>
            jobs.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Failed)
        );
        jobs.Where(x => x.JobType == JobTypes.MoveDownloadFileJob)
            .Select(x => x.Status)
            .ShouldBe([JobStatus.Started, JobStatus.Failed]);
        var notifications = ((MockNotificationHubService)container.Resolve<INotificationHubService>()).NotificationList;
        notifications.ShouldBeEmpty();
        var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken);
        var retryTrigger = triggers.Where(x => x.JobDataMap.ContainsKey("MoveRetryCount")).ShouldHaveSingleItem();
        retryTrigger.JobDataMap.GetInt("MoveRetryCount").ShouldBe(1);
        retryTrigger.JobKey.ShouldBe(jobKey);
        retryTrigger.StartTimeUtc.ShouldBeInRange(before.AddMinutes(1), DateTimeOffset.UtcNow.AddMinutes(1));
        ((ISimpleTrigger)retryTrigger).RepeatCount.ShouldBe(0);
    }

    [Test]
    public async Task ShouldStopSchedulingRetriesAndKeepSourceFile_WhenRetryAllowanceIsExhausted()
    {
        // Arrange
        using var container = await CreateContainer(235692, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 3;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
                x.DownloadFileSizeInMb = 10;
            };

            config.FileSystemOptions = (system, dbContext) =>
            {
                var downloadTask = dbContext.DownloadTaskMovieFile.First();
                downloadTask.DownloadFilePath.ShouldNotBeNullOrEmpty();

                var directoryPath = system.Path.GetDirectoryName(downloadTask.DownloadFilePath);
                directoryPath.ShouldNotBeNullOrEmpty();
                system.Directory.CreateDirectory(directoryPath);
                using var file = system.File.Create(downloadTask.DownloadFilePath);
                file.SetLength(downloadTask.DataTotal);
            };

            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor().Intercept<MoveFileWithResumeCommand, Result>(
                            (moveCmd, _) =>
                                Task.FromResult(
                                    Result.Fail("Simulated move failure for {MoveCmdSourcePath}", moveCmd.SourcePath)
                                )
                        )
                    )
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
        });

        using var setupDbContext = container.DbContext;
        var downloadTasks = setupDbContext.DownloadTaskMovie.AsTracking().Include(x => x.Children).ToList();
        downloadTasks.ShouldNotBeNull();

        downloadTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        await setupDbContext.SaveChangesAsync(CancellationToken);

        var downloadTask = setupDbContext.DownloadTaskMovieFile.First();
        var sourcePath = downloadTask.DownloadFilePath;
        var jobKey = MoveDownloadFileJob.GetJobKey(downloadTask.Id);

        var job = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(jobKey)
            .UsingJobData(new MoveDownloadFileJobPayload(downloadTask.ToKey()).ToJobDataMap())
            .Build();
        var exhaustedTrigger = TriggerBuilder
            .Create()
            .WithIdentity($"{jobKey.Name}_exhausted", jobKey.Group)
            .ForJob(job)
            .StartNow()
            .UsingJobData("MoveRetryCount", 5)
            .WithSimpleSchedule(x => x.WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow))
            .Build();

        // Act
        await container.BackgroundJobScheduler.ScheduleJob(job, exhaustedTrigger, cancellationToken: CancellationToken);
        await container.BackgroundJobScheduler.AwaitScheduler(CancellationToken);

        // Assert
        await WaitForDatabaseConditionAsync(async () =>
        {
            using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
            var task = await dbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
            return task?.DownloadStatus == DownloadStatus.MoveError;
        });

        using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var downloadTaskDb = await dbContext.GetDownloadTaskAsync(downloadTask.ToKey(), CancellationToken);
        downloadTaskDb.ShouldNotBeNull();
        downloadTaskDb.DownloadStatus.ShouldBe(DownloadStatus.MoveError);

        container
            .Resolve<IFileSystem>()
            .File.Exists(sourcePath)
            .ShouldBeTrue("Source file should remain when the retry allowance is exhausted");

        IReadOnlyCollection<ITrigger> remainingTriggers = [];
        var remainingDeadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < remainingDeadline)
        {
            remainingTriggers = await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken);
            if (remainingTriggers.Count == 0)
                break;

            await Task.Delay(50, CancellationToken);
        }

        var notifications = ((MockNotificationHubService)container.Resolve<INotificationHubService>()).NotificationList;
        await WaitForDatabaseConditionAsync(() => notifications.Count > 0);
        notifications.ShouldHaveSingleItem().Message.ShouldContain(sourcePath);
        remainingTriggers.ShouldBeEmpty("No retry trigger should remain when the retry allowance is exhausted");
    }
}
