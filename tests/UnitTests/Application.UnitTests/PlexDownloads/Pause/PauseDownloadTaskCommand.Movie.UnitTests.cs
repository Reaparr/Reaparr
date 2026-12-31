namespace Reaparr.Application.UnitTests;

public class PauseDownloadTaskCommandMovieUnitTests : BaseCommandUnitTest<PauseDownloadTaskCommand>
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRejectEmptyOrMissingSelection_WithoutSchedulingWork(bool empty)
    {
        // Arrange
        await SetupDatabase(34006);
        var id = empty ? Guid.Empty : Guid.Parse("f39c8219-c24a-44ee-93ea-64f77267a82d");

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBe(empty);
        result.Has404NotFoundError().ShouldBe(!empty);
        result.Errors.Count.ShouldBe(empty ? 2 : 1);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenTheDownloadTaskCouldNotBeStopped()
    {
        // Arrange
        await SetupDatabase(30082, config => config.MovieDownloadTasksCount = 2);
        var movieDownloadTasks = await IDbContext.DownloadTaskMovie.ToListAsync(CancellationToken);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>(), true, true))
            .ReturnsAsync(Result.Fail("Error"));

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(movieDownloadTasks.First().Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldNotBe(true);
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldHaveSetMovieDownloadTasksToPaused_WhenAtLeastOneValidIdIsGiven()
    {
        // Arrange
        await SetupDatabase(9999, config => config.MovieDownloadTasksCount = 2);
        var movieDownloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            cancellationToken: CancellationToken
        );
        var testDownloadTask = movieDownloadTasks.First().ToKey();

        var downloadableTasks = await IDbContext.GetDownloadableChildTaskKeys(testDownloadTask, CancellationToken);
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == downloadableTasks.First().Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        var target = downloadableTasks.Single();
        var control = (
            await IDbContext.DownloadTaskMovieFile.SingleAsync(x => x.Id != target.Id, CancellationToken)
        ).ToKey();
        (await IDbContext.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Downloading);
        (await IDbContext.GetDownloadStatusAsync(control)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(target, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(target, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(testDownloadTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await IDbContext.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Paused);
        (await IDbContext.GetDownloadStatusAsync(testDownloadTask)).ShouldBe(DownloadStatus.Paused);
        (await IDbContext.GetDownloadStatusAsync(control)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldStartOnlyWaitingFile_WhenPauseRemovesQueuedTriggerOrBeatsListener(bool running)
    {
        // Arrange
        await SetupDatabase(34007, c => c.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = files[0].ToKey();
        var waiting = files[1].ToKey();
        waiting.PlexServerId.ShouldBe(target.PlexServerId);
        if (running)
            (await db.SetDownloadStatus(target, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b =>
        {
            b.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        using var shutdown = new CancellationTokenSource();
        var shutdownToken = shutdown.Token;
        var interrupted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<DownloadTaskKey>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(target, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(target, CancellationToken, true, true))
            .Returns(() =>
            {
                interrupted.SetResult();
                return release.Task;
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(target.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), shutdownToken))
            .Callback((DownloadTaskKey key, CancellationToken _) => started.TrySetResult(key))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var pending = TestHandlerExecuteAsync(new PauseDownloadTaskCommand(files[0].ParentId));
        try
        {
            await interrupted.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            if (running)
            {
                var early = await queue.CheckDownloadQueueServer(target.PlexServerId, CancellationToken);
                early.IsSuccess.ShouldBeTrue();
                early.Errors.ShouldBeEmpty();
                early.Value.ShouldBeNull();
            }
            scheduler.Verify(x => x.GetCurrentlyDownloadingKeysByServer(target.PlexServerId), Times.Never());
            queue.IsBusy.ShouldBeFalse();
        }
        finally
        {
            release.TrySetResult(Result.Ok());
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(files[0].ToParentKey())).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
        queue.IsBusy.ShouldBeTrue();
        var setup = queue.Setup(shutdown.Token);
        try
        {
            (setup.IsSuccess, setup.Errors.Count).ShouldBe((true, 0));
            (await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken)).ShouldBe(waiting);
        }
        finally
        {
            await shutdown.CancelAsync();
            await queue.WaitForShutdownAsync(CancellationToken);
        }
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldWaitOnlyForAutomaticDispatch_WhenPauseArrivesBeforeQuartzAcceptsJob(bool automatic)
    {
        // Arrange
        await SetupDatabase(34008, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b =>
        {
            b.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        var admission = Mock.Container.Resolve<DownloadAdmission>();
        using var manual = automatic ? null : await admission.EnterStartAsync(key.PlexServerId, CancellationToken);
        var scheduling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(automatic ? Times.Once() : Times.Never());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, CancellationToken))
            .Returns(() =>
            {
                scheduling.SetResult();
                return release.Task;
            })
            .Verifiable(automatic ? Times.Once() : Times.Never());
        scheduler
            .Setup(x => x.IsDownloading(key, CancellationToken))
            .ReturnsAsync(() => release.Task.IsCompletedSuccessfully)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(automatic ? Times.Once() : Times.Never());

        // Act
        var dispatch = automatic ? queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken) : null;
        if (automatic)
            await scheduling.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var pending = TestHandlerExecuteAsync(new PauseDownloadTaskCommand(key.Id));
        try
        {
            if (automatic)
            {
                pending.IsCompleted.ShouldBeFalse();
                scheduler.Verify(x => x.IsDownloading(key, CancellationToken), Times.Never());
            }
            else
                await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            release.TrySetResult(Result.Ok());
        }
        if (dispatch is not null)
        {
            var scheduled = await dispatch.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (scheduled.IsSuccess, scheduled.Errors.Count).ShouldBe((true, 0));
            scheduled.Value.ShouldNotBeNull().ToKey().ShouldBe(key);
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Paused);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotResetProgressOrStatus_WhenFileTaskIsMoveFinished()
    {
        // Regression: a MoveFinished task must be skipped by the pause handler.
        // Previously, ResetDownloadTaskProgress zeroed DataReceived, FileDataTransferred,
        // and CurrentFileTransferBytesOffset, causing the progress to visually reset to 0%
        // while the file was already fully moved to its destination.
        // Arrange
        await SetupDatabase(57001, config =>
        {
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var fileTask = await dbContext.DownloadTaskMovieFile.AsTracking().FirstAsync(CancellationToken);
        var parentTask = await dbContext.DownloadTaskMovie.AsTracking().FirstAsync(CancellationToken);

        // Seed a fully-moved state
        fileTask.DownloadStatus = DownloadStatus.MoveFinished;
        fileTask.DataTotal = 500_000_000;
        fileTask.DataReceived = 500_000_000;
        fileTask.FileDataTransferred = 500_000_000;
        fileTask.CurrentFileTransferBytesOffset = 500_000_000;
        await dbContext.SaveChangesAsync(CancellationToken);

        // These should never be called for a MoveFinished task
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk()
            .Verifiable(Times.Never);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var after = await IDbContext.GetDownloadTaskFileAsync(fileTask.ToKey(), CancellationToken);
        after.ShouldNotBeNull();
        after.DownloadStatus.ShouldBe(DownloadStatus.MoveFinished); // status must not change
        after.FileDataTransferred.ShouldBe(500_000_000L); // transfer bytes must not reset
        after.CurrentFileTransferBytesOffset.ShouldBe(500_000_000L); // offset must not reset
        after.DataReceived.ShouldBe(500_000_000L); // download bytes must not reset
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }

    [Test]
    public async Task ShouldPreserveTransferProgressAndSetMovePaused_WhenFileTaskIsDownloadFinished()
    {
        // Arrange
        await SetupDatabase(57002, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var fileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var parentTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == fileTask.Id)
            .ExecuteUpdateAsync(
                update =>
                    update
                        .SetProperty(x => x.DownloadStatus, DownloadStatus.DownloadFinished)
                        .SetProperty(x => x.DataTotal, 400_000_000L)
                        .SetProperty(x => x.DataReceived, 400_000_000L),
                CancellationToken
            );

        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(fileTask.ToKey(), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext.GetDownloadTaskFileAsync(fileTask.ToKey(), CancellationToken);
        after.ShouldNotBeNull();
        after.DownloadStatus.ShouldBe(DownloadStatus.MovePaused);
        (await dbContext.GetDownloadStatusAsync(parentTask.ToKey())).ShouldBe(DownloadStatus.MovePaused);
        after.DataTotal.ShouldBe(400_000_000L);
        after.DataReceived.ShouldBe(400_000_000L);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPreserveDirectDownloadSnapshot_WhenPausingDownloadingTask()
    {
        // Arrange
        await SetupDatabase(57003, config => config.MovieDownloadTasksCount = 1);

        var dbContext = IDbContext;
        var fileTask = await dbContext.DownloadTaskMovieFile.AsTracking().FirstAsync(CancellationToken);
        var parentTask = await dbContext.DownloadTaskMovie.AsTracking().FirstAsync(CancellationToken);

        var snapshot = new DirectDownloadSnapshot
        {
            SaveProgress = 51.2,
            Status = 2,
            Urls = ["https://example.test/file.mkv"],
            TotalFileSize = 1_000_000,
            FileName = fileTask.FileName,
            DownloadingFileExtension = ".reaptemp",
            IsSupportDownloadInRange = true,
            Chunks =
            [
                new DirectDownloadSnapshotChunk
                {
                    Id = Guid.NewGuid().ToString(),
                    Start = 0,
                    End = 499_999,
                    Position = 123_456,
                    MaxTryAgainOnFailure = 3,
                    Timeout = 1000,
                },
            ],
        };

        fileTask.DownloadStatus = DownloadStatus.Downloading;
        fileTask.DataReceived = 123_456;
        fileTask.DownloadSpeed = 999;
        fileTask.DirectDownloadSnapshot = snapshot;
        await dbContext.SaveChangesAsync(CancellationToken);

        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.IsDownloading(fileTask.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(fileTask.ToKey(), CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await IDbContext.GetDownloadTaskFileAsync(fileTask.ToKey(), CancellationToken);
        after.ShouldNotBeNull();
        (after.DownloadStatus, after.DataReceived, after.DownloadSpeed).ShouldBe((DownloadStatus.Paused, 123_456L, 0L));
        JsonSerializer.Serialize(after.DirectDownloadSnapshot).ShouldBe(JsonSerializer.Serialize(snapshot));
        (await IDbContext.GetDownloadStatusAsync(parentTask.ToKey())).ShouldBe(DownloadStatus.Paused);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldStopDownloadTaskJobAndSetAutoPaused_WhenAutoPauseIsTrueAndChildIsActivelyDownloading()
    {
        // Arrange
        await SetupDatabase(67004, config => config.MovieDownloadTasksCount = 1);

        var db = IDbContext;
        var parentTask = await db.DownloadTaskMovie.SingleAsync(CancellationToken);
        var childKey = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        (await db.SetDownloadStatus(childKey, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.IsDownloading(It.Is<DownloadTaskKey>(key => key.Id == childKey.Id), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(true);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.StopDownloadTaskJob(
                    It.Is<DownloadTaskKey>(key => key.Id == childKey.Id),
                    It.IsAny<CancellationToken>(),
                    true,
                    true
                )
            )
            .ReturnOk()
            .Verifiable(Times.Once);
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadPausedAsync(childKey.Id, childKey.Type, DownloadStatus.AutoPaused))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id, AutoPause: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StopDownloadTaskJob(
                        It.Is<DownloadTaskKey>(key => key.Id == childKey.Id),
                        It.IsAny<CancellationToken>(),
                        true,
                        true
                    ),
                Times.Once
            );
        result.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(childKey)).ShouldBe(DownloadStatus.AutoPaused);
        (await db.GetDownloadStatusAsync(parentTask.ToKey())).ShouldBe(DownloadStatus.AutoPaused);
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSetAutoMovePaused_WhenAutoPauseIsTrueAndStatusIsMoving()
    {
        // Arrange
        await SetupDatabase(67002, config => config.MovieDownloadTasksCount = 1);

        var parentTask = await IDbContext.DownloadTaskMovie.AsTracking().FirstAsync(CancellationToken);
        var childTask = await IDbContext.DownloadTaskMovieFile.AsTracking().FirstAsync(CancellationToken);

        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == childTask.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Moving)
                        .SetProperty(x => x.FileTransferSpeed, 2048),
                CancellationToken
            );

        SetupDependencies(builder =>
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>()
        );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id, AutoPause: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var updated = await IDbContext.GetDownloadTaskFileAsync(childTask.ToKey(), CancellationToken);
        updated.ShouldNotBeNull();
        updated.DownloadStatus.ShouldBe(DownloadStatus.AutoMovePaused);
        updated.FileTransferSpeed.ShouldBe(0);
    }

    [Test]
    public async Task ShouldStopMoveDownloadFileJobAndSetAutoMovePaused_WhenAutoPauseIsTrueAndChildIsActivelyMoving()
    {
        // Arrange
        await SetupDatabase(67005, config => config.MovieDownloadTasksCount = 1);

        var parentTask = await IDbContext.DownloadTaskMovie.AsTracking().FirstAsync(CancellationToken);
        var childTask = await IDbContext.DownloadTaskMovieFile.AsTracking().FirstAsync(CancellationToken);

        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == childTask.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Moving)
                        .SetProperty(x => x.FileTransferSpeed, 2048),
                CancellationToken
            );

        SetupDependencies(builder =>
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>()
        );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.StopMoveDownloadFileJob(
                    It.Is<DownloadTaskKey>(k => k == childTask.ToKey()),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnOk()
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id, AutoPause: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.Is<DownloadTaskKey>(k => k == childTask.ToKey()), CancellationToken),
                Times.Once
            );

        var updated = await IDbContext.GetDownloadTaskFileAsync(childTask.ToKey(), CancellationToken);
        updated.ShouldNotBeNull();
        updated.DownloadStatus.ShouldBe(DownloadStatus.AutoMovePaused);
        updated.FileTransferSpeed.ShouldBe(0);
    }

    [Test]
    public async Task ShouldSetAutoPaused_WhenAutoPauseIsTrueAndTaskIsNotActivelyDownloading()
    {
        // Arrange
        await SetupDatabase(67003, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var parentTask = await db.DownloadTaskMovie.SingleAsync(CancellationToken);
        var childTask = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        childTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(childTask.ToKey(), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act

        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(parentTask.Id, AutoPause: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(childTask.ToKey())).ShouldBe(DownloadStatus.AutoPaused);
        (await db.GetDownloadStatusAsync(parentTask.ToKey())).ShouldBe(DownloadStatus.AutoPaused);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }
}
