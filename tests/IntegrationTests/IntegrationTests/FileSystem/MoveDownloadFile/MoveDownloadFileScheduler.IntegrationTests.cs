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
    }

    [Test]
    public async Task ShouldKeepResumablePrefixWithoutRetry_WhenCopyIsCancelled()
    {
        // Arrange: stop at a known write boundary rather than racing a timer against Quartz.
        byte[] content = [1, 3, 5, 7, 9, 11, 13, 15];
        var prefix = content[..3];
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
                        var file = ctx.Resolve<IFile>();
                        return new FakeCommandExecutor().Intercept<MoveFileWithResumeCommand, Result>(
                            async (move, ct) =>
                            {
                                await file.WriteAllBytesAsync(move.TargetPath, prefix, ct);
                                move.Progress(
                                    new MoveFileTransferProgressDTO
                                    {
                                        Transferred = prefix.Length,
                                        DataTotal = move.DataTotal,
                                        FileTransferSpeed = 1,
                                    }
                                );
                                return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommand));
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
        persisted.CurrentFileTransferBytesOffset.ShouldBe(prefix.Length);
        persisted.FileDataTransferred.ShouldBe(prefix.Length);
        (await fs.File.ReadAllBytesAsync(fileTask.DownloadFilePath, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(fileTask.DestinationFilePath, CancellationToken)).ShouldBe(prefix);
        var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(
            MoveDownloadFileJob.GetJobKey(key.Id),
            CancellationToken
        );
        triggers.ShouldNotContain(x => x.JobDataMap.ContainsKey("MoveRetryCount"));
    }

    [Test]
    public async Task ShouldSetMoveErrorAndKeepSourceFile_WhenMoveFailsAfterCopy()
    {
        // Arrange
        var moveFile = new Mock<IFile>(MockBehavior.Strict);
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
                            handler.ExecuteAsync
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
        // Read-only files can still be unlinked on Unix. Fail only the final delete, after real sandbox I/O.
        moveFile.SetupGet(x => x.FileSystem).Returns(fileSystem);
        moveFile.Setup(x => x.Exists(destinationPath)).Returns(() => fileSystem.File.Exists(destinationPath));
        moveFile
            .Setup(x => x.Open(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(
                (string path, FileMode mode, FileAccess access, FileShare share) =>
                    fileSystem.File.Open(path, mode, access, share)
            );
        moveFile.Setup(x => x.Delete(sourcePath)).Throws(new UnauthorizedAccessException(sourcePath));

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
        await WaitForDatabaseConditionAsync(() =>
            jobs.Any(x => x.JobType == JobTypes.MoveDownloadFileJob && x.Status == JobStatus.Failed)
        );
        jobs.Where(x => x.JobType == JobTypes.MoveDownloadFileJob)
            .Select(x => x.Status)
            .ShouldBe([JobStatus.Started, JobStatus.Failed]);
        var jobKey = MoveDownloadFileJob.GetJobKey(downloadTask.Id);
        var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken);
        triggers
            .Where(x => x.JobDataMap.ContainsKey("MoveRetryCount"))
            .ShouldHaveSingleItem()
            .JobDataMap.GetInt("MoveRetryCount")
            .ShouldBe(1);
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

        ITrigger? retryTrigger = null;
        var retryDeadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < retryDeadline)
        {
            var triggers = await container.BackgroundJobScheduler.GetTriggersOfJob(jobKey, CancellationToken);
            retryTrigger = triggers.SingleOrDefault(x => x.JobDataMap.ContainsKey("MoveRetryCount"));
            if (retryTrigger is not null)
                break;

            await Task.Delay(50, CancellationToken);
        }

        retryTrigger.ShouldNotBeNull();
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

        remainingTriggers.ShouldBeEmpty("No retry trigger should remain when the retry allowance is exhausted");
    }
}
