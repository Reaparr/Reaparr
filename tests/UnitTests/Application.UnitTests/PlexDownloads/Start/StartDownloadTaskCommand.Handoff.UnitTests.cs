using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class StartDownloadTaskCommandHandoffUnitTests : BaseCommandUnitTest<StartDownloadTaskCommand>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldHandOffOnlyTheAutomaticJob_WhenManualStartArrivesAfterTheIdleCheck(bool holdSnapshot)
    {
        // Arrange
        await SetupDatabase(31836, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var automatic = files[0].ToKey();
        var manual = files[1].ToKey();
        manual.PlexServerId.ShouldBe(automatic.PlexServerId);
        files[0].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        (await db.SetDownloadStatus(manual, DownloadStatus.Paused, DownloadStatus.Queued)).ShouldBe(1);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        var pause = Mock.Create<PauseDownloadTaskCommandHandler>();
        var active = new ConcurrentDictionary<DownloadTaskKey, byte>();
        var selected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var schedule = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(automatic.PlexServerId))
            .Returns(async () =>
            {
                var snapshot = active.Keys.ToList();
                if (holdSnapshot && snapshot.Count == 0)
                {
                    selected.SetResult();
                    await schedule.Task.WaitAsync(CancellationToken);
                }
                return snapshot;
            })
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(automatic, CancellationToken))
            .Returns(async () =>
            {
                if (!holdSnapshot)
                {
                    selected.SetResult();
                    await schedule.Task.WaitAsync(CancellationToken);
                }
                active.TryAdd(automatic, 0);
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.IsDownloading(manual, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(manual, CancellationToken))
            .Callback(() => active.TryAdd(manual, 0))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.IsDownloading(automatic, CancellationToken))
            .ReturnsAsync(() => active.ContainsKey(automatic))
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(automatic, CancellationToken, true, true))
            .Callback(() => active.TryRemove(automatic, out _))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var competingPause = new PauseDownloadTaskCommand(automatic.Id) { DownloadOnly = true };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(competingPause, CancellationToken))
            .Returns(() => pause.ExecuteAsync(competingPause, CancellationToken))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { manual.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var queued = queue.CheckDownloadQueueServer(automatic.PlexServerId, CancellationToken);
        await selected.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        Task<Result> start;
        try
        {
            start = TestHandlerExecuteAsync(new StartDownloadTaskCommand(manual.Id));
            using var withdrawn = new CancellationTokenSource();
            var cancelledStart = Mock.Create<StartDownloadTaskCommandHandler>()
                .ExecuteAsync(new StartDownloadTaskCommand(manual.Id), withdrawn.Token);
            cancelledStart.IsCompleted.ShouldBeFalse();
            await withdrawn.CancelAsync();
            var cancelled = await cancelledStart.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            cancelled.IsCancelled.ShouldBeTrue();
            cancelled.Errors.Count.ShouldBe(1);
            start.IsCompleted.ShouldBeFalse();
            (await db.GetDownloadStatusAsync(manual)).ShouldBe(DownloadStatus.Paused);
            scheduler.Verify(x => x.StartDownloadTaskJob(manual, CancellationToken), Times.Never());
        }
        finally
        {
            schedule.TrySetResult();
        }
        var scheduled = await queued.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var result = await start.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        scheduled.IsSuccess.ShouldBeTrue();
        scheduled.Errors.Count.ShouldBe(0);
        scheduled.Value.ShouldNotBeNull().ToKey().ShouldBe(automatic);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        active.Keys.ShouldBe([manual]);
        (await db.GetDownloadStatusAsync(automatic)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(manual)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldServeOtherServersAndRecheckDeferredWork_WhenManualAdmissionFails(bool cancelled)
    {
        // Arrange
        await SetupDatabase(31837, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var roots = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        new[] { roots[0], roots[1] }.SetRelationshipIds(libraries[0].PlexServerId, libraries[0].Id);
        new[] { roots[2] }.SetRelationshipIds(libraries[1].PlexServerId, libraries[1].Id);
        await db.SaveChangesAsync(CancellationToken);
        var manual = roots[0].Children.Single().ToKey();
        var waiting = roots[1].Children.Single().ToKey();
        var independent = roots[2].Children.Single().ToKey();
        waiting.PlexServerId.ShouldBe(manual.PlexServerId);
        independent.PlexServerId.ShouldNotBe(manual.PlexServerId);
        (await db.SetDownloadStatus(manual, DownloadStatus.Paused, DownloadStatus.Queued)).ShouldBe(1);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(independent)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        using var shutdown = new CancellationTokenSource();
        var worker = shutdown.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("Start") : Result.Fail("Start rejected");
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(manual, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(manual, CancellationToken))
            .Returns(() =>
            {
                entered.SetResult();
                return finish.Task;
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(manual.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(independent.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(independent, worker))
            .Callback(() => otherStarted.TrySetResult())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(waiting, worker))
            .Callback(() => waitingStarted.TrySetResult())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var start = TestHandlerExecuteAsync(new StartDownloadTaskCommand(manual.Id));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var setup = queue.Setup(worker);
        Result result;
        try
        {
            var queued = await queue.CheckDownloadQueue(
                [manual.PlexServerId, independent.PlexServerId],
                CancellationToken
            );
            queued.IsSuccess.ShouldBeTrue();
            queued.Errors.Count.ShouldBe(0);
            await otherStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            scheduler.Verify(x => x.GetCurrentlyDownloadingKeysByServer(manual.PlexServerId), Times.Never());
            (await db.GetDownloadStatusAsync(manual)).ShouldBe(DownloadStatus.Queued);
            finish.SetResult(failure);
            result = await start.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            await waitingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            finish.TrySetResult(failure);
            await shutdown.CancelAsync();
            await queue.WaitForShutdownAsync(CancellationToken);
        }

        // Assert
        setup.IsSuccess.ShouldBeTrue();
        setup.Errors.Count.ShouldBe(0);
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(failure.Errors.Single());
        (await db.GetDownloadStatusAsync(manual)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(independent)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRejectManualStartWithoutInterruptingOtherDownloads_WhenSourceIsRefreshing(bool selectParent)
    {
        // Arrange
        await SetupDatabase(31839, config => config.MovieDownloadTasksCount = 2);
        using var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var refreshing = files[0].ToKey();
        var parent = files[0].ToParentKey();
        var active = files[1].ToKey();
        active.PlexServerId.ShouldBe(refreshing.PlexServerId);
        (await db.SetDownloadStatus(refreshing, DownloadStatus.Restarting, DownloadStatus.Queued)).ShouldBe(1);
        (await db.SetDownloadStatus(active, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        await db.DetermineDownloadStatus(refreshing, CancellationToken);
        (await db.GetDownloadStatusAsync(parent)).ShouldBe(DownloadStatus.Restarting);
        var logs = db.DownloadTaskMovieFileLogs.Where(x => x.DownloadTaskFileId == refreshing.Id);
        var before = await logs.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(
            new StartDownloadTaskCommand(selectParent ? parent.Id : refreshing.Id)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem();
        (await db.GetDownloadStatusAsync(refreshing)).ShouldBe(DownloadStatus.Restarting);
        (await db.GetDownloadStatusAsync(parent)).ShouldBe(DownloadStatus.Restarting);
        (await db.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.Downloading);
        (await logs.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(before);
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.Downloading)]
    [Arguments(DownloadStatus.Moving)]
    public async Task ShouldLeaveCompetingTransferIntact_WhenStartingAnotherFile(DownloadStatus previous)
    {
        // Arrange
        await SetupDatabase(31838, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var prior = files[0];
        var key = prior.ToKey();
        var manual = files[1].ToKey();
        manual.PlexServerId.ShouldBe(key.PlexServerId);
        files[1].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var duringStop = previous == DownloadStatus.Downloading;
        var moving = previous == DownloadStatus.Moving;
        prior.DownloadStatus = previous;
        prior.DataReceived = prior.DataTotal = 1000;
        prior.FileDataTransferred = prior.CurrentFileTransferBytesOffset = duringStop ? 0 : 321;
        await db.SaveChangesAsync(CancellationToken);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(previous);
        SetupDependencies(builder =>
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var pauseHandler = Mock.Create<PauseDownloadTaskCommandHandler>();
        var moveQueue = Mock.Create<MoveDownloadFileJobQueue>();
        var interrupting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(manual, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(manual, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .ReturnsAsync([manual, key])
            .Verifiable(Times.Once());
        if (duringStop)
        {
            scheduler.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
            scheduler
                .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
                .Returns(() =>
                {
                    interrupting.SetResult();
                    return stopped.Task;
                })
                .Verifiable(Times.Once());
        }
        var pause = new PauseDownloadTaskCommand(key.Id) { DownloadOnly = true };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(pause, CancellationToken))
            .Returns(() => pauseHandler.ExecuteAsync(pause, CancellationToken))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { manual.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IHostApplicationLifetime>()
            .SetupGet(x => x.ApplicationStopping)
            .Returns(CancellationToken.None)
            .Verifiable(moving ? Times.Once() : Times.Exactly(2));
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.StartMoveDownloadFileJob(key, CancellationToken, null))
            .ReturnsAsync(Result.Ok())
            .Verifiable(moving ? Times.Never() : Times.Once());

        // Act
        var start = TestHandlerExecuteAsync(new StartDownloadTaskCommand(manual.Id));
        if (duringStop)
        {
            await interrupting.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            prior.DownloadStatus = DownloadStatus.DownloadFinished;
            prior.FileDataTransferred = prior.CurrentFileTransferBytesOffset = 321;
            await db.SaveChangesAsync(CancellationToken);
            stopped.SetResult(Result.Ok());
        }
        var result = await start.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        moves.VerifyNoOtherCalls();
        var move = await moveQueue.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        move.IsSuccess.ShouldBeTrue();
        move.Errors.Count.ShouldBe(0);
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, moving ? DownloadStatus.Moving : DownloadStatus.DownloadFinished, 1000L, 321L, 321L));
        (await db.GetDownloadStatusAsync(manual)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
        Mock.Mock<IHostApplicationLifetime>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(DownloadTaskType.Movie, DownloadStatus.Paused, DownloadStatus.Paused, DownloadStatus.Queued, false)]
    [Arguments(DownloadTaskType.Episode, DownloadStatus.Paused, DownloadStatus.Paused, DownloadStatus.Queued, false)]
    [Arguments(DownloadTaskType.Movie, DownloadStatus.Paused, DownloadStatus.Paused, DownloadStatus.Paused, true)]
    [Arguments(DownloadTaskType.Episode, DownloadStatus.Paused, DownloadStatus.Paused, DownloadStatus.Paused, true)]
    [Arguments(DownloadTaskType.MovieData, DownloadStatus.Paused, DownloadStatus.Paused, DownloadStatus.Paused, false)]
    [Arguments(
        DownloadTaskType.EpisodeData,
        DownloadStatus.Paused,
        DownloadStatus.Paused,
        DownloadStatus.Paused,
        false
    )]
    [Arguments(
        DownloadTaskType.Movie,
        DownloadStatus.Paused,
        DownloadStatus.MovePaused,
        DownloadStatus.MovePaused,
        false
    )]
    [Arguments(
        DownloadTaskType.Episode,
        DownloadStatus.Paused,
        DownloadStatus.Completed,
        DownloadStatus.Completed,
        false
    )]
    [Arguments(
        DownloadTaskType.Movie,
        DownloadStatus.Paused,
        DownloadStatus.AutoPaused,
        DownloadStatus.AutoPaused,
        false
    )]
    [Arguments(DownloadTaskType.Episode, DownloadStatus.Stopped, DownloadStatus.Stopped, DownloadStatus.Stopped, false)]
    [Arguments(DownloadTaskType.Movie, DownloadStatus.AutoPaused, DownloadStatus.Paused, DownloadStatus.Queued, false)]
    public async Task ShouldQueueOnlySelectedPausedPartsAndRestoreRejectedStarts_WhenResumingMultipartDownloads(
        DownloadTaskType selection,
        DownloadStatus startedBefore,
        DownloadStatus siblingBefore,
        DownloadStatus expectedSibling,
        bool rejectStart
    )
    {
        // Arrange
        var movie = selection is DownloadTaskType.Movie or DownloadTaskType.MovieData;
        await SetupDatabase(31832, config =>
        {
            config.MovieDownloadTasksCount = movie ? 1 : 0;
            config.IncludeMultiPartMovies = movie;
            config.TvShowDownloadTasksCount = movie ? 0 : 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
            config.IncludeMultiPartEpisodes = !movie;
        });
        var dbContext = IDbContext;
        var parent = movie
            ? (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey()
            : (await dbContext.DownloadTaskTvShowEpisode.SingleAsync(CancellationToken)).ToKey();
        var parts = await dbContext.GetDownloadableChildTaskKeys(parent, CancellationToken);
        parts.Count.ShouldBe(2);
        var started = parts[0];
        var sibling = parts[1];
        var selected = selection == parent.Type ? parent : started;
        selected.Type.ShouldBe(selection);
        await dbContext.SetDownloadStatus(started, startedBefore);
        await dbContext.SetDownloadStatus(sibling, siblingBefore);
        var before = await dbContext.GetDownloadableChildTasks(parent, CancellationToken);
        before
            .Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus))
            .ShouldBe([(started, parent.Id, startedBefore), (sibling, parent.Id, siblingBefore)]);
        var error = new Error("Rejected start");
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(started, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(started, CancellationToken))
            .Returns(async () =>
            {
                var queued = await dbContext.GetDownloadQueueCandidatesAsync(
                    parent.PlexServerId,
                    [DownloadStatus.Queued],
                    CancellationToken
                );
                queued.Flatten(x => x.Children).Where(x => x.IsDownloadable).Select(x => x.ToKey()).ShouldBe([started]);
                (await dbContext.GetDownloadStatusAsync(sibling)).ShouldBe(siblingBefore);
                return rejectStart ? Result.Fail(error) : Result.Ok();
            })
            .Verifiable(Times.Once());
        if (!rejectStart)
        {
            scheduler
                .Setup(x => x.GetCurrentlyDownloadingKeysByServer(parent.PlexServerId))
                .ReturnsAsync([started])
                .Verifiable(Times.Once());
            Mock.Mock<IEventPublisher>()
                .Setup(x =>
                    x.PublishAsync(
                        It.Is<CheckDownloadQueueEvent>(e =>
                            e.PlexServerIds.SequenceEqual(new[] { parent.PlexServerId })
                        ),
                        CancellationToken
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new StartDownloadTaskCommand(selected.Id));

        // Assert
        result.IsSuccess.ShouldBe(!rejectStart);
        result.Errors.Count.ShouldBe(rejectStart ? 1 : 0);
        if (rejectStart)
        {
            result.Errors.Single().ShouldBeSameAs(error);
            scheduler.Verify(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()), Times.Never());
            Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
        }
        var after = await dbContext.GetDownloadableChildTasks(parent, CancellationToken);
        after
            .Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus))
            .ShouldBe([
                (started, parent.Id, rejectStart ? startedBefore : DownloadStatus.Queued),
                (sibling, parent.Id, expectedSibling),
            ]);
        scheduler.Verify();
        scheduler.Verify(
            x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, true, false)]
    [Arguments(false, false, true)]
    [Arguments(true, false, false)]
    [Arguments(false, false, false, true)]
    [Arguments(false, true, false, true)]
    [Arguments(false, false, false, false, true)]
    [Arguments(true, true, false)]
    [Arguments(false, true, false, false, true)]
    public async Task ShouldUndoOnlyNewStarts_WhenQueueingPausedSiblingFails(
        bool alreadyDownloading,
        bool failedAfterWrite,
        bool cancelled,
        bool concurrentResume = false,
        bool admittedDuringStart = false
    )
    {
        // Arrange
        await SetupDatabase(31834, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        var db = IDbContext;
        var parent = (await db.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var parts = await db.GetDownloadableChildTaskKeys(parent, CancellationToken);
        parts.Count.ShouldBe(2);
        var started = parts[0];
        var sibling = parts[1];
        await db.SetDownloadStatus(started, DownloadStatus.Paused);
        await db.SetDownloadStatus(sibling, DownloadStatus.Paused);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        var realDispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        await realDispatcher.OnStatusChangedAsync(sibling, DownloadStatus.Paused, CancellationToken);
        var revision = realDispatcher.GetLifecycleRevision(sibling.Id);
        revision.ShouldBe(1L);
        dispatcher.Setup(x => x.GetLifecycleRevision(sibling.Id)).Returns(revision).Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.GetLifecycleRevision(started.Id))
            .Returns(() => realDispatcher.GetLifecycleRevision(started.Id))
            .Verifiable(Times.Exactly(alreadyDownloading ? 1 : 2));
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(started, DownloadStatus.Paused, 0L, DownloadStatus.Queued, CancellationToken)
            )
            .Returns(() =>
                realDispatcher.TryChangeStatusAsync(
                    started,
                    DownloadStatus.Paused,
                    0L,
                    DownloadStatus.Queued,
                    CancellationToken
                )
            )
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    started,
                    DownloadStatus.Queued,
                    1L,
                    DownloadStatus.Paused,
                    CancellationToken.None
                )
            )
            .Returns(() =>
                realDispatcher.TryChangeStatusAsync(
                    started,
                    DownloadStatus.Queued,
                    1L,
                    DownloadStatus.Paused,
                    CancellationToken.None
                )
            )
            .Verifiable(alreadyDownloading || admittedDuringStart ? Times.Never() : Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    sibling,
                    DownloadStatus.Queued,
                    revision + 1,
                    DownloadStatus.Paused,
                    CancellationToken.None
                )
            )
            .Returns(() =>
                realDispatcher.TryChangeStatusAsync(
                    sibling,
                    DownloadStatus.Queued,
                    revision + 1,
                    DownloadStatus.Paused,
                    CancellationToken.None
                )
            )
            .Verifiable(failedAfterWrite ? Times.Once() : Times.Never());
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("Queue part") : Result.Fail("Queue part failed");
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    sibling,
                    DownloadStatus.Paused,
                    revision,
                    DownloadStatus.Queued,
                    CancellationToken.None
                )
            )
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(started)).ShouldBe(DownloadStatus.Queued);
                (await db.GetDownloadStatusAsync(sibling)).ShouldBe(DownloadStatus.Paused);
                if (failedAfterWrite || concurrentResume)
                {
                    var queued = await realDispatcher.TryChangeStatusAsync(
                        sibling,
                        DownloadStatus.Paused,
                        revision,
                        DownloadStatus.Queued,
                        CancellationToken.None
                    );
                    (queued.Committed, queued.Outcome.IsSuccess).ShouldBe((true, true));
                }
                return (failedAfterWrite, failure);
            })
            .Verifiable(Times.Once());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.IsDownloading(started, CancellationToken))
            .ReturnsAsync(alreadyDownloading)
            .Verifiable(Times.Once());
        if (!alreadyDownloading)
        {
            scheduler
                .Setup(x => x.StartDownloadTaskJob(started, CancellationToken))
                .ReturnsAsync(
                    admittedDuringStart ? Result.Ok().WithSuccess(new DownloadJobAlreadyActive()) : Result.Ok()
                )
                .Verifiable(Times.Once());
        }
        if (!alreadyDownloading && !admittedDuringStart)
        {
            scheduler
                .Setup(x => x.GetCurrentlyDownloadingKeysByServer(parent.PlexServerId))
                .ReturnsAsync([started])
                .Verifiable(Times.Once());
            scheduler
                .Setup(x =>
                    x.IsDownloading(
                        started,
                        It.Is<CancellationToken>(ct => ct != CancellationToken && ct.CanBeCanceled)
                    )
                )
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            scheduler
                .Setup(x =>
                    x.StopDownloadTaskJob(
                        started,
                        It.Is<CancellationToken>(ct => ct.CanBeCanceled && !ct.IsCancellationRequested),
                        true
                    )
                )
                .Returns(async () =>
                {
                    if (failedAfterWrite && concurrentResume)
                    {
                        await realDispatcher.OnStatusChangedAsync(sibling, DownloadStatus.Paused, CancellationToken);
                        await realDispatcher.OnStatusChangedAsync(sibling, DownloadStatus.Queued, CancellationToken);
                        realDispatcher.GetLifecycleRevision(sibling.Id).ShouldBe(revision + 3);
                    }
                    return Result.Ok();
                })
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new StartDownloadTaskCommand(parent.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Single().ShouldBeSameAs(failure.Errors.Single());
        (await db.GetDownloadStatusAsync(started)).ShouldBe(
            alreadyDownloading || admittedDuringStart ? DownloadStatus.Queued : DownloadStatus.Paused
        );
        (await db.GetDownloadStatusAsync(sibling)).ShouldBe(
            concurrentResume ? DownloadStatus.Queued : DownloadStatus.Paused
        );
        dispatcher.Verify();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(false, false, true)]
    [Arguments(true, false, true)]
    public async Task ShouldRespectNewerPartAndParentState_WhenMultipartHandoffSucceeds(
        bool pauseParent,
        bool completeSibling,
        bool completeStarted
    )
    {
        // Arrange
        await SetupDatabase(31833, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var parent = (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var active = (await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken)).ToKey();
        active.PlexServerId.ShouldBe(parent.PlexServerId);
        await dbContext.SetDownloadStatus(active, DownloadStatus.Downloading);
        var parts = await dbContext.GetDownloadableChildTaskKeys(parent, CancellationToken);
        parts.Count.ShouldBe(2);
        var started = parts[0];
        var sibling = parts[1];
        await dbContext.SetDownloadStatus(started, DownloadStatus.Paused);
        await dbContext.SetDownloadStatus(sibling, DownloadStatus.Paused);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishHandoff = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(started, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(started, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(parent.PlexServerId))
            .ReturnsAsync([started, active])
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new PauseDownloadTaskCommand(active.Id) { DownloadOnly = true }, CancellationToken))
            .Returns(() =>
            {
                entered.SetResult();
                return finishHandoff.Task;
            })
            .Verifiable(Times.Once());
        if (pauseParent)
        {
            if (!completeStarted)
            {
                scheduler
                    .Setup(x => x.IsDownloading(started, CancellationToken.None))
                    .ReturnsAsync(true)
                    .Verifiable(Times.Once());
                scheduler
                    .Setup(x => x.StopDownloadTaskJob(started, CancellationToken.None, true, true))
                    .ReturnsAsync(Result.Ok())
                    .Verifiable(Times.Once());
            }
            scheduler
                .Setup(x => x.IsDownloading(sibling, CancellationToken.None))
                .ReturnsAsync(false)
                .Verifiable(Times.Once());
        }
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { parent.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var execution = TestHandlerExecuteAsync(new StartDownloadTaskCommand(parent.Id));
        await entered.Task.WaitAsync(CancellationToken);
        (await dbContext.GetDownloadStatusAsync(started)).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(sibling)).ShouldBe(DownloadStatus.Paused);
        if (completeStarted)
            await dbContext.SetDownloadStatus(started, DownloadStatus.Completed);
        if (pauseParent)
        {
            var pause = await Mock.Create<PauseDownloadTaskCommandHandler>()
                .ExecuteAsync(new PauseDownloadTaskCommand(parent.Id), CancellationToken.None);
            pause.IsSuccess.ShouldBeTrue();
            pause.Errors.Count.ShouldBe(0);
            (await dbContext.GetDownloadStatusAsync(started)).ShouldBe(
                completeStarted ? DownloadStatus.Completed : DownloadStatus.Paused
            );
        }
        if (completeSibling)
            await dbContext.SetDownloadStatus(sibling, DownloadStatus.Completed);
        finishHandoff.SetResult(Result.Ok());
        var result = await execution;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext.GetDownloadableChildTasks(parent, CancellationToken);
        var expected = pauseParent ? DownloadStatus.Paused : DownloadStatus.Queued;
        after
            .Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus))
            .ShouldBe([
                (started, parent.Id, completeStarted ? DownloadStatus.Completed : expected),
                (sibling, parent.Id, completeSibling ? DownloadStatus.Completed : expected),
            ]);
        Mock.Mock<ICommandExecutor>().Verify();
        scheduler.Verify();
        scheduler.Verify(
            x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(true, DownloadStatus.Paused, DownloadStatus.Paused)]
    [Arguments(true, DownloadStatus.Paused, DownloadStatus.Stopped)]
    [Arguments(true, DownloadStatus.AutoPaused, DownloadStatus.DownloadFinished)]
    [Arguments(true, DownloadStatus.Stopped, DownloadStatus.Stopped)]
    [Arguments(false, DownloadStatus.Paused, DownloadStatus.Paused)]
    [Arguments(false, DownloadStatus.AutoPaused, DownloadStatus.Completed)]
    [Arguments(false, DownloadStatus.Stopped, DownloadStatus.MovePaused)]
    public async Task ShouldRespectNewerMusicFileState_WhenStartWaitsForServerAvailability(
        bool supersedeSelection,
        DownloadStatus initial,
        DownloadStatus winner
    )
    {
        // Arrange
        await SetupDatabase(31839, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 1;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var album = (await db.DownloadTaskMusicAlbums.SingleAsync(CancellationToken)).ToKey();
        var files = await db.GetDownloadableChildTaskKeys(album, CancellationToken);
        files.Count.ShouldBe(3);
        var selected = files[0];
        var changed = supersedeSelection ? selected : files[1];
        foreach (var file in files)
            (await db.SetDownloadStatus(file, initial)).ShouldBe(1);
        var before = await db.GetDownloadableChildTasks(album, CancellationToken);
        before.Select(x => (x.ToKey(), x.DownloadStatus)).ShouldBe(files.Select(x => (x, initial)));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        calendar
            .Setup(x => x.IsHeldAsync(album.PlexServerId))
            .Returns(() =>
            {
                entered.SetResult();
                return release.Task;
            })
            .Verifiable(Times.Once());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        var calls = supersedeSelection ? Times.Never() : Times.Once();
        scheduler.Setup(x => x.IsDownloading(selected, CancellationToken)).ReturnsAsync(false).Verifiable(calls);
        scheduler
            .Setup(x => x.StartDownloadTaskJob(selected, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(calls);
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(album.PlexServerId))
            .ReturnsAsync([selected])
            .Verifiable(calls);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { album.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(calls);

        // Act
        var start = TestHandlerExecuteAsync(new StartDownloadTaskCommand(album.Id));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        try
        {
            if (initial == winner)
            {
                await dispatcher.OnStatusChangedAsync(changed, winner, CancellationToken);
                dispatcher.GetLifecycleRevision(changed.Id).ShouldBe(1L);
            }
            else
                (await db.SetDownloadStatus(changed, winner, initial)).ShouldBe(1);
        }
        finally
        {
            release.TrySetResult(false);
        }
        var result = await start.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBe(!supersedeSelection);
        result.IsCancelled.ShouldBe(supersedeSelection);
        result.Errors.Count.ShouldBe(supersedeSelection ? 1 : 0);
        var after = await db.GetDownloadableChildTasks(album, CancellationToken);
        after
            .Select(x => (x.ToKey(), x.ParentId, x.DataReceived, x.DownloadStatus))
            .ShouldBe(
                before.Select(x =>
                    (
                        x.ToKey(),
                        x.ParentId,
                        x.DataReceived,
                        x.Id == changed.Id ? winner
                        : supersedeSelection ? initial
                        : DownloadStatus.Queued
                    )
                )
            );
        calendar.Verify();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    public async Task ShouldRestoreOnlyCommittedEntries_WhenProvisionalQueueWriteFails(
        bool failSelected,
        bool afterCommit,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(31840, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeCount = 3;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var show = (await db.DownloadTaskTvShow.SingleAsync(CancellationToken)).ToKey();
        var files = await db.GetDownloadableChildTaskKeys(show, CancellationToken);
        files.Count.ShouldBe(3);
        var selected = files[0];
        var first = files[1];
        var last = files[2];
        var rejected = failSelected ? selected : last;
        foreach (var file in files)
            (await db.SetDownloadStatus(file, DownloadStatus.Paused)).ShouldBe(1);
        var before = await db.GetDownloadableChildTasks(show, CancellationToken);
        before.Select(x => (x.ToKey(), x.DownloadStatus)).ShouldBe(files.Select(x => (x, DownloadStatus.Paused)));
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("Queue file") : Result.Fail("Queue file failed");
        using var real = Mock.Create<DownloadTaskUpdateDispatcher>();
        Func<
            DownloadTaskKey,
            DownloadStatus,
            long,
            DownloadStatus,
            CancellationToken,
            Result?,
            Task<(bool Committed, Result Outcome)>
        > changeStatus = real.TryChangeStatusAsync;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        foreach (var file in files)
        {
            var attempted = file != selected || failSelected;
            var committed = attempted && (file != rejected || afterCommit);
            dispatcher.Setup(x => x.GetLifecycleRevision(file.Id)).Returns(0L).Verifiable(Times.Once());
            dispatcher
                .Setup(x =>
                    x.TryChangeStatusAsync(file, DownloadStatus.Paused, 0L, DownloadStatus.Queued, CancellationToken)
                )
                .Returns(async () =>
                {
                    if (file == rejected && !afterCommit)
                        return (false, failure);
                    var change = await changeStatus(
                        file,
                        DownloadStatus.Paused,
                        0L,
                        DownloadStatus.Queued,
                        CancellationToken,
                        null
                    );
                    return file == rejected ? (change.Committed, failure) : change;
                })
                .Verifiable(attempted ? Times.Once() : Times.Never());
            dispatcher
                .Setup(x =>
                    x.TryChangeStatusAsync(
                        file,
                        DownloadStatus.Queued,
                        1L,
                        DownloadStatus.Paused,
                        CancellationToken.None
                    )
                )
                .Returns(changeStatus)
                .Verifiable(committed ? Times.Once() : Times.Never());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new StartDownloadTaskCommand(show.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(failure.Errors.Single());
        var after = await db.GetDownloadableChildTasks(show, CancellationToken);
        after
            .Select(x => (x.ToKey(), x.ParentId, x.DataReceived, x.DownloadStatus))
            .ShouldBe(before.Select(x => (x.ToKey(), x.ParentId, x.DataReceived, x.DownloadStatus)));
        real.GetLifecycleRevision(first.Id).ShouldBe(2L);
        real.GetLifecycleRevision(rejected.Id).ShouldBe(afterCommit ? 2L : 0L);
        (await db.GetDownloadStatusAsync(show)).ShouldBe(DownloadStatus.Paused);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldLeaveActiveJobAlone_WhenSelectionChangesDuringSchedulerCall(bool scheduled, bool requeue)
    {
        // Arrange
        await SetupDatabase(31841, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var selected = files[0].ToKey();
        var active = files[1].ToKey();
        selected.PlexServerId.ShouldBe(active.PlexServerId);
        (await db.SetDownloadStatus(selected, DownloadStatus.AutoPaused, DownloadStatus.Queued)).ShouldBe(1);
        (await db.SetDownloadStatus(active, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        async Task SupersedeAsync()
        {
            (await db.GetDownloadStatusAsync(selected)).ShouldBe(DownloadStatus.Queued);
            await dispatcher.OnStatusChangedAsync(selected, DownloadStatus.Paused, CancellationToken);
            if (requeue)
                await dispatcher.OnStatusChangedAsync(selected, DownloadStatus.Queued, CancellationToken);
        }
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.IsDownloading(selected, CancellationToken))
            .Returns(async () =>
            {
                if (!scheduled)
                    await SupersedeAsync();
                return false;
            })
            .Verifiable(Times.Once());
        var calls = scheduled ? Times.Once() : Times.Never();
        scheduler
            .Setup(x => x.StartDownloadTaskJob(selected, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(calls);
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(active.PlexServerId))
            .Returns(async () =>
            {
                await SupersedeAsync();
                return new List<DownloadTaskKey> { selected, active };
            })
            .Verifiable(calls);
        scheduler
            .Setup(x =>
                x.IsDownloading(selected, It.Is<CancellationToken>(ct => ct != CancellationToken && ct.CanBeCanceled))
            )
            .ReturnsAsync(true)
            .Verifiable(calls);
        scheduler
            .Setup(x =>
                x.StopDownloadTaskJob(
                    selected,
                    It.Is<CancellationToken>(ct => ct != CancellationToken && ct.CanBeCanceled),
                    true,
                    false
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(calls);

        // Act
        var result = await TestHandlerExecuteAsync(new StartDownloadTaskCommand(selected.Id));

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await db.GetDownloadStatusAsync(selected)).ShouldBe(requeue ? DownloadStatus.Queued : DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.Downloading);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    [Arguments(true, false, DownloadStatus.Paused, DownloadStatus.Queued, DownloadStatus.Queued)]
    [Arguments(true, true, DownloadStatus.Paused, DownloadStatus.Stopped, DownloadStatus.Downloading)]
    [Arguments(false, true, DownloadStatus.Paused, DownloadStatus.Downloading, DownloadStatus.Stopped)]
    [Arguments(false, false, DownloadStatus.Stopped, DownloadStatus.Completed, DownloadStatus.MovePaused)]
    [Arguments(false, false, DownloadStatus.Paused, DownloadStatus.Queued, DownloadStatus.Queued, true)]
    [Arguments(true, true, DownloadStatus.Stopped, DownloadStatus.Queued, DownloadStatus.Queued, true)]
    public async Task ShouldRestoreOnlyProvisionalQueueEntries_WhenAdmissionFails(
        bool probeThrows,
        bool cancelled,
        DownloadStatus initial,
        DownloadStatus selectedDuringAdmission,
        DownloadStatus siblingDuringAdmission,
        bool requeued = false
    )
    {
        // Arrange
        await SetupDatabase(31835, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeCount = 3;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var root = (await db.DownloadTaskTvShow.SingleAsync(CancellationToken)).ToKey();
        var keys = await db.GetDownloadableChildTaskKeys(root, CancellationToken);
        keys.Count.ShouldBe(3);
        var selected = keys[0];
        var sibling = keys[1];
        var waiting = keys[2];
        var siblingInitial = initial == DownloadStatus.Stopped ? initial : DownloadStatus.AutoPaused;
        await db.SetDownloadStatus(selected, initial);
        await db.SetDownloadStatus(sibling, siblingInitial);
        await db.SetDownloadStatus(waiting, initial);
        var before = await db.GetDownloadableChildTasks(root, CancellationToken);
        before
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe([(selected, initial), (sibling, siblingInitial), (waiting, initial)]);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        async Task ChangeWhilePendingAsync()
        {
            if (requeued)
            {
                foreach (var file in new[] { selected, sibling })
                {
                    await dispatcher.OnStatusChangedAsync(file, DownloadStatus.Paused, CancellationToken);
                    await dispatcher.OnStatusChangedAsync(file, DownloadStatus.Queued, CancellationToken);
                    dispatcher.GetLifecycleRevision(file.Id).ShouldBe(3L);
                }
                return;
            }
            await db.SetDownloadStatus(selected, selectedDuringAdmission);
            await db.SetDownloadStatus(sibling, siblingDuringAdmission);
        }
        Exception failure = cancelled
            ? new OperationCanceledException(new CancellationToken(true))
            : new InvalidOperationException("Scheduler unavailable");
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.IsDownloading(selected, CancellationToken))
            .Returns(async () =>
            {
                var queued = await db.GetDownloadableChildTasks(root, CancellationToken);
                queued
                    .Select(x => (x.ToKey(), x.DownloadStatus))
                    .ShouldBe([
                        (selected, DownloadStatus.Queued),
                        (sibling, DownloadStatus.Queued),
                        (waiting, DownloadStatus.Queued),
                    ]);
                if (!probeThrows)
                    return false;
                await ChangeWhilePendingAsync();
                throw failure;
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(selected, CancellationToken))
            .Returns(async () =>
            {
                await ChangeWhilePendingAsync();
                return Result.Fail(new ExceptionalError(failure));
            })
            .Verifiable(probeThrows ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StartDownloadTaskCommand(root.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        var after = await db.GetDownloadableChildTasks(root, CancellationToken);
        after
            .Select(x => (x.ToKey(), x.ParentId, x.DataReceived))
            .ShouldBe(before.Select(x => (x.ToKey(), x.ParentId, x.DataReceived)));
        after
            .Select(x => x.DownloadStatus)
            .ShouldBe([
                !requeued && selectedDuringAdmission == DownloadStatus.Queued ? initial : selectedDuringAdmission,
                !requeued && siblingDuringAdmission == DownloadStatus.Queued ? siblingInitial : siblingDuringAdmission,
                initial,
            ]);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false, false, false, DownloadStatus.Queued, DownloadStatus.Queued, false)]
    [Arguments(true, false, false, DownloadStatus.Queued, DownloadStatus.Queued, false)]
    [Arguments(true, true, false, DownloadStatus.Queued, DownloadStatus.Queued, false)]
    [Arguments(false, false, false, DownloadStatus.Downloading, DownloadStatus.Completed, false)]
    [Arguments(false, false, true, DownloadStatus.Downloading, DownloadStatus.Queued, false)]
    [Arguments(false, true, true, DownloadStatus.Downloading, DownloadStatus.Queued, false)]
    [Arguments(false, false, false, DownloadStatus.DownloadFinished, DownloadStatus.Queued, false)]
    [Arguments(false, false, false, DownloadStatus.Completed, DownloadStatus.MovePaused, false)]
    [Arguments(false, false, false, DownloadStatus.Queued, DownloadStatus.Paused, true)]
    [Arguments(true, false, false, DownloadStatus.Queued, DownloadStatus.Completed, true)]
    [Arguments(false, false, false, DownloadStatus.AutoPaused, DownloadStatus.Queued, false)]
    [Arguments(false, false, false, DownloadStatus.Paused, DownloadStatus.Queued, false, DownloadStatus.AutoPaused)]
    [Arguments(false, false, false, DownloadStatus.Queued, DownloadStatus.Queued, false, DownloadStatus.Paused, true)]
    [Arguments(
        false,
        false,
        false,
        DownloadStatus.Queued,
        DownloadStatus.Queued,
        false,
        DownloadStatus.Paused,
        false,
        true
    )]
    public async Task ShouldUndoOnlyProvisionalWork_WhenDownloadHandoffFails(
        bool cancelled,
        bool throwFailure,
        bool stopFails,
        DownloadStatus startedStatusDuringHandoff,
        DownloadStatus siblingStatusDuringHandoff,
        bool startEpisode,
        DownloadStatus initial = DownloadStatus.Paused,
        bool requeued = false,
        bool endedDuringStop = false
    )
    {
        // Arrange
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        await SetupDatabase(31831, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeCount = 3;
            config.TvShowEpisodeDownloadTasksCount = 3;
            config.IncludeMultiPartEpisodes = startEpisode;
        });
        var dbContext = IDbContext;
        await dbContext.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            update => update.SetProperty(file => file.DownloadStatus, DownloadStatus.Completed),
            CancellationToken
        );
        var root = await dbContext.DownloadTaskTvShow.FirstAsync(CancellationToken);
        var children = await dbContext.GetDownloadableChildTasks(root.ToKey(), CancellationToken);
        children.Count.ShouldBeGreaterThanOrEqualTo(3);
        var startedKey = children[0].ToKey();
        var siblingKey = children[1].ToKey();
        var retainedKey = children[2].ToKey();
        var selectionId = startEpisode ? children[0].ParentId : root.Id;
        var siblingBefore = startEpisode ? DownloadStatus.Paused : DownloadStatus.AutoPaused;
        if (startEpisode)
            children[1].ParentId.ShouldBe(selectionId);
        var activeKey = (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        activeKey.PlexServerId.ShouldBe(startedKey.PlexServerId);
        await dbContext.SetDownloadStatus(startedKey, initial);
        await dbContext.SetDownloadStatus(siblingKey, siblingBefore);
        await dbContext.SetDownloadStatus(retainedKey, DownloadStatus.MovePaused);
        await dbContext.SetDownloadStatus(activeKey, DownloadStatus.Downloading);
        var before = await dbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(file => file.Id)
            .Select(file => new { file.Id, file.DownloadStatus })
            .ToListAsync(CancellationToken);
        before.Single(file => file.Id == startedKey.Id).DownloadStatus.ShouldBe(initial);
        before.Single(file => file.Id == siblingKey.Id).DownloadStatus.ShouldBe(siblingBefore);
        before.Single(file => file.Id == retainedKey.Id).DownloadStatus.ShouldBe(DownloadStatus.MovePaused);
        var enteredPause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishPause = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stillActive = startedStatusDuringHandoff is DownloadStatus.Queued or DownloadStatus.Downloading;

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(scheduler => scheduler.IsDownloading(startedKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(scheduler =>
                scheduler.IsDownloading(
                    startedKey,
                    It.Is<CancellationToken>(token =>
                        token != CancellationToken && token.CanBeCanceled && !token.IsCancellationRequested
                    )
                )
            )
            .ReturnsAsync(stillActive)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(scheduler => scheduler.StartDownloadTaskJob(startedKey, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(scheduler => scheduler.GetCurrentlyDownloadingKeysByServer(startedKey.PlexServerId))
            .ReturnsAsync([startedKey, activeKey])
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(executor =>
                executor.Send(new PauseDownloadTaskCommand(activeKey.Id) { DownloadOnly = true }, CancellationToken)
            )
            .Returns(() =>
            {
                enteredPause.SetResult();
                return finishPause.Task;
            })
            .Verifiable(Times.Once());
        if (stillActive)
        {
            var stopSetup = Mock.Mock<IDownloadTaskScheduler>()
                .Setup(scheduler =>
                    scheduler.StopDownloadTaskJob(
                        startedKey,
                        It.Is<CancellationToken>(token =>
                            token != CancellationToken && token.CanBeCanceled && !token.IsCancellationRequested
                        ),
                        true
                    )
                );
            if (endedDuringStop)
                stopSetup
                    .ReturnsAsync(Result.Fail(new QuartzJobNotScheduledError(DownloadJob.GetJobKey(startedKey.Id))))
                    .Verifiable(Times.Once());
            else if (stopFails && throwFailure)
                stopSetup.ThrowsAsync(new InvalidOperationException("Stop failed")).Verifiable(Times.Once());
            else
                stopSetup.ReturnsAsync(stopFails ? Result.Fail("Stop failed") : Result.Ok()).Verifiable(Times.Once());
        }
        calendar.Setup(x => x.IsHeldAsync(startedKey.PlexServerId)).ReturnsAsync(false).Verifiable(Times.Once());
        if (startedStatusDuringHandoff == DownloadStatus.Downloading && !stopFails)
        {
            calendar
                .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }

        // Act
        var execution = TestHandlerExecuteAsync(new StartDownloadTaskCommand(selectionId));
        await enteredPause.Task.WaitAsync(CancellationToken);
        (await dbContext.GetDownloadStatusAsync(startedKey)).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(siblingKey)).ShouldBe(
            startEpisode ? DownloadStatus.Paused : DownloadStatus.Queued
        );
        if (requeued)
        {
            var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
            await dispatcher.OnStatusChangedAsync(startedKey, DownloadStatus.Paused, CancellationToken);
            await dispatcher.OnStatusChangedAsync(startedKey, DownloadStatus.Queued, CancellationToken);
            dispatcher.GetLifecycleRevision(startedKey.Id).ShouldBe(3L);
        }
        else
            await dbContext.SetDownloadStatus(startedKey, startedStatusDuringHandoff);
        await dbContext.SetDownloadStatus(siblingKey, siblingStatusDuringHandoff);
        if (cancelled && throwFailure)
            finishPause.SetException(new OperationCanceledException(new CancellationToken(true)));
        else
            finishPause.SetResult(cancelled ? ResultExtensions.TaskIsCancelled("Pause") : Result.Fail("Pause failed"));
        var result = await execution;

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(stopFails ? 2 : 1);
        if (cancelled)
            result.IsCancelled.ShouldBeTrue();
        else
            result.Errors.ShouldContain(error => error.Message == "Pause failed");
        if (stopFails)
            result.Errors.ShouldContain(error => error.Message.Contains("Stop failed"));
        var expectedStartedStatus = !stopFails && stillActive && !requeued ? initial : startedStatusDuringHandoff;
        var expectedSiblingStatus =
            siblingStatusDuringHandoff == DownloadStatus.Queued ? siblingBefore : siblingStatusDuringHandoff;
        var after = await dbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(file => file.Id)
            .Select(file => new { file.Id, file.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            before
                .Select(file => new
                {
                    file.Id,
                    DownloadStatus = file.Id == startedKey.Id ? expectedStartedStatus
                    : file.Id == siblingKey.Id ? expectedSiblingStatus
                    : file.DownloadStatus,
                })
                .ToList()
        );
        (await dbContext.GetDownloadStatusAsync(activeKey)).ShouldBe(DownloadStatus.Downloading);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        calendar.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                scheduler =>
                    scheduler.StopDownloadTaskJob(
                        It.Is<DownloadTaskKey>(key => key != startedKey),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<bool>()
                    ),
                Times.Never()
            );
        if (!stillActive)
            Mock.Mock<IDownloadTaskScheduler>()
                .Verify(
                    scheduler =>
                        scheduler.StopDownloadTaskJob(
                            It.IsAny<DownloadTaskKey>(),
                            It.IsAny<CancellationToken>(),
                            It.IsAny<bool>()
                        ),
                    Times.Never()
                );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldRestoreStoppedTaskToPausedWithZeroSpeed_WhenDownloadingHandoffFails()
    {
        // Arrange
        await SetupDatabase(31850, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var started = files[0];
        var active = files[1];
        started.DownloadStatus = DownloadStatus.Stopped;
        active.DownloadStatus = DownloadStatus.Downloading;
        await db.SaveChangesAsync(CancellationToken);
        var startedKey = started.ToKey();
        var activeKey = active.ToKey();
        SetupDependencies(builder =>
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadStartedAsync(startedKey.Id, startedKey.Type))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.IsServerDownloading(startedKey.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.IsDownloading(startedKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(startedKey, CancellationToken))
            .Returns(async () =>
            {
                // Simulate the newly started job advancing to Downloading with live progress before handoff fails.
                var rev = dispatcher.GetLifecycleRevision(startedKey.Id);
                var (claimed, _) = await dispatcher.TryChangeStatusAsync(
                    startedKey,
                    DownloadStatus.Queued,
                    rev,
                    DownloadStatus.Downloading,
                    CancellationToken
                );
                claimed.ShouldBeTrue();
                await db
                    .DownloadTaskMovieFile.Where(x => x.Id == startedKey.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DataReceived, 512L)
                                .SetProperty(x => x.DownloadSpeed, 128_000L)
                                .SetProperty(x => x.TimeRemaining, 10),
                        CancellationToken
                    );
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(startedKey.PlexServerId))
            .ReturnsAsync([activeKey, startedKey])
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.IsDownloading(startedKey, It.Is<CancellationToken>(t => t != CancellationToken)))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.StopDownloadTaskJob(startedKey, It.Is<CancellationToken>(t => t != CancellationToken), true, false)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new PauseDownloadTaskCommand(activeKey.Id) { DownloadOnly = true }, CancellationToken))
            .ReturnsAsync(Result.Fail("Pause failed"))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StartDownloadTaskCommand(startedKey.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(x => x.Id == startedKey.Id, CancellationToken);
        (saved.DownloadStatus, saved.DataReceived, saved.DownloadSpeed, saved.TimeRemaining).ShouldBe(
            (DownloadStatus.Paused, 512L, 0L, 0)
        );
        scheduler.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }
}
