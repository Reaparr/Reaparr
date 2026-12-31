using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class StopDownloadTaskCommandMoveQueueUnitTests : BaseCommandUnitTest<StopDownloadTaskCommand>
{
    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, false, true)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(false, true, false)]
    public async Task ShouldContinueWaitingMoveOnlyAfterCurrentMoveIsStopped_UnlessStopFailsOrHostStops(
        bool stopFails,
        bool shuttingDown,
        bool resolved
    )
    {
        // Arrange
        SetupDependencies(builder =>
        {
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            builder.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>();
        });
        await SetupDatabase(33002, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMovieFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(2);
        var target = files[0];
        var waiting = files[1];
        target.DirectoryMeta.DownloadRootPath = Mock
            .Container.Resolve<IPathProvider>()
            .DefaultDownloadsDestinationFolder;
        target.DownloadStatus = DownloadStatus.Moving;
        target.FileDataTransferred = 2;
        target.CurrentFileTransferBytesOffset = 2;
        waiting.DownloadStatus = DownloadStatus.DownloadFinished;
        await dbContext.SaveChangesAsync(CancellationToken);
        var targetKey = target.ToKey();
        var waitingKey = waiting.ToKey();
        var waitingBefore = (
            waiting.Id,
            waiting.DownloadStatus,
            waiting.CurrentFileTransferBytesOffset,
            waiting.FileDataTransferred
        );
        byte[] bytes = [11, 22, 33, 44];
        SetupFileSystem(fs => fs.AddFile(target.DownloadFilePath, new MockFileData(bytes)));
        var command = resolved
            ? new StopDownloadTaskCommand(targetKey, deleteFiles: false)
            : new StopDownloadTaskCommand(target.Id, DeleteFiles: false);
        using var stopping = new CancellationTokenSource();
        if (shuttingDown)
            await stopping.CancelAsync();
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(stopping.Token);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(targetKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(targetKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(targetKey, CancellationToken))
            .ReturnsAsync(stopFails ? Result.Fail("Cannot stop move") : Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(waitingKey, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(!stopFails && !shuttingDown ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBe(stopFails);
        result.Errors.Count.ShouldBe(stopFails ? 1 : 0);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(targetKey, CancellationToken))!;
        (
            persisted.Id,
            persisted.DownloadStatus,
            persisted.CurrentFileTransferBytesOffset,
            persisted.FileDataTransferred
        ).ShouldBe(
            (
                target.Id,
                stopFails ? DownloadStatus.Moving : DownloadStatus.Stopped,
                stopFails ? 2L : 0L,
                stopFails ? 2L : 0L
            )
        );
        var retained = (await dbContext.GetDownloadTaskFileAsync(waitingKey, CancellationToken))!;
        (
            retained.Id,
            retained.DownloadStatus,
            retained.CurrentFileTransferBytesOffset,
            retained.FileDataTransferred
        ).ShouldBe(waitingBefore);
        (
            await Mock
                .Container.Resolve<IFileSystem>()
                .File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)
        ).ShouldBe(bytes);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.Is<DownloadTaskKey>(key => key != waitingKey),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(DownloadStatus.Downloading, false)]
    [Arguments(DownloadStatus.Queued, false)]
    [Arguments(DownloadStatus.Moving, false)]
    [Arguments(DownloadStatus.DownloadFinished, false)]
    [Arguments(DownloadStatus.Downloading, true)]
    [Arguments(DownloadStatus.Moving, true)]
    public async Task ShouldKeepOnlyInterruptedRevisionPaused_WhenCleanupFails(DownloadStatus before, bool superseded)
    {
        // Arrange
        await SetupDatabase(33012, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var moving = before is DownloadStatus.Moving or DownloadStatus.DownloadFinished;
        file.DownloadStatus = before;
        file.DataTotal = 1000;
        file.DataReceived = moving ? 1000 : 375;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = moving ? 200 : 0;
        file.DownloadSpeed = moving ? 0 : 42;
        file.FileTransferSpeed = moving ? 42 : 0;
        await db.SaveChangesAsync(CancellationToken);
        await db.DetermineDownloadStatus(key, CancellationToken);
        SetupDependencies(b =>
        {
            b.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var queue = Mock.Create<DownloadQueue>();
        var failure = Result.Fail(new ExceptionalError(new IOException("Partial is locked")));
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(!moving).Verifiable(Times.Once());
        downloads
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(true)
            .Verifiable(superseded && !moving ? Times.Once() : Times.Never());
        downloads
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(moving ? Times.Never() : Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.IsDownloadFileMoving(key, CancellationToken)).ReturnsAsync(moving).Verifiable(Times.Once());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(moving ? Times.Once() : Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(moving ? Times.Once() : Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c => c.Keys.SequenceEqual(new[] { key })),
                    CancellationToken
                )
            )
            .Returns(() =>
            {
                cleanup.SetResult();
                return release.Task;
            })
            .Verifiable(Times.Once());

        // Act
        var pending = TestHandlerExecuteAsync(new StopDownloadTaskCommand(key));
        var paused = moving ? DownloadStatus.MovePaused : DownloadStatus.Paused;
        try
        {
            await cleanup.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            queue.IsBusy.ShouldBeFalse();
            if (superseded)
            {
                var pause = await dispatcher.TryChangeStatusAsync(key, before, 0L, paused, CancellationToken);
                (pause.Committed, pause.Outcome.IsSuccess, pause.Outcome.Errors.Count).ShouldBe((true, true, 0));
                var resume = await dispatcher.TryChangeStatusAsync(key, paused, 1L, before, CancellationToken);
                (resume.Committed, resume.Outcome.IsSuccess, resume.Outcome.Errors.Count).ShouldBe((true, true, 0));
            }
        }
        finally
        {
            release.TrySetResult(failure);
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.ShouldBeSameAs(failure);
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(failure.Errors.Single());
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        var expected = superseded ? before : paused;
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, expected, file.DataReceived, file.FileDataTransferred, file.CurrentFileTransferBytesOffset));
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(superseded ? 2L : 1L);
        queue.IsBusy.ShouldBe(!moving);
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldContinueNextDownload_WhenStopDisconnectsAfterInterruption(bool cancelledDuringProbe)
    {
        // Arrange
        await SetupDatabase(33013, c => c.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = files[0].ToKey();
        var waiting = files[1].ToKey();
        waiting.PlexServerId.ShouldBe(target.PlexServerId);
        files[0].DownloadStatus = DownloadStatus.Downloading;
        files[0].DataReceived = 324;
        files[0].DownloadSpeed = 42;
        await db.SaveChangesAsync(CancellationToken);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b =>
        {
            b.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        using var request = new CancellationTokenSource();
        using var shutdown = new CancellationTokenSource();
        var shutdownToken = shutdown.Token;
        var token = request.Token;
        Action cancel = request.Cancel;
        var started = new TaskCompletionSource<DownloadTaskKey>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads.Setup(x => x.IsDownloading(target, token)).ReturnsAsync(true).Verifiable(Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(target, token, true, true))
            .Callback(() =>
            {
                if (!cancelledDuringProbe)
                    cancel();
            })
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.IsDownloadFileMoving(target, token))
            .Callback(request.Cancel)
            .ThrowsAsync(new OperationCanceledException(token))
            .Verifiable(cancelledDuringProbe ? Times.Once() : Times.Never());
        downloads
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(target.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        downloads
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), shutdownToken))
            .Callback((DownloadTaskKey key, CancellationToken _) => started.TrySetResult(key))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Mock.Create<StopDownloadTaskCommandHandler>()
            .ExecuteAsync(new StopDownloadTaskCommand(target), token);

        // Assert
        request.IsCancellationRequested.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var saved = await db
            .DownloadTaskMovieFile.AsNoTracking()
            .SingleAsync(x => x.Id == target.Id, CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DownloadSpeed).ShouldBe(
            (target, DownloadStatus.Paused, 324L, 0L)
        );
        (await db.GetDownloadStatusAsync(files[0].ToParentKey())).ShouldBe(DownloadStatus.Paused);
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
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReleaseOnlyAfterTheLastControl_WhenASecondStopIsCancelled(bool cancelWhileWaiting)
    {
        // Arrange
        await SetupDatabase(33014, c => c.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = files[0].ToKey();
        var waiting = files[1].ToKey();
        waiting.PlexServerId.ShouldBe(target.PlexServerId);
        (await db.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b =>
        {
            b.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        var admission = Mock.Container.Resolve<DownloadAdmission>();
        var automatic = admission.TryEnterQueue(target.PlexServerId).ShouldNotBeNull();
        using var request = new CancellationTokenSource();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(target, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(target, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(target, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        using var shutdown = new CancellationTokenSource();
        var shutdownToken = shutdown.Token;
        var started = new TaskCompletionSource<DownloadTaskKey>(TaskCreationOptions.RunContinuationsAsynchronously);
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
        using (queue.DeferChecks([target.PlexServerId, waiting.PlexServerId]))
        {
            var pending = TestHandlerExecuteAsync(new StopDownloadTaskCommand(target, deleteFiles: false));
            try
            {
                pending.IsCompleted.ShouldBeFalse();
                if (cancelWhileWaiting)
                {
                    var cancelled = Mock.Create<StopDownloadTaskCommandHandler>()
                        .ExecuteAsync(new StopDownloadTaskCommand(waiting), request.Token);
                    cancelled.IsCompleted.ShouldBeFalse();
                    await request.CancelAsync();
                    var withdrawn = await cancelled.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
                    withdrawn.IsCancelled.ShouldBeTrue();
                    withdrawn.Errors.Count.ShouldBe(1);
                }
                scheduler.Verify(
                    x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                    Times.Never()
                );
            }
            finally
            {
                automatic.Dispose();
            }
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
            var early = await queue.CheckDownloadQueueServer(target.PlexServerId, CancellationToken);
            (early.IsSuccess, early.Errors.Count).ShouldBe((true, 0));
            early.Value.ShouldBeNull();
            queue.IsBusy.ShouldBeFalse();
        }

        // Assert
        (await db.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Stopped);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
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
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.Restarting)]
    public async Task ShouldStopOnlyTheObservedRefresh_WhenParentHasNoRunningJobs(DownloadStatus final)
    {
        // Arrange
        await SetupDatabase(33009, c =>
        {
            c.TvShowDownloadTasksCount = 1;
            c.TvShowSeasonDownloadTasksCount = 1;
            c.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        keys.Count.ShouldBe(3);
        var files = await db.DownloadTaskTvShowEpisodeFile.AsTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        var active = keys[0];
        files[active.Id].DownloadStatus = DownloadStatus.Restarting;
        files[keys[1].Id].DownloadStatus = DownloadStatus.Paused;
        files[keys[1].Id].DataReceived = 237;
        files[keys[2].Id].DownloadStatus = DownloadStatus.Queued;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        (await db.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.Restarting);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var inspecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        foreach (var key in keys)
        {
            downloads
                .Setup(x => x.IsDownloading(key, CancellationToken))
                .Returns(async () =>
                {
                    if (key == active)
                    {
                        inspecting.SetResult();
                        await proceed.Task.WaitAsync(CancellationToken);
                    }
                    return false;
                })
                .Verifiable(Times.Once());
            moves
                .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
                .ReturnsAsync(false)
                .Verifiable(Times.Once());
        }

        // Act
        var pending = TestHandlerExecuteAsync(new StopDownloadTaskCommand(show.Id) { PartialsOnly = true });
        try
        {
            await inspecting.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            if (final != DownloadStatus.Stopped)
            {
                var next = final == DownloadStatus.Queued ? DownloadStatus.Queued : DownloadStatus.Stopped;
                var change = await dispatcher.TryChangeStatusAsync(
                    active,
                    DownloadStatus.Restarting,
                    0L,
                    next,
                    CancellationToken
                );
                change.Committed.ShouldBeTrue();
                change.Outcome.IsSuccess.ShouldBeTrue();
                if (final == DownloadStatus.Restarting)
                {
                    var newer = await dispatcher.TryChangeStatusAsync(
                        active,
                        DownloadStatus.Stopped,
                        1L,
                        final,
                        CancellationToken
                    );
                    newer.Committed.ShouldBeTrue();
                    newer.Outcome.IsSuccess.ShouldBeTrue();
                }
            }
        }
        finally
        {
            proceed.TrySetResult();
        }
        var result = await pending;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var after = await IDbContext.DownloadTaskTvShowEpisodeFile.ToDictionaryAsync(x => x.Id, CancellationToken);
        after.Keys.Order().ShouldBe(files.Keys.Order());
        foreach (var key in keys)
        {
            var before = files[key.Id];
            var saved = after[key.Id];
            (saved.ParentId, saved.DownloadStatus, saved.DataReceived, saved.FileLocationUrl).ShouldBe(
                (
                    before.ParentId,
                    key == active ? final : before.DownloadStatus,
                    before.DataReceived,
                    before.FileLocationUrl
                )
            );
        }
        (await db.GetDownloadStatusAsync(files[active.Id].ToParentKey())).ShouldBe(final);
        dispatcher.GetLifecycleRevision(active.Id).ShouldBe(final == DownloadStatus.Restarting ? 2L : 1L);
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.MoveFinished)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldDeleteOnlyActivePartial_WhenSiblingRenameWinsParentStop(DownloadStatus final)
    {
        // Arrange
        await SetupDatabase(33008, c =>
        {
            c.TvShowDownloadTasksCount = 1;
            c.TvShowSeasonDownloadTasksCount = 1;
            c.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        keys.Count.ShouldBe(3);
        var files = await db.DownloadTaskTvShowEpisodeFile.AsTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        var moving = files[keys[0].Id];
        var active = files[keys[1].Id];
        var idle = files[keys[2].Id];
        moving.DownloadStatus = DownloadStatus.Moving;
        moving.DataReceived = moving.DataTotal = 4;
        moving.FileDataTransferred = moving.CurrentFileTransferBytesOffset = 2;
        active.DownloadStatus = DownloadStatus.Downloading;
        active.DataReceived = 3;
        idle.DownloadStatus = DownloadStatus.Paused;
        idle.DataReceived = 2;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        byte[] completed = [1, 2, 3, 4];
        byte[] paused = [8, 9];
        var finalPath = moving.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs =>
        {
            fs.AddFile(moving.DownloadFilePath, new MockFileData(completed));
            fs.AddFile(active.DownloadFilePath, new MockFileData(new byte[] { 5, 6, 7 }));
            fs.AddFile(idle.DownloadFilePath, new MockFileData(paused));
        });
        var file = Mock.Container.Resolve<IFile>();
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(active.Id)).Returns(0L).Verifiable(Times.Once());
        dispatcher.Setup(x => x.GetLifecycleRevision(moving.Id)).Returns(0L).Verifiable(Times.Once());
        foreach (var key in keys)
        {
            downloads
                .Setup(x => x.IsDownloading(key, CancellationToken))
                .ReturnsAsync(key.Id == active.Id)
                .Verifiable(Times.Once());
            moves
                .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
                .ReturnsAsync(key.Id == moving.Id)
                .Verifiable(Times.Once());
            dispatcher
                .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
                .Returns(Task.CompletedTask)
                .Verifiable(key.Id == idle.Id ? Times.Never() : Times.Once());
        }
        moves
            .Setup(x => x.StopMoveDownloadFileJob(keys[0], CancellationToken))
            .Returns(async () =>
            {
                file.Move(moving.DownloadFilePath, finalPath);
                await db.SetDownloadStatus(keys[0], final);
                return Result.Fail(new QuartzJobNotScheduledError(MoveDownloadFileJob.GetJobKey(moving.Id)));
            })
            .Verifiable(Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(keys[1], CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c => c.Keys.SequenceEqual(new[] { keys[1] })),
                    CancellationToken
                )
            )
            .Returns<DeleteDownloadTaskFilesCommand, CancellationToken>(
                (c, ct) => Mock.Create<DeleteDownloadTaskFilesCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(show.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var after = await db
            .DownloadTaskTvShowEpisodeFile.AsNoTracking()
            .ToDictionaryAsync(x => x.Id, CancellationToken);
        after.Keys.Order().ShouldBe(keys.Select(x => x.Id).Order());
        foreach (var key in keys)
        {
            var saved = after[key.Id];
            saved.ParentId.ShouldBe(files[key.Id].ParentId);
            (
                saved.DownloadStatus,
                saved.DataReceived,
                saved.FileDataTransferred,
                saved.CurrentFileTransferBytesOffset
            ).ShouldBe(key.Id == idle.Id ? (DownloadStatus.Paused, 2L, 0L, 0L) : (DownloadStatus.Stopped, 0L, 0L, 0L));
        }
        (await file.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(completed);
        file.Exists(moving.DownloadFilePath).ShouldBeFalse();
        file.Exists(active.DownloadFilePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(idle.DownloadFilePath, CancellationToken)).ShouldBe(paused);
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    public async Task ShouldContinueWaitingMoveAndPreserveCancellation_WhenLaterSiblingStopIsCancelled()
    {
        // Arrange
        SetupDependencies(b => b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>());
        await SetupDatabase(33007, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        keys.Count.ShouldBe(3);
        var files = await db.DownloadTaskTvShowEpisodeFile.AsTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        var first = files[keys[0].Id];
        first.DownloadStatus = DownloadStatus.DownloadFinished;
        first.DataReceived = first.DataTotal;
        first.CurrentFileTransferBytesOffset = first.FileDataTransferred = 32;
        var second = files[keys[1].Id];
        second.DownloadStatus = DownloadStatus.Downloading;
        second.DataReceived = 128;
        files[keys[2].Id].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var waiting = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        waiting.DownloadStatus = DownloadStatus.DownloadFinished;
        waiting.DataReceived = waiting.DataTotal;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var cancelled = ResultExtensions.TaskIsCancelled(nameof(IDownloadTaskScheduler.StopDownloadTaskJob));
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads.Setup(x => x.IsDownloading(keys[0], CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        downloads.Setup(x => x.IsDownloading(keys[1], CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(keys[1], CancellationToken, true, true))
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.IsDownloadFileMoving(keys[0], CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(keys[0], CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        moves
            .Setup(x => x.StartMoveDownloadFileJob(waiting.ToKey(), CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(keys[0].Id)).Returns(0L).Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(keys[0], DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(show.Id, DeleteFiles: false));

        // Assert
        result.ShouldBeSameAs(cancelled);
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var after = await db.DownloadTaskTvShowEpisodeFile.ToDictionaryAsync(x => x.Id, CancellationToken);
        after.Keys.Order().ShouldBe(keys.Select(x => x.Id).Order());
        var stopped = after[first.Id];
        (
            stopped.DownloadStatus,
            stopped.DataReceived,
            stopped.FileDataTransferred,
            stopped.CurrentFileTransferBytesOffset
        ).ShouldBe((DownloadStatus.Stopped, 0L, 0L, 0L));
        foreach (var key in keys.Skip(1))
        {
            var before = files[key.Id];
            var saved = after[key.Id];
            (
                saved.ParentId,
                saved.DownloadStatus,
                saved.DataReceived,
                saved.FileDataTransferred,
                saved.CurrentFileTransferBytesOffset
            ).ShouldBe(
                (
                    before.ParentId,
                    before.DownloadStatus,
                    before.DataReceived,
                    before.FileDataTransferred,
                    before.CurrentFileTransferBytesOffset
                )
            );
        }
        var movie = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (movie.ToKey(), movie.DownloadStatus, movie.DataReceived).ShouldBe(
            (waiting.ToKey(), DownloadStatus.DownloadFinished, waiting.DataTotal)
        );
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotStopAnotherTask_WhenResolvedFileTypeDoesNotMatchTheId()
    {
        // Arrange
        await SetupDatabase(33003, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var file = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var wrongKey = file.ToKey() with { Type = DownloadTaskType.EpisodeData };
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(wrongKey));

        // Assert
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await dbContext.GetDownloadStatusAsync(file.ToKey())).ShouldBe(DownloadStatus.Queued);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(DownloadStatus.MoveFinished, false)]
    [Arguments(DownloadStatus.Completed, false)]
    [Arguments(DownloadStatus.MovePaused, false)]
    [Arguments(DownloadStatus.MoveFinished, true)]
    [Arguments(DownloadStatus.Completed, true)]
    [Arguments(DownloadStatus.MovePaused, true)]
    public async Task ShouldRespectFileOwnership_WhenMoveCompetesWithCleanup(
        DownloadStatus winner,
        bool removingTorrent
    )
    {
        // Arrange
        await SetupDatabase(33010, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.MovePaused;
        task.DataReceived = task.DataTotal = 4;
        task.FileDataTransferred = task.CurrentFileTransferBytesOffset = 2;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var source = task.DownloadFilePath;
        var plain = source.RemoveReapTempSuffix();
        var stage = Path.Combine(task.DestinationDirectory, $".{key.Id:N}.reaptemp");
        byte[] bytes = [1, 3, 5, 7];
        var busy = winner == DownloadStatus.MovePaused;
        SetupFileSystem(fs =>
        {
            fs.AddFile(source, new MockFileData(bytes));
            if (busy)
                fs.AddFile(stage, new MockFileData(bytes[..2]));
        });
        var fs = Mock.Container.Resolve<IFileSystem>();
        using var owner = busy
            ? await Mock
                .Container.Resolve<DownloadOutputPaths>()
                .TryReserveMoveAsync(db, task, stage, CancellationToken)
            : null;
        if (busy)
            owner.ShouldNotBeNull();
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c => c.Keys.SequenceEqual(new[] { key })),
                    CancellationToken
                )
            )
            .Returns<DeleteDownloadTaskFilesCommand, CancellationToken>(
                async (command, ct) =>
                {
                    if (!busy)
                    {
                        fs.File.Move(source, plain);
                        await db.SetDownloadStatus(key, winner);
                    }
                    return await Mock.Create<DeleteDownloadTaskFilesCommandHandler>().ExecuteAsync(command, ct);
                }
            )
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(busy ? Times.Never() : Times.Once());
        var queue = Mock.Mock<IMoveDownloadFileQueue>();
        queue
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnOk()
            .Verifiable(busy ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(
            new StopDownloadTaskCommand(key) { DeleteCompletedFile = removingTorrent }
        );

        // Assert
        result.IsSuccess.ShouldBe(!busy);
        result.IsCancelled.ShouldBeFalse();
        if (busy)
        {
            result.Errors.ShouldHaveSingleItem().Message.ShouldContain(key.Id.ToString());
            (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(bytes[..2]);
        }
        else
            result.Errors.ShouldBeEmpty();
        if (busy || !removingTorrent)
            (await fs.File.ReadAllBytesAsync(busy ? source : plain, CancellationToken)).ShouldBe(bytes);
        else
            fs.File.Exists(plain).ShouldBeFalse();
        fs.File.Exists(busy ? plain : source).ShouldBeFalse();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe(busy ? (key, DownloadStatus.MovePaused, 4L, 2L, 2L) : (key, DownloadStatus.Stopped, 0L, 0L, 0L));
        Mock.Mock<ICommandExecutor>().Verify();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        queue.Verify();
        queue.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.MoveFinished, false)]
    [Arguments(DownloadStatus.Completed, true)]
    public async Task ShouldPreserveRenamedOutput_WhenMoveFinishesDuringStop(
        DownloadStatus finalStatus,
        bool alreadyEnded
    )
    {
        // Arrange
        await SetupDatabase(33006, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = DownloadStatus.Moving;
        file.DataReceived = file.DataTotal = 4;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = 2;
        await db.SaveChangesAsync(CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(false);
        var scheduler = Mock.Mock<IMoveDownloadFileScheduler>();
        scheduler.Setup(x => x.IsDownloadFileMoving(key, CancellationToken)).ReturnsAsync(true);
        scheduler
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .Returns(async () =>
            {
                await db.SetDownloadStatus(key, finalStatus);
                return alreadyEnded
                    ? Result.Fail(new QuartzJobNotScheduledError(MoveDownloadFileJob.GetJobKey(key.Id)))
                    : Result.Ok();
            })
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(0L)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(key));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.Id,
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((file.Id, DownloadStatus.Stopped, 0L, 0L, 0L));
        scheduler.Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldFollowFreshMove_WhenDownloadEndsBeforeStopLands(bool alreadyEnded)
    {
        // Arrange
        await SetupDatabase(33005, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var file = await dbContext.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        file.DownloadStatus = DownloadStatus.Downloading;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = file.ToKey();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(0L)
            .Verifiable(Times.Exactly(2));

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(key, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .Returns(async () =>
            {
                await dbContext.SetDownloadStatus(key, DownloadStatus.Moving);
                return alreadyEnded
                    ? Result.Fail(new QuartzJobNotScheduledError(DownloadJob.GetJobKey(key.Id)))
                    : Result.Ok();
            })
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .Returns(async () => await dbContext.GetDownloadStatusAsync(key) == DownloadStatus.Moving);
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(key, deleteFiles: false));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Stopped);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
