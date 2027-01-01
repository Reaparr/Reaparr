using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class PauseDownloadTaskCommandMoveQueueUnitTests : BaseCommandUnitTest<PauseDownloadTaskCommand>
{
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldKeepManualPause_WhenShutdownSelectsFileBeforeOrAfterUserPause(bool moving, bool duringStop)
    {
        // Arrange
        await SetupDatabase(33006, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var manual = moving ? DownloadStatus.MovePaused : DownloadStatus.Paused;
        file.DownloadStatus = duringStop ? (moving ? DownloadStatus.Moving : DownloadStatus.Downloading) : manual;
        file.DataReceived = moving ? 1000 : 450;
        file.DataTotal = 1000;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = moving ? 450 : 0;
        await db.SaveChangesAsync(CancellationToken);
        await db.DetermineDownloadStatus(key, CancellationToken);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        async Task<Result> CommitManualPause()
        {
            (await db.SetDownloadStatus(key, manual)).ShouldBe(1);
            await db.DetermineDownloadStatus(key, CancellationToken);
            return Result.Ok();
        }
        downloads
            .Setup(x => x.IsDownloading(key, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(duringStop && !moving ? Times.Once() : Times.Never());
        downloads
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .Returns(CommitManualPause)
            .Verifiable(duringStop && !moving ? Times.Once() : Times.Never());
        moves
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(duringStop && moving ? Times.Once() : Times.Never());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .Returns(CommitManualPause)
            .Verifiable(duringStop && moving ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.ParentId, AutoPause: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
        (
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((manual, file.DataReceived, file.FileDataTransferred, file.CurrentFileTransferBytesOffset));
        (await db.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(manual);
        downloads.Verify();
        moves.Verify();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLeaveFinishedDownloadForMoveQueue_WhenServerPauseRacesCompletion(bool duringStop)
    {
        // Arrange
        await SetupDatabase(33008, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = duringStop ? DownloadStatus.Downloading : DownloadStatus.DownloadFinished;
        file.DataReceived = file.DataTotal = 1000;
        await db.SaveChangesAsync(CancellationToken);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        if (duringStop)
        {
            downloads.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
            downloads
                .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
                .Returns(async () =>
                {
                    (await db.SetDownloadStatus(key, DownloadStatus.DownloadFinished)).ShouldBe(1);
                    return Result.Ok();
                })
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(
            new PauseDownloadTaskCommand(key.Id, AutoPause: true) { DownloadOnly = true }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.Id, saved.DownloadStatus, saved.DataReceived).ShouldBe((key.Id, DownloadStatus.DownloadFinished, 1000L));
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Stopped, false)]
    [Arguments(DownloadStatus.Restarting, false)]
    [Arguments(DownloadStatus.Paused, false)]
    [Arguments(DownloadStatus.Stopped, true)]
    [Arguments(DownloadStatus.Restarting, true)]
    [Arguments(DownloadStatus.Paused, true)]
    public async Task ShouldIgnoreObsoleteSchedulerEntry_WhenCompetingFileAlreadyChanged(
        DownloadStatus status,
        bool shutdown
    )
    {
        // Arrange
        await SetupDatabase(33012, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        (await db.SetDownloadStatus(key, status, DownloadStatus.Queued)).ShouldBe(1);
        await db.DetermineDownloadStatus(key, CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(
            new PauseDownloadTaskCommand(key.Id, shutdown) { DownloadOnly = !shutdown }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(status);
        (await db.DownloadTaskMovie.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(status);
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Stopped, false)]
    [Arguments(DownloadStatus.Restarting, false)]
    [Arguments(DownloadStatus.Queued, false)]
    [Arguments(DownloadStatus.Downloading, false)]
    [Arguments(DownloadStatus.Queued, true)]
    [Arguments(DownloadStatus.Downloading, true)]
    public async Task ShouldPauseOnlyTheInterruptedDownload_WhenItsLifecycleChangesDuringStop(
        DownloadStatus next,
        bool automatic
    )
    {
        // Arrange
        await SetupDatabase(33010, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        if (next == DownloadStatus.Downloading)
        {
            scheduler
                .Setup(x => x.IsDownloading(key, CancellationToken.None))
                .ReturnsAsync(false)
                .Verifiable(Times.Once());
            scheduler.Setup(x => x.IsServerDownloading(key.PlexServerId)).ReturnsAsync(false).Verifiable(Times.Once());
            Mock.Mock<INotificationIntegration>()
                .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            if (automatic)
                Mock.Mock<INotificationIntegration>()
                    .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, DownloadStatus.AutoPaused))
                    .ReturnsAsync(true)
                    .Verifiable(Times.Once());
        }
        scheduler
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .Returns(async () =>
            {
                if (next == DownloadStatus.Queued)
                    await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Restarting, CancellationToken);
                await dispatcher.OnStatusChangedAsync(key, next, CancellationToken);
                (await db.GetDownloadStatusAsync(key)).ShouldBe(next);
                return Result.Ok();
            })
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(
            new PauseDownloadTaskCommand(key.Id, automatic)
            {
                DownloadOnly = true,
                IsCustomSchedule = automatic ? true : null,
            }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ScheduleEnforcementChanged(key.PlexServerId, true, TelemetryAction.Pause),
                automatic && next == DownloadStatus.Downloading ? Times.Once() : Times.Never()
            );
        var expected =
            next != DownloadStatus.Downloading ? next
            : automatic ? DownloadStatus.AutoPaused
            : DownloadStatus.Paused;
        (await db.GetDownloadStatusAsync(key)).ShouldBe(expected);
        (await db.DownloadTaskMovie.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(expected);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotPauseResumedDownload_WhenReplacementJobIsRunningAfterStopInDownloadOnlyPause()
    {
        // Arrange
        await SetupDatabase(33012, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Downloading)).ShouldBe(1);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .Returns(async () =>
            {
                // Simulate a competing server resume + new DownloadJob starting before Pause writes.
                await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);
                await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken);
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.IsDownloading(key, CancellationToken.None)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler.Setup(x => x.IsServerDownloading(key.PlexServerId)).ReturnsAsync(true);

        // Act
        var result = await TestHandlerExecuteAsync(
            new PauseDownloadTaskCommand(key.Id, AutoPause: true) { DownloadOnly = true }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Downloading);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(2L);
        scheduler.Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, false, true, false)]
    [Arguments(false, true, true, false)]
    [Arguments(true, false, false, false)]
    [Arguments(false, true, false, false)]
    [Arguments(true, true, false, true)]
    [Arguments(false, false, false, true)]
    public async Task ShouldReportPauseFailure_WhenStatusCannotBePersisted(
        bool active,
        bool cancelled,
        bool downloadOnly,
        bool automatic
    )
    {
        // Arrange
        await SetupDatabase(33011, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        var before = active ? DownloadStatus.Downloading : DownloadStatus.Queued;
        (await db.SetDownloadStatus(key, before)).ShouldBe(1);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(before);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(active).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(active ? Times.Once() : Times.Never());
        var error = cancelled ? ResultExtensions.TaskIsCancelled("Pause") : Result.Fail("Write failed");
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        var token = active ? CancellationToken.None : CancellationToken;
        if (downloadOnly)
        {
            dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(7L).Verifiable(Times.Exactly(active ? 2 : 1));
            dispatcher
                .Setup(x => x.TryChangeStatusAsync(key, before, 7L, DownloadStatus.Paused, token))
                .ReturnsAsync((false, error))
                .Verifiable(Times.Once());
        }
        else
        {
            var pause = automatic ? DownloadStatus.AutoPaused : DownloadStatus.Paused;
            dispatcher
                .Setup(x => x.TryChangeStatusAsync(key, pause, token))
                .ReturnsAsync((false, error))
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(
            new PauseDownloadTaskCommand(key.Id, automatic) { DownloadOnly = downloadOnly }
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(error.Errors.Single());
        (await db.GetDownloadStatusAsync(key)).ShouldBe(before);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldReportMovePauseFailureAndReleaseQueueOnlyForCommittedManualPause(
        bool automatic,
        bool committed
    )
    {
        // Arrange
        await SetupDatabase(33013, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = DownloadStatus.Moving;
        file.DataTotal = file.DataReceived = 1000;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = 250;
        file.FileTransferSpeed = 100;
        await db.SaveChangesAsync(CancellationToken);
        await db.DetermineDownloadStatus(key, CancellationToken);
        var pause = automatic ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused;
        var error = committed ? Result.Fail("Follow-up failed") : ResultExtensions.TaskIsCancelled("Pause move");
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.IsDownloadFileMoving(key, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        using var real = Mock.Create<DownloadTaskUpdateDispatcher>();
        Func<DownloadTaskKey, DownloadStatus, CancellationToken, Task<(bool Committed, Result Outcome)>> changeStatus =
            real.TryChangeStatusAsync;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.TryChangeStatusAsync(key, pause, CancellationToken.None))
            .Returns(async () =>
            {
                if (!committed)
                    return (false, error);
                var change = await changeStatus(key, pause, CancellationToken.None);
                change.Committed.ShouldBeTrue();
                change.Outcome.IsSuccess.ShouldBeTrue();
                change.Outcome.Errors.Count.ShouldBe(0);
                return (true, error);
            })
            .Verifiable(Times.Once());
        var queue = Mock.Mock<IMoveDownloadFileQueue>();
        queue
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(committed && !automatic ? Times.Once() : Times.Never());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, pause))
            .ReturnsAsync(true)
            .Verifiable(committed && automatic ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(key.Id, automatic));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(!committed);
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(error.Errors.Single());
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        var expected = committed ? pause : DownloadStatus.Moving;
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset,
            saved.FileTransferSpeed
        ).ShouldBe((key, expected, 1000L, 250L, 250L, committed ? 0L : 100L));
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        queue.Verify();
        queue.VerifyNoOtherCalls();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.Downloading)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldFollowCurrentPhase_WhenMovePauseLosesTheStatusWrite(DownloadStatus next)
    {
        // Arrange
        await SetupDatabase(33014, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.DownloadFinished, DownloadStatus.Queued)).ShouldBe(1);
        await db.DetermineDownloadStatus(key, CancellationToken);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var real = Mock.Create<DownloadTaskUpdateDispatcher>();
        Func<DownloadTaskKey, DownloadStatus, CancellationToken, Task<(bool Committed, Result Outcome)>> changeStatus =
            real.TryChangeStatusAsync;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.TryChangeStatusAsync(key, DownloadStatus.MovePaused, CancellationToken.None))
            .Returns(async () =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(CancellationToken);
                return await changeStatus(key, DownloadStatus.MovePaused, CancellationToken.None);
            })
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.TryChangeStatusAsync(key, DownloadStatus.Paused, CancellationToken.None))
            .Returns(changeStatus)
            .Verifiable(next == DownloadStatus.Completed ? Times.Never() : Times.Once());
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads
            .Setup(x => x.IsDownloading(key, CancellationToken))
            .ReturnsAsync(next == DownloadStatus.Downloading)
            .Verifiable(next == DownloadStatus.Completed ? Times.Never() : Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(next == DownloadStatus.Downloading ? Times.Once() : Times.Never());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.IsDownloadFileMoving(key, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());

        // Act
        var pending = TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.ParentId));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.SetDownloadStatus(key, next, DownloadStatus.DownloadFinished)).ShouldBe(1);
            await db.DetermineDownloadStatus(key, CancellationToken);
        }
        finally
        {
            release.TrySetResult();
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var expected = next == DownloadStatus.Completed ? next : DownloadStatus.Paused;
        (await db.GetDownloadStatusAsync(key)).ShouldBe(expected);
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreserveEarlierFailureAndStopFanout_WhenNextDownloadProbeThrowsCancellation()
    {
        // Arrange
        await SetupDatabase(33015, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        keys.Count.ShouldBe(3);
        var failure = new Quartz.SchedulerException("Lookup failed");
        var cancellation = new OperationCanceledException(CancellationToken);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(keys[0], CancellationToken)).ThrowsAsync(failure).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.IsDownloading(keys[1], CancellationToken))
            .ThrowsAsync(cancellation)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Select(x => x.ShouldBeOfType<ExceptionalError>().Exception).ShouldBe([failure, cancellation]);
        var files = await db.GetDownloadableChildTasks(show.ToKey(), CancellationToken);
        files.Select(x => (x.ToKey(), x.DownloadStatus)).ShouldBe(keys.Select(x => (x, DownloadStatus.Queued)));
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.MoveFinished, false, false)]
    [Arguments(DownloadStatus.Completed, true, false)]
    [Arguments(DownloadStatus.MoveFinished, true, true)]
    [Arguments(DownloadStatus.Completed, false, true)]
    public async Task ShouldPreserveFinalMovie_WhenMoveFinishesDuringPause(
        DownloadStatus final,
        bool automatic,
        bool unscheduled
    )
    {
        // Arrange
        await SetupDatabase(33002, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        file.DownloadStatus = DownloadStatus.Moving;
        file.DataTotal = file.DataReceived = 4000;
        await db.SaveChangesAsync(CancellationToken);
        var key = file.ToKey();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(true);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .Returns(async () =>
            {
                file.DownloadStatus = final;
                file.FileDataTransferred = file.CurrentFileTransferBytesOffset = file.DataTotal;
                await db.SaveChangesAsync(CancellationToken);
                await db.DetermineDownloadStatus(key, CancellationToken);
                return unscheduled
                    ? Result.Fail(new QuartzJobNotScheduledError(MoveDownloadFileJob.GetJobKey(key.Id)))
                    : Result.Ok();
            })
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.ParentId, automatic));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.Id,
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key.Id, final, 4000L, 4000L, 4000L));
        (await db.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(final);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.DownloadFinished)]
    public async Task ShouldFollowLaterEpisodePhase_WhenPausingShow(DownloadStatus next)
    {
        // Arrange
        await SetupDatabase(33003, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        var first = keys[0];
        var later = keys[1];
        await db.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            p =>
                p.SetProperty(
                    x => x.DownloadStatus,
                    x => x.Id == first.Id ? DownloadStatus.Queued : DownloadStatus.Downloading
                ),
            CancellationToken
        );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(first, CancellationToken))
            .Returns(async () =>
            {
                await db
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == later.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadStatus, next)
                                .SetProperty(x => x.DataReceived, x => x.DataTotal),
                        CancellationToken
                    );
                return false;
            });
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(later, CancellationToken)).ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(later, CancellationToken))
            .ReturnsAsync(true);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(later, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(next == DownloadStatus.Completed ? Times.Never() : Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(next == DownloadStatus.Completed ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(first)).ShouldBe(DownloadStatus.Paused);
        var saved = await db.DownloadTaskTvShowEpisodeFile.SingleAsync(x => x.Id == later.Id, CancellationToken);
        saved.DownloadStatus.ShouldBe(next == DownloadStatus.Completed ? next : DownloadStatus.MovePaused);
        saved.DataReceived.ShouldBe(saved.DataTotal);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Arguments(true, false, false)]
    [Arguments(false, true, false)]
    public async Task ShouldStopRestartedDownload_WhenEpisodeLeavesTransferDuringPause(
        bool duringMoveStop,
        bool automatic,
        bool active = true
    )
    {
        // Arrange
        await SetupDatabase(33007, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        keys.Count.ShouldBe(2);
        var first = keys[0];
        var later = keys[1];
        (await db.SetDownloadStatus(first, DownloadStatus.Queued)).ShouldBe(1);
        (await db.SetDownloadStatus(later, DownloadStatus.Moving)).ShouldBe(1);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(active ? Times.Once() : Times.Never());
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        async Task RestartAsync()
        {
            await db
                .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == later.Id)
                .ExecuteUpdateAsync(
                    p =>
                        p.SetProperty(
                                x => x.DownloadStatus,
                                active ? DownloadStatus.Downloading : DownloadStatus.Queued
                            )
                            .SetProperty(x => x.DataTotal, 1000L)
                            .SetProperty(x => x.DataReceived, 375L)
                            .SetProperty(x => x.DownloadSpeed, 128L)
                            .SetProperty(x => x.TimeRemaining, 5),
                    CancellationToken
                );
        }
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(first, CancellationToken))
            .Returns(async () =>
            {
                if (!duringMoveStop)
                    await RestartAsync();
                return false;
            })
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(later, CancellationToken))
            .ReturnsAsync(active)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(later, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(active ? Times.Once() : Times.Never());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.IsDownloadFileMoving(later, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(duringMoveStop ? Times.Once() : Times.Never());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(later, CancellationToken))
            .Returns(async () =>
            {
                await RestartAsync();
                return Result.Ok();
            })
            .Verifiable(duringMoveStop ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id, automatic));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = (await db.GetDownloadTaskFileAsync(later, CancellationToken))!;
        var expected = automatic ? DownloadStatus.AutoPaused : DownloadStatus.Paused;
        (saved.DownloadStatus, saved.DataReceived, saved.DownloadSpeed, saved.TimeRemaining).ShouldBe(
            (expected, 375L, 0L, 0)
        );
        (saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe((0L, 0L));
        (await db.GetDownloadStatusAsync(first)).ShouldBe(expected);
        (await db.GetDownloadStatusAsync(show.ToKey())).ShouldBe(expected);
        var logs = await db.GetDownloadTaskLogsAsync(later, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.ShouldBeEmpty();
        logs.Value.Select(x => x.Status).ShouldBe([expected]);
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
        calendar.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
    }

    [Test]
    public async Task ShouldPauseWaitingMove_WhenCallerCancelsDuringNegativeProbeAfterDownloadFinishes()
    {
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>();
        });
        await SetupDatabase(33009, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        file.DownloadStatus = DownloadStatus.Downloading;
        file.DataTotal = file.DataReceived = 1000;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = 250;
        file.DownloadSpeed = 128;
        file.FileTransferSpeed = 64;
        file.TimeRemaining = 6;
        await db.SaveChangesAsync(CancellationToken);
        var key = file.ToKey();
        await db.DetermineDownloadStatus(key, CancellationToken);
        using var request = new CancellationTokenSource();
        var token = request.Token;
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads.Setup(x => x.IsDownloading(key, token)).ReturnsAsync(true).Verifiable(Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(key, token, true, true))
            .Returns(async () =>
            {
                await db.SetDownloadStatus(key, DownloadStatus.DownloadFinished);
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.IsDownloadFileMoving(key, token))
            .Callback(request.Cancel)
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        var result = await Mock.Create<PauseDownloadTaskCommandHandler>()
            .ExecuteAsync(new PauseDownloadTaskCommand(key.Id), token);

        request.IsCancellationRequested.ShouldBeTrue();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
        saved.DownloadStatus.ShouldBe(DownloadStatus.MovePaused);
        (saved.DataReceived, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (1000L, 250L, 250L)
        );
        (saved.DownloadSpeed, saved.FileTransferSpeed, saved.TimeRemaining).ShouldBe((0L, 0L, 0));
        (await db.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.MovePaused
        );
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task ShouldCommitPause_WhenCallerCancelsAsJobStops(bool moving, bool autoPause)
    {
        await SetupDatabase(33008, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        file.DownloadStatus = moving ? DownloadStatus.Moving : DownloadStatus.Downloading;
        file.DataTotal = 1000;
        file.DataReceived = moving ? 1000 : 375;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = moving ? 250 : 0;
        file.DownloadSpeed = moving ? 0 : 128;
        file.FileTransferSpeed = moving ? 128 : 0;
        file.TimeRemaining = 6;
        await db.SaveChangesAsync(CancellationToken);
        var key = file.ToKey();
        await db.DetermineDownloadStatus(key, CancellationToken);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        if (!moving)
        {
            calendar
                .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        using var request = new CancellationTokenSource();
        var token = request.Token;
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        if (moving)
        {
            moves.Setup(x => x.IsDownloadFileMoving(key, token)).ReturnsAsync(true).Verifiable(Times.Once());
            moves
                .Setup(x => x.StopMoveDownloadFileJob(key, token))
                .Callback(request.Cancel)
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        else
        {
            downloads.Setup(x => x.IsDownloading(key, token)).ReturnsAsync(true).Verifiable(Times.Once());
            downloads
                .Setup(x => x.StopDownloadTaskJob(key, token, true, true))
                .Callback(request.Cancel)
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(moving ? Times.Once() : Times.Never());

        var result = await Mock.Create<PauseDownloadTaskCommandHandler>()
            .ExecuteAsync(new PauseDownloadTaskCommand(key.Id, autoPause), token);

        request.IsCancellationRequested.ShouldBeTrue();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var expected =
            moving ? DownloadStatus.MovePaused
            : autoPause ? DownloadStatus.AutoPaused
            : DownloadStatus.Paused;
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
        (
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((expected, file.DataReceived, file.FileDataTransferred, file.CurrentFileTransferBytesOffset));
        (saved.DownloadSpeed, saved.FileTransferSpeed, saved.TimeRemaining).ShouldBe((0L, 0L, 0));
        (await db.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(expected);
        downloads.Verify();
        moves.Verify();
        calendar.Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPauseLaterSiblingsAndOnlyReconcileAnEndedJob_WhenDeferredStopFails(bool ended)
    {
        // Arrange
        await SetupDatabase(33004, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        var first = keys[0];
        var queued = keys[1];
        var later = keys[2];
        await db.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            p =>
                p.SetProperty(
                    x => x.DownloadStatus,
                    x => x.Id == queued.Id ? DownloadStatus.Queued : DownloadStatus.Downloading
                ),
            CancellationToken
        );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(first, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler.Setup(x => x.IsDownloading(queued, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler.Setup(x => x.IsDownloading(later, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        var failure = ended
            ? new QuartzJobNotScheduledError(DownloadJob.GetJobKey(first.Id))
            : new Error("Interrupt failed");
        scheduler
            .Setup(x => x.StopDownloadTaskJob(first, CancellationToken, true, true))
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(queued)).ShouldBe(DownloadStatus.Paused);
                if (ended)
                    await db
                        .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == first.Id)
                        .ExecuteUpdateAsync(
                            p =>
                                p.SetProperty(x => x.DownloadStatus, DownloadStatus.DownloadFinished)
                                    .SetProperty(x => x.DataReceived, x => x.DataTotal),
                            CancellationToken
                        );
                return Result.Fail(failure);
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(later, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(first, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(ended ? Times.Once() : Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(ended ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id));

        // Assert
        result.IsSuccess.ShouldBe(ended);
        result.Errors.Count.ShouldBe(ended ? 0 : 1);
        if (!ended)
            result.Errors.Single().ShouldBeSameAs(failure);
        (await db.GetDownloadStatusAsync(first)).ShouldBe(
            ended ? DownloadStatus.MovePaused : DownloadStatus.Downloading
        );
        (await db.GetDownloadStatusAsync(queued)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(later)).ShouldBe(DownloadStatus.Paused);
        scheduler.Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReleaseWaitingMoveAfterPartialPause_AndStopFanoutOnlyOnCancellation(bool cancelled)
    {
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>();
        });
        await SetupDatabase(33007, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        keys.Count.ShouldBe(3);
        var waiting = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        await db.SetDownloadStatus(waiting, DownloadStatus.DownloadFinished);
        await db.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            p =>
                p.SetProperty(x => x.DownloadStatus, DownloadStatus.Moving)
                    .SetProperty(x => x.CurrentFileTransferBytesOffset, 321L)
                    .SetProperty(x => x.FileDataTransferred, 321L),
            CancellationToken
        );
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("Interrupt") : Result.Fail("Move still active");
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var scheduler = Mock.Mock<IMoveDownloadFileScheduler>();
        foreach (var key in keys)
        {
            scheduler
                .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            scheduler
                .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
                .ReturnsAsync(key == keys[1] ? failure : Result.Ok())
                .Verifiable(key == keys[2] && cancelled ? Times.Never() : Times.Once());
        }
        scheduler
            .Setup(x => x.StartMoveDownloadFileJob(waiting, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id));

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Single().ShouldBeSameAs(failure.Errors.Single());
        var saved = await db
            .DownloadTaskTvShowEpisodeFile.AsNoTracking()
            .ToDictionaryAsync(x => x.Id, CancellationToken);
        foreach (var key in keys)
        {
            var file = saved[key.Id];
            file.DownloadStatus.ShouldBe(
                key == keys[0] || (!cancelled && key == keys[2]) ? DownloadStatus.MovePaused : DownloadStatus.Moving
            );
            (file.CurrentFileTransferBytesOffset, file.FileDataTransferred).ShouldBe((321L, 321L));
        }
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.DownloadFinished);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldContinueWaitingMoveOnlyAfterSelectedChildrenArePaused_UnlessAutoPauseOrShutdown(
        bool autoPause,
        bool shuttingDown
    )
    {
        // Arrange
        SetupDependencies(builder =>
        {
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            builder.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>();
        });
        await SetupDatabase(33001, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var root = await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var selected = await dbContext
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        selected.Count.ShouldBe(2);
        var paths = Mock.Container.Resolve<IPathProvider>();
        var traversal = await dbContext.GetDownloadableChildTaskKeys(root.ToKey(), CancellationToken);
        var activeKey = traversal[0];
        var sibling = traversal[1];
        foreach (var file in selected)
        {
            file.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
            file.DownloadStatus = file.Id == activeKey.Id ? DownloadStatus.Moving : DownloadStatus.DownloadFinished;
            file.FileDataTransferred = 2;
            file.CurrentFileTransferBytesOffset = 2;
        }
        var waiting = await dbContext.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        waiting.DownloadStatus = DownloadStatus.DownloadFinished;
        await dbContext.SaveChangesAsync(CancellationToken);
        var before = selected
            .Select(x => new
            {
                x.Id,
                x.DownloadFilePath,
                x.CurrentFileTransferBytesOffset,
                x.FileDataTransferred,
            })
            .ToList();
        byte[] bytes = [11, 22, 33, 44];
        SetupFileSystem(fs =>
        {
            foreach (var file in selected)
                fs.AddFile(file.DownloadFilePath, new MockFileData(bytes));
        });
        using var stopping = new CancellationTokenSource();
        if (shuttingDown)
            await stopping.CancelAsync();
        var waitingKey = waiting.ToKey();
        DownloadStatus? siblingAtInterrupt = null;
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(stopping.Token);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.IsDownloadFileMoving(
                    It.Is<DownloadTaskKey>(key => selected.Select(file => file.Id).Contains(key.Id)),
                    CancellationToken
                )
            )
            .ReturnsAsync((DownloadTaskKey key, CancellationToken _) => key == activeKey)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(activeKey, CancellationToken))
            .Returns(async () =>
            {
                siblingAtInterrupt = await dbContext.GetDownloadStatusAsync(sibling);
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(waitingKey, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(!autoPause && !shuttingDown ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(root.Id, autoPause));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        siblingAtInterrupt.ShouldBe(autoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused);
        var after = await dbContext.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.DownloadStatus, x.CurrentFileTransferBytesOffset, x.FileDataTransferred))
            .ShouldBe(
                before.Select(x =>
                    (
                        x.Id,
                        autoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused,
                        x.CurrentFileTransferBytesOffset,
                        x.FileDataTransferred
                    )
                )
            );
        var fs = Mock.Container.Resolve<IFileSystem>();
        foreach (var file in before)
            (await fs.File.ReadAllBytesAsync(file.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        (await dbContext.GetDownloadStatusAsync(waitingKey)).ShouldBe(DownloadStatus.DownloadFinished);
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
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StopDownloadTaskJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<bool>(),
                        It.IsAny<bool>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldStopRacingMoveJob_WhenTaskTransitionsToMovingAfterIsDownloadFileMovingProbe()
    {
        // Arrange
        await SetupDatabase(33020, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = DownloadStatus.DownloadFinished;
        file.DataReceived = file.DataTotal = 1000;
        await db.SaveChangesAsync(CancellationToken);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .Returns(async () =>
            {
                // Simulate a competing move job claiming Moving right as the probe returns false.
                (await db.SetDownloadStatus(key, DownloadStatus.Moving, DownloadStatus.DownloadFinished)).ShouldBe(1);
                return false;
            })
            .Verifiable(Times.Once());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(key.Id));

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MovePaused);
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }
}
