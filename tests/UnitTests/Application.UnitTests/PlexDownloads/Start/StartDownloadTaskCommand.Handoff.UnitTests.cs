namespace Reaparr.Application.UnitTests;

public class StartDownloadTaskCommandHandoffUnitTests : BaseCommandUnitTest<StartDownloadTaskCommand>
{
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
        using var realDispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        await realDispatcher.OnStatusChangedAsync(sibling, DownloadStatus.Paused, CancellationToken);
        var revision = realDispatcher.GetLifecycleRevision(sibling.Id);
        revision.ShouldBe(1L);
        dispatcher.Setup(x => x.GetLifecycleRevision(sibling.Id)).Returns(revision).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns<DownloadTaskKey, DownloadStatus, CancellationToken>(
                (key, status, _) => db.SetDownloadStatus(key, status)
            );
        dispatcher
            .Setup(x => x.RestoreQueuedTaskAsync(sibling, DownloadStatus.Paused, revision + 1))
            .Returns(() => realDispatcher.RestoreQueuedTaskAsync(sibling, DownloadStatus.Paused, revision + 1))
            .Verifiable(failedAfterWrite ? Times.Once() : Times.Never());
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("Queue part") : Result.Fail("Queue part failed");
        dispatcher
            .Setup(x => x.QueuePausedPartAsync(sibling, revision))
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(started)).ShouldBe(DownloadStatus.Queued);
                (await db.GetDownloadStatusAsync(sibling)).ShouldBe(DownloadStatus.Paused);
                if (failedAfterWrite || concurrentResume)
                {
                    var queued = await realDispatcher.QueuePausedPartAsync(sibling, revision);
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
            .Setup(x => x.Send(new PauseDownloadTaskCommand(active.Id), CancellationToken))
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
    [Arguments(true, false, DownloadStatus.Paused, DownloadStatus.Queued, DownloadStatus.Queued)]
    [Arguments(true, true, DownloadStatus.Paused, DownloadStatus.Stopped, DownloadStatus.Downloading)]
    [Arguments(false, true, DownloadStatus.Paused, DownloadStatus.Downloading, DownloadStatus.Stopped)]
    [Arguments(false, false, DownloadStatus.Stopped, DownloadStatus.Completed, DownloadStatus.MovePaused)]
    public async Task ShouldRestoreOnlyProvisionalQueueEntries_WhenAdmissionFails(
        bool probeThrows,
        bool cancelled,
        DownloadStatus initial,
        DownloadStatus selectedDuringAdmission,
        DownloadStatus siblingDuringAdmission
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
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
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
                await db.SetDownloadStatus(selected, selectedDuringAdmission);
                await db.SetDownloadStatus(sibling, siblingDuringAdmission);
                if (probeThrows)
                    throw failure;
                return false;
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(selected, CancellationToken))
            .ReturnsAsync(Result.Fail(new ExceptionalError(failure)))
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
                selectedDuringAdmission == DownloadStatus.Queued ? initial : selectedDuringAdmission,
                siblingDuringAdmission == DownloadStatus.Queued ? siblingInitial : siblingDuringAdmission,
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
    public async Task ShouldUndoOnlyProvisionalWork_WhenDownloadHandoffFails(
        bool cancelled,
        bool throwFailure,
        bool stopFails,
        DownloadStatus startedStatusDuringHandoff,
        DownloadStatus siblingStatusDuringHandoff,
        bool startEpisode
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
        await dbContext.SetDownloadStatus(startedKey, DownloadStatus.Paused);
        await dbContext.SetDownloadStatus(siblingKey, siblingBefore);
        await dbContext.SetDownloadStatus(retainedKey, DownloadStatus.MovePaused);
        await dbContext.SetDownloadStatus(activeKey, DownloadStatus.Downloading);
        var before = await dbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(file => file.Id)
            .Select(file => new { file.Id, file.DownloadStatus })
            .ToListAsync(CancellationToken);
        before.Single(file => file.Id == startedKey.Id).DownloadStatus.ShouldBe(DownloadStatus.Paused);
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
            .Setup(executor => executor.Send(new PauseDownloadTaskCommand(activeKey.Id), CancellationToken))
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
            if (stopFails && throwFailure)
                stopSetup.ThrowsAsync(new InvalidOperationException("Stop failed")).Verifiable(Times.Once());
            else
                stopSetup.ReturnsAsync(stopFails ? Result.Fail("Stop failed") : Result.Ok()).Verifiable(Times.Once());
        }
        calendar
            .Setup(x => x.IsHeldAsync(startedKey.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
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
        var expectedStartedStatus = !stopFails && stillActive ? DownloadStatus.Paused : startedStatusDuringHandoff;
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
}
