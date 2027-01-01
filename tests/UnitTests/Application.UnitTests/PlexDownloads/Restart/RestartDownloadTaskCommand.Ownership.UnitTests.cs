using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class RestartDownloadTaskCommandOwnershipUnitTests : BaseCommandUnitTest<RestartDownloadTaskCommand>
{
    [Test]
    public async Task ShouldLeaveNewerPauseIntact_WhenStopReturnsAfterAnotherControlAction()
    {
        // Arrange
        await SetupDatabase(72166, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Stopped)).ShouldBe(1);
        SetupDependencies(b =>
        {
            b.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        var queue = Mock.Create<DownloadQueue>();
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(key), CancellationToken))
            .Returns(() =>
            {
                stopped.SetResult();
                return finish.Task;
            })
            .Verifiable(Times.Once());

        // Act
        var pending = TestHandlerExecuteAsync(new RestartDownloadTaskCommand(key.Id));
        try
        {
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var early = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
            (early.IsSuccess, early.Errors.Count).ShouldBe((true, 0));
            early.Value.ShouldBeNull();
            queue.IsBusy.ShouldBeFalse();
            var pause = await dispatcher.TryChangeStatusAsync(
                key,
                DownloadStatus.Stopped,
                0L,
                DownloadStatus.Paused,
                CancellationToken
            );
            pause.Committed.ShouldBeTrue();
            pause.Outcome.IsSuccess.ShouldBeTrue();
        }
        finally
        {
            finish.TrySetResult(Result.Ok());
        }
        var result = await pending;

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var after = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (after.ToKey(), after.ParentId, after.DownloadStatus, after.FileLocationUrl).ShouldBe(
            (key, file.ParentId, DownloadStatus.Paused, file.FileLocationUrl)
        );
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(DownloadStatus.Paused);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(1L);
        queue.IsBusy.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, true)]
    public async Task ShouldPreserveNewerControl_WhenRestartLosesOwnership(
        bool atSettlement,
        bool restartAgain,
        bool missingSource
    )
    {
        // Arrange
        await SetupDatabase(72164, c =>
        {
            c.MovieCount = 1;
            c.MovieDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var source = await db.PlexMovieData.Include(x => x.PlexMovie).SingleAsync(CancellationToken);
        db.Entry(file)
            .CurrentValues.SetValues(
                new
                {
                    source.PlexMovie!.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    FileName = "before.mkv",
                    Title = "before.mkv",
                    FileLocationUrl = "/before",
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        if (missingSource)
            db.PlexMovieData.Remove(source);
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Stopped);
        source.GetFileName.ShouldNotBe(file.FileName);
        var saved = atSettlement && !missingSource;
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns<Guid>(real.GetLifecycleRevision)
            .Verifiable(Times.Exactly(saved || !atSettlement && restartAgain ? 2 : 1));
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(key, DownloadStatus.Stopped, 0L, DownloadStatus.Restarting, CancellationToken)
            )
            .Returns(async () =>
            {
                var claim = await changeStatus(
                    key,
                    DownloadStatus.Stopped,
                    0L,
                    DownloadStatus.Restarting,
                    CancellationToken,
                    null
                );
                if (!atSettlement)
                {
                    reached.SetResult();
                    await resume.Task.WaitAsync(CancellationToken);
                }
                return claim;
            })
            .Verifiable(Times.Once());
        var terminal = missingSource ? DownloadStatus.SourceUnavailable : DownloadStatus.Queued;
        dispatcher
            .Setup(x => x.TryChangeStatusAsync(key, DownloadStatus.Restarting, 1L, terminal, CancellationToken))
            .Returns(async () =>
            {
                reached.SetResult();
                await resume.Task.WaitAsync(CancellationToken);
                return await changeStatus(key, DownloadStatus.Restarting, 1L, terminal, CancellationToken, null);
            })
            .Verifiable(atSettlement ? Times.Once() : Times.Never());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Restarting,
                    1L,
                    DownloadStatus.Stopped,
                    CancellationToken.None
                )
            )
            .Returns(changeStatus)
            .Verifiable(atSettlement ? Times.Never() : Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(key), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(saved ? Times.Once() : Times.Never());

        // Act
        var pending = TestHandlerExecuteAsync(new RestartDownloadTaskCommand(key.Id));
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Restarting);
            var stopped = await real.TryChangeStatusAsync(
                key,
                DownloadStatus.Restarting,
                1L,
                DownloadStatus.Stopped,
                CancellationToken
            );
            stopped.Committed.ShouldBeTrue();
            stopped.Outcome.IsSuccess.ShouldBeTrue();
            if (restartAgain)
            {
                var newer = await real.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Stopped,
                    2L,
                    DownloadStatus.Restarting,
                    CancellationToken
                );
                newer.Committed.ShouldBeTrue();
                newer.Outcome.IsSuccess.ShouldBeTrue();
            }
        }
        finally
        {
            resume.TrySetResult();
        }
        var result = await pending;

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var after = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var expected = restartAgain ? DownloadStatus.Restarting : DownloadStatus.Stopped;
        (after.ToKey(), after.ParentId, after.DownloadStatus).ShouldBe((key, file.ParentId, expected));
        (after.FileName, after.FileLocationUrl, after.DataTotal).ShouldBe(
            saved
                ? (source.GetFileName, source.Key, source.Size)
                : (file.FileName, file.FileLocationUrl, file.DataTotal)
        );
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        real.GetLifecycleRevision(key.Id).ShouldBe(restartAgain ? 3L : 2L);
        var logs = await db
            .DownloadTaskMovieFileLogs.Where(x => x.DownloadTaskFileId == key.Id)
            .Select(x => x.Status)
            .ToListAsync(CancellationToken);
        logs.ShouldNotContain(DownloadStatus.Queued);
        logs.ShouldNotContain(DownloadStatus.SourceUnavailable);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Restarting, false, false)]
    [Arguments(DownloadStatus.Restarting, true, true)]
    [Arguments(DownloadStatus.Queued, false, true)]
    [Arguments(DownloadStatus.Queued, true, false)]
    [Arguments(DownloadStatus.SourceUnavailable, false, false)]
    [Arguments(DownloadStatus.SourceUnavailable, true, true)]
    public async Task ShouldRestoreOnlyUnsettledRestartsAndWakeCommittedWork_WhenDispatchFails(
        DownloadStatus rejected,
        bool afterCommit,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(72165, c =>
        {
            c.MovieCount = 1;
            c.MovieDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var source = await db.PlexMovieData.Include(x => x.PlexMovie).SingleAsync(CancellationToken);
        db.Entry(file)
            .CurrentValues.SetValues(
                new
                {
                    source.PlexMovie!.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    FileName = "previous.mkv",
                    Title = "previous.mkv",
                    FileLocationUrl = "/previous",
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        if (rejected == DownloadStatus.SourceUnavailable)
            db.PlexMovieData.Remove(source);
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Stopped);
        var rejectClaim = rejected == DownloadStatus.Restarting;
        var refreshed = rejected == DownloadStatus.Queued;
        var restore = rejectClaim ? afterCommit : !afterCommit;
        var failure = cancelled
            ? ResultExtensions.TaskIsCancelled("Restart transition")
            : Result.Fail("Transition failed");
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
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns<Guid>(real.GetLifecycleRevision)
            .Verifiable(Times.Exactly(refreshed ? 2 : 1));
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(key, DownloadStatus.Stopped, 0L, DownloadStatus.Restarting, CancellationToken)
            )
            .Returns(async () =>
            {
                if (rejectClaim && !afterCommit)
                    return (false, failure);
                var claim = await changeStatus(
                    key,
                    DownloadStatus.Stopped,
                    0L,
                    DownloadStatus.Restarting,
                    CancellationToken,
                    null
                );
                return rejectClaim ? (claim.Committed, failure) : claim;
            })
            .Verifiable(Times.Once());
        if (!rejectClaim)
            dispatcher
                .Setup(x => x.TryChangeStatusAsync(key, DownloadStatus.Restarting, 1L, rejected, CancellationToken))
                .Returns(async () =>
                {
                    if (!afterCommit)
                        return (false, failure);
                    var change = await changeStatus(
                        key,
                        DownloadStatus.Restarting,
                        1L,
                        rejected,
                        CancellationToken,
                        null
                    );
                    return (change.Committed, failure);
                })
                .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Restarting,
                    1L,
                    DownloadStatus.Stopped,
                    CancellationToken.None
                )
            )
            .Returns(changeStatus)
            .Verifiable(restore ? Times.Once() : Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(key), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, DownloadStatus.SourceUnavailable))
            .ReturnsAsync(true)
            .Verifiable(rejected == DownloadStatus.SourceUnavailable && afterCommit ? Times.Once() : Times.Never());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(refreshed ? Times.Once() : Times.Never());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(refreshed && afterCommit ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(key.Id));

        // Assert
        result.ShouldBeSameAs(failure);
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        var after = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var expected = !rejectClaim && afterCommit ? rejected : DownloadStatus.Stopped;
        (after.ToKey(), after.ParentId, after.DownloadStatus).ShouldBe((key, file.ParentId, expected));
        (after.FileName, after.FileLocationUrl).ShouldBe(
            refreshed ? (source.GetFileName, source.Key) : (file.FileName, file.FileLocationUrl)
        );
        if (!rejectClaim || afterCommit)
            (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        real.GetLifecycleRevision(key.Id).ShouldBe(rejectClaim && !afterCommit ? 0L : 2L);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRollBackTrackAndFileAndStopRefresh_WhenMusicSaveIsInterrupted(bool cancelled)
    {
        // Arrange
        await SetupDatabase(88366, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistCount = 1;
            c.MusicAlbumCount = 1;
            c.MusicTrackCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 2;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var source = await db
            .PlexMusicTrackData.Include(x => x.PlexTrack)
                .ThenInclude(x => x!.PlexAlbum)
                    .ThenInclude(x => x!.PlexArtist)
            .SingleAsync(CancellationToken);
        var files = await db
            .DownloadTaskMusicTrackFiles.AsTracking()
            .Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        files.Length.ShouldBe(2);
        var target = files[0];
        var sibling = files[1];
        var track = target.Parent!;
        var album = track.Parent!;
        var artist = album.Parent!;
        var sourceAlbum = source.PlexTrack!.PlexAlbum!;
        var sourceArtist = sourceAlbum.PlexArtist!;
        db.Entry(artist).CurrentValues.SetValues(new { sourceArtist.PlexApiRatingKey, sourceArtist.Title });
        db.Entry(album).CurrentValues.SetValues(new { sourceAlbum.PlexApiRatingKey, sourceAlbum.Title });
        db.Entry(track).CurrentValues.SetValues(new { PlexApiRatingKey = -1, source.PlexTrack.Title });
        db.Entry(sibling.Parent!).CurrentValues.SetValues(new { PlexApiRatingKey = -2 });
        sibling.DownloadStatus = DownloadStatus.Paused;
        sibling.DataReceived = 513;
        db.Entry(target)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiRatingKey = -1,
                    PlexApiMediaId = -4L,
                    PlexApiPartId = -5L,
                    FileName = "original.flac",
                    FileLocationUrl = "/original",
                    source.AudioQuality,
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        var key = target.ToKey();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Stopped);
        var handlerDb = IDbContext;
        var context = (DbContext)handlerDb;
        Exception failure = cancelled
            ? new OperationCanceledException(CancellationToken)
            : new DbUpdateException("Refresh write failed");
        context.SavedChanges += (_, _) =>
        {
            // Fail after both SQL updates, before the owning transaction commits. Log saves are independent.
            if (context.ChangeTracker.Entries<DownloadTaskMusicTrackFile>().Any(x => x.Entity.Id == target.Id))
                throw failure;
        };
        SetupDependencies(b =>
        {
            b.RegisterInstance(handlerDb).As<IReaparrDbContext>().ExternallyOwned();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(key), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(target.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        var after = await IDbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus, x.DataReceived))
            .ShouldBe(files.Select(x => (x.Id, x.ParentId, x.DownloadStatus, x.DataReceived)));
        var saved = after[0];
        (saved.PlexApiRatingKey, saved.PlexApiMediaId, saved.PlexApiPartId).ShouldBe((-1, -4L, -5L));
        (saved.FileName, saved.FileLocationUrl).ShouldBe(("original.flac", "/original"));
        (saved.Parent!.PlexApiRatingKey, saved.Parent.DownloadStatus).ShouldBe((-1, DownloadStatus.Stopped));
        after[1].Parent!.PlexApiRatingKey.ShouldBe(-2);
        Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>().GetLifecycleRevision(key.Id).ShouldBe(2L);
        var statuses = await db
            .DownloadTaskTrackFileLogs.Where(x => x.DownloadTaskFileId == key.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.Status)
            .ToListAsync(CancellationToken);
        statuses.Last().ShouldBe(DownloadStatus.Stopped);
        statuses.ShouldNotContain(DownloadStatus.Queued);
        statuses.ShouldNotContain(DownloadStatus.SourceUnavailable);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRestoreParentStatusFromRestartingAndNotifyDispatcher_WhenFirstChildStopFails()
    {
        // Arrange
        await SetupDatabase(88370, c =>
        {
            c.TvShowDownloadTasksCount = 1;
            c.TvShowSeasonDownloadTasksCount = 1;
            c.TvShowEpisodeDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        var showKey = show.ToKey();
        var children = await db.GetDownloadableChildTaskKeys(showKey, CancellationToken);
        foreach (var child in children)
            (await db.SetDownloadStatus(child, DownloadStatus.Paused)).ShouldBe(1);
        await db.DetermineDownloadStatus(children[0], CancellationToken);
        (await db.GetDownloadStatusAsync(showKey)).ShouldBe(DownloadStatus.Paused);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(showKey, DownloadStatus.Restarting, CancellationToken))
            .Returns(async () =>
            {
                // Leave the parent persisted as Restarting to verify the finally rollup restores and notifies it.
                (await db.SetDownloadStatus(showKey, DownloadStatus.Restarting)).ShouldBe(1);
            })
            .Verifiable(Times.Once());
        dispatcher.Setup(x => x.NotifyFileTransferProgress(showKey)).Verifiable(Times.Once());
        var stopFailure = Result.Fail("File locked during stop");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(children[0]), CancellationToken))
            .ReturnsAsync(stopFailure)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(show.Id));

        // Assert
        result.ShouldBeSameAs(stopFailure);
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        using var after = IDbContext;
        (await after.GetDownloadStatusAsync(showKey)).ShouldBe(DownloadStatus.Paused);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldDeferMoveQueueAcrossGroupRestart_WhenStoppingMovingSiblingWouldWakeReadySibling()
    {
        // Arrange
        await SetupDatabase(88371, c =>
        {
            c.TvShowDownloadTasksCount = 2;
            c.TvShowSeasonDownloadTasksCount = 1;
            c.TvShowEpisodeDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var shows = await db
            .DownloadTaskTvShow.AsTracking()
            .IncludeAll()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var targetShow = shows[0];
        var unrelatedShow = shows[1];
        var targetFiles = targetShow
            .Children.SelectMany(s => s.Children)
            .SelectMany(e => e.Children)
            .OrderBy(x => x.Id)
            .ToArray();
        var unrelatedFile = unrelatedShow
            .Children.SelectMany(s => s.Children)
            .SelectMany(e => e.Children)
            .OrderBy(x => x.Id)
            .First();
        var movingEpisode = targetFiles[0];
        var readyEpisode = targetFiles[1];
        movingEpisode.DownloadStatus = DownloadStatus.Moving;
        readyEpisode.DownloadStatus = DownloadStatus.DownloadFinished;
        db.Entry(readyEpisode).Property(nameof(DownloadTaskBase.CreatedAt)).CurrentValue = DateTime.UtcNow.AddMinutes(
            -10
        );
        unrelatedFile.DownloadStatus = DownloadStatus.DownloadFinished;
        db.Entry(unrelatedFile).Property(nameof(DownloadTaskBase.CreatedAt)).CurrentValue = DateTime.UtcNow.AddMinutes(
            -1
        );
        await db.SaveChangesAsync(CancellationToken);

        SetupDependencies(b =>
            b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>().SingleInstance()
        );
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var moveScheduler = Mock.Mock<IMoveDownloadFileScheduler>();
        moveScheduler
            .Setup(x => x.IsDownloadFileMoving(movingEpisode.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        moveScheduler
            .Setup(x => x.IsDownloadFileMoving(readyEpisode.ToKey(), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        moveScheduler
            .Setup(x => x.StopMoveDownloadFileJob(movingEpisode.ToKey(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        moveScheduler
            .Setup(x =>
                x.StartMoveDownloadFileJob(readyEpisode.ToKey(), It.IsAny<CancellationToken>(), It.IsAny<long?>())
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        moveScheduler
            .Setup(x => x.StartMoveDownloadFileJob(unrelatedFile.ToKey(), CancellationToken.None, null))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), CancellationToken))
            .ReturnsAsync(false);

        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(targetShow.ToKey(), DownloadStatus.Restarting, CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        dispatcher.Setup(x => x.GetLifecycleRevision(It.IsAny<Guid>())).Returns(0L);
        dispatcher
            .Setup(x =>
                x.OnStatusChangedAsync(It.IsAny<DownloadTaskKey>(), DownloadStatus.Stopped, CancellationToken.None)
            )
            .Returns(Task.CompletedTask);
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.Stopped,
                    0L,
                    DownloadStatus.Restarting,
                    CancellationToken,
                    null
                )
            )
            .Returns(
                async (
                    DownloadTaskKey k,
                    DownloadStatus _,
                    long _,
                    DownloadStatus next,
                    CancellationToken _,
                    Result? _
                ) =>
                {
                    (await db.SetDownloadStatus(k, next)).ShouldBe(1);
                    return (true, Result.Ok());
                }
            );
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.Restarting,
                    1L,
                    DownloadStatus.SourceUnavailable,
                    CancellationToken,
                    null
                )
            )
            .Returns(
                async (
                    DownloadTaskKey k,
                    DownloadStatus _,
                    long _,
                    DownloadStatus next,
                    CancellationToken _,
                    Result? _
                ) =>
                {
                    (await db.SetDownloadStatus(k, next)).ShouldBe(1);
                    return (true, Result.Ok());
                }
            );
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e =>
                        e.PlexServerIds.SequenceEqual(new[] { targetShow.PlexServerId })
                    ),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<StopDownloadTaskCommand>(), CancellationToken))
            .Returns(
                (StopDownloadTaskCommand cmd, CancellationToken ct) =>
                    Mock.Create<StopDownloadTaskCommandHandler>().ExecuteAsync(cmd, ct)
            )
            .Verifiable(Times.Exactly(2));
        executor
            .Setup(x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(targetShow.Id));

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        moveScheduler.Verify();
        executor.Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }
}
