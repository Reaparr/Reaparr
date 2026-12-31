using System.Collections.Concurrent;
using System.Diagnostics;

namespace Reaparr.Application.UnitTests;

public class DownloadTaskUpdateDispatcherMovieUnitTests : BaseUnitTest<DownloadTaskUpdateDispatcher>
{
    private async Task WaitForPatchCount<T>(IReadOnlyCollection<T> collection, int expectedCount)
    {
        for (var i = 0; i < 40 && collection.Count < expectedCount; i++)
            await Task.Delay(100, CancellationToken);

        collection.Count.ShouldBeGreaterThanOrEqualTo(expectedCount);
    }

    private async Task WaitUntilAsync(Func<Task<bool>> predicate, int timeoutMs = 4_000, int pollIntervalMs = 100)
    {
        var started = DateTime.UtcNow;

        while (DateTime.UtcNow - started < TimeSpan.FromMilliseconds(timeoutMs))
        {
            if (await predicate())
                return;

            await Task.Delay(pollIntervalMs, CancellationToken);
        }

        (await predicate()).ShouldBeTrue();
    }

    [Test]
    [Arguments(DownloadStatus.Completed, DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.Completed, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.MoveFinished, DownloadStatus.AutoMovePaused)]
    [Arguments(DownloadStatus.MoveFinished, DownloadStatus.Paused)]
    [Arguments(DownloadStatus.DownloadFinished, DownloadStatus.Paused)]
    [Arguments(DownloadStatus.Downloading, DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.Queued, DownloadStatus.AutoMovePaused)]
    [Arguments(DownloadStatus.Stopped, DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.Stopped, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.Restarting, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.SourceUnavailable, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.PlexPassRequired, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.AuthError, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.IntegrityError, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.Error, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.DownloadClientError, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.StorageError, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.ServerUnreachable, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.MoveError, DownloadStatus.AutoMovePaused)]
    [Arguments(DownloadStatus.Paused, DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.Paused, DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.MovePaused, DownloadStatus.AutoMovePaused)]
    public async Task ShouldIgnoreLatePause_WhenFileAdvancedBeforeDispatch(DownloadStatus current, DownloadStatus pause)
    {
        // Arrange
        await SetupDatabase(84342, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        file.DownloadStatus = current;
        file.DataReceived = file.DataTotal = 5000;
        file.DownloadSpeed = current == DownloadStatus.Downloading ? 128 : 0;
        file.TimeRemaining = current == DownloadStatus.Downloading ? 12 : 0;
        await db.SaveChangesAsync(CancellationToken);
        await db.DetermineDownloadStatus(file.ToKey(), CancellationToken);
        var dispatcher = Sut;

        // Act
        await dispatcher.OnStatusChangedAsync(file.ToKey(), pause, CancellationToken);

        // Assert
        var snapshot = await dispatcher.GetSnapshotAsync(CancellationToken);
        var root = snapshot.Downloads.Single().Downloads.Single();
        var child = root.Children.Single();
        (root.Id, root.Status, child.Id, child.Status, child.DataReceived).ShouldBe(
            (file.ParentId, current, file.Id, current, 5000L)
        );
        dispatcher.GetLifecycleRevision(file.Id).ShouldBe(0L);
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.DownloadStatus, saved.DownloadSpeed, saved.TimeRemaining).ShouldBe(
            (current, file.DownloadSpeed, file.TimeRemaining)
        );
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        (
            await db.DownloadTaskMovieFileLogs.Where(x => x.Status == pause).ToListAsync(CancellationToken)
        ).ShouldBeEmpty();
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.Stopped)]
    public async Task ShouldRejectLateCompletion_WhenProvisionalQueueEntryIsRestored(DownloadStatus previous)
    {
        // Arrange
        await SetupDatabase(84358, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = previous;
        file.DataTotal = 1000;
        file.DataReceived = previous == DownloadStatus.Stopped ? 0 : 250;
        file.Percentage = file.DataReceived / 10m;
        await db.SaveChangesAsync(CancellationToken);
        using var dispatcher = Sut;
        await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Queued, CancellationToken);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        var queuedRevision = dispatcher.GetLifecycleRevision(key.Id);
        var completion = new DownloadTaskProgress
        {
            LifecycleRevision = queuedRevision,
            DataReceived = 1000,
            DataTotal = 1000,
            Percentage = 100,
            TimeRemaining = 0,
            DownloadSpeed = 0,
        };

        // Act
        var (restored, rollback) = await dispatcher.TryChangeStatusAsync(
            key,
            DownloadStatus.Queued,
            queuedRevision,
            previous,
            CancellationToken.None
        );
        var (committed, late) = await dispatcher.PersistProgressAsync(
            key,
            completion,
            cancellationToken: CancellationToken
        );

        // Assert
        committed.ShouldBeFalse();
        restored.ShouldBeTrue();
        rollback.IsSuccess.ShouldBeTrue();
        rollback.Errors.ShouldBeEmpty();
        late.IsSuccess.ShouldBeTrue();
        late.Errors.ShouldBeEmpty();
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(queuedRevision + 1);
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DataTotal, saved.Percentage).ShouldBe(
            (key, previous, file.DataReceived, 1000L, file.Percentage)
        );
        var parent = await db.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken);
        (parent.Id, parent.DownloadStatus).ShouldBe((file.ParentId, previous));
        Mock.Mock<IDownloadHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldResumeTheObservedPause_WhenItsNotificationIsStillPending()
    {
        // Arrange
        await SetupDatabase(84359, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        var notifying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, DownloadStatus.AutoPaused))
            .Returns(() =>
            {
                notifying.SetResult();
                return delivered.Task;
            })
            .Verifiable(Times.Once());
        using var dispatcher = Sut;
        dispatcher.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = 400,
                Percentage = 40,
                DownloadSpeed = 30,
                TimeRemaining = 20,
            }
        );

        // Act
        var pause = dispatcher.OnStatusChangedAsync(key, DownloadStatus.AutoPaused, CancellationToken);
        await notifying.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        Task<(bool Committed, Result Outcome)> resume;
        try
        {
            var observed = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
            (observed.DownloadStatus, observed.DataReceived, observed.DownloadSpeed, observed.TimeRemaining).ShouldBe(
                (DownloadStatus.AutoPaused, 400L, 0L, 0)
            );
            resume = dispatcher.TryChangeStatusAsync(
                key,
                DownloadStatus.AutoPaused,
                dispatcher.GetLifecycleRevision(key.Id),
                DownloadStatus.Queued,
                CancellationToken
            );
            resume.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            delivered.TrySetResult(true);
        }
        await pause.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var result = await resume.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.Committed.ShouldBeTrue();
        result.Outcome.IsSuccess.ShouldBeTrue();
        result.Outcome.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        (await db.DownloadTaskMovie.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(DownloadStatus.Queued);
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepReplacementProgress_WhenOldWriterReportsAfterRequeue(bool started)
    {
        // Arrange
        await SetupDatabase(84360, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        var stale = new DownloadTaskProgress
        {
            DataTotal = 1000,
            DataReceived = 900,
            Percentage = 90,
        };
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(started ? Times.Once() : Times.Never());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
            .ReturnsAsync(true)
            .Verifiable(started ? Times.Once() : Times.Never());
        using var dispatcher = Sut;
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(stale.LifecycleRevision);
        await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);
        await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Queued, CancellationToken);
        if (started)
            await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken);
        var revision = dispatcher.GetLifecycleRevision(key.Id);
        revision.ShouldBe(started ? 3L : 2L);
        var status = started ? DownloadStatus.Downloading : DownloadStatus.Queued;
        (await db.GetDownloadStatusAsync(key)).ShouldBe(status);
        dispatcher.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                LifecycleRevision = revision,
                DataTotal = 200,
                DataReceived = 50,
                Percentage = 25,
            }
        );

        // Act
        dispatcher.OnProgressUpdated(key, stale);
        var (committed, late) = await dispatcher.PersistProgressAsync(
            key,
            stale with
            {
                DataReceived = 1000,
                Percentage = 100,
            },
            cancellationToken: CancellationToken
        );
        var (paused, pause) = await dispatcher.TryChangeStatusAsync(
            key,
            status,
            revision,
            DownloadStatus.Paused,
            CancellationToken
        );

        // Assert
        committed.ShouldBeFalse();
        late.IsSuccess.ShouldBeTrue();
        late.Errors.ShouldBeEmpty();
        paused.ShouldBeTrue();
        pause.IsSuccess.ShouldBeTrue();
        pause.Errors.ShouldBeEmpty();
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DownloadStatus, saved.DataTotal, saved.DataReceived, saved.Percentage).ShouldBe(
            (key, DownloadStatus.Paused, 200L, 50L, 25m)
        );
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(DownloadStatus.Paused);
        Mock.Mock<IDownloadHubService>().VerifyNoOtherCalls();
        scheduler.Verify();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldIgnoreStalePausedPartResume_WhenSecondPauseSupersedesPendingResume()
    {
        // Arrange
        await SetupDatabase(84351, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        var db = IDbContext;
        var parent = (await db.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var parts = await db.GetDownloadableChildTaskKeys(parent, CancellationToken);
        parts.Count.ShouldBe(2);
        var part = parts[0];
        part.Type.ShouldBe(DownloadTaskType.MovieData);
        var sibling = parts[1];
        var siblingStatus = await db.GetDownloadStatusAsync(sibling);
        siblingStatus.ShouldNotBeNull();
        await db.SetDownloadStatus(part, DownloadStatus.Paused);
        var dispatcher = Sut;
        dispatcher.GetLifecycleRevision(part.Id).ShouldBe(0L);

        // Act — a second manual pause on the already-paused part supersedes the pending resume.
        await dispatcher.OnStatusChangedAsync(part, DownloadStatus.Paused, CancellationToken);
        dispatcher.GetLifecycleRevision(part.Id).ShouldBe(1L);

        // The resume captured revision 0 before the second pause; it must not re-queue the part.
        var (staleCommitted, staleResume) = await dispatcher.TryChangeStatusAsync(
            part,
            DownloadStatus.Paused,
            0L,
            DownloadStatus.Queued,
            CancellationToken
        );

        // Assert the stale resume was ignored, then prove a fresh revision still commits.
        staleCommitted.ShouldBeFalse();
        staleResume.IsSuccess.ShouldBeTrue();
        staleResume.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(part)).ShouldBe(DownloadStatus.Paused);
        dispatcher.GetLifecycleRevision(part.Id).ShouldBe(1L);

        var (freshCommitted, freshResume) = await dispatcher.TryChangeStatusAsync(
            part,
            DownloadStatus.Paused,
            1L,
            DownloadStatus.Queued,
            CancellationToken
        );
        freshCommitted.ShouldBeTrue();
        freshResume.IsSuccess.ShouldBeTrue();
        freshResume.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(part)).ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(sibling)).ShouldBe(siblingStatus);
        dispatcher.GetLifecycleRevision(sibling.Id).ShouldBe(0L);
        (
            await db.DownloadTaskMovieFileLogs.CountAsync(
                x => x.DownloadTaskFileId == part.Id && x.Status == DownloadStatus.Queued,
                CancellationToken
            )
        ).ShouldBe(1);
    }

    [Test]
    [Arguments(DownloadStatus.MoveFinished, DownloadStatus.MovePaused, true)]
    [Arguments(DownloadStatus.MoveError, DownloadStatus.AutoMovePaused, true)]
    [Arguments(DownloadStatus.MoveFinished, DownloadStatus.Queued, true)]
    [Arguments(DownloadStatus.MoveError, DownloadStatus.Restarting, true)]
    [Arguments(DownloadStatus.MoveFinished, DownloadStatus.Queued, false)]
    [Arguments(DownloadStatus.MoveError, DownloadStatus.Restarting, false)]
    [Arguments(DownloadStatus.MoveError, DownloadStatus.MoveFinished, false)]
    [Arguments(DownloadStatus.Moving, DownloadStatus.MoveFinished, false)]
    public async Task ShouldDiscardLateMoveResult_WhenTransferNoLongerOwnsFile(
        DownloadStatus proposed,
        DownloadStatus winner,
        bool guarded
    )
    {
        // Arrange
        await SetupDatabase(84359, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = DownloadStatus.Moving;
        file.FileDataTransferred = file.CurrentFileTransferBytesOffset = 123;
        await db.SaveChangesAsync(CancellationToken);
        var dispatcher = Sut;
        var revision = dispatcher.GetLifecycleRevision(key.Id);
        (await db.SetDownloadStatus(key, winner)).ShouldBe(1);

        // Act
        var (committed, outcome) = guarded
            ? await dispatcher.TryChangeStatusAsync(key, DownloadStatus.Moving, revision, proposed, CancellationToken)
            : await dispatcher.TryChangeStatusAsync(key, proposed, CancellationToken);

        // Assert
        (committed, outcome.IsSuccess, outcome.Errors.Count).ShouldBe((false, true, 0));
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(revision);
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DownloadStatus, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (key, winner, 123L, 123L)
        );
        (
            await db.DownloadTaskMovieFileLogs.Where(x => x.DownloadTaskFileId == key.Id).ToListAsync(CancellationToken)
        ).ShouldBeEmpty();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldClearSpeedAndEta_WhenTransitioningOutOfDownloadingToStopped()
    {
        // Arrange
        await SetupDatabase(84360, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus = DownloadStatus.Downloading;
        file.DownloadSpeed = 500_000;
        file.TimeRemaining = 42;
        await db.SaveChangesAsync(CancellationToken);
        var dispatcher = Sut;
        var revision = dispatcher.GetLifecycleRevision(key.Id);

        // Act
        var (committed, outcome) = await dispatcher.TryChangeStatusAsync(
            key,
            DownloadStatus.Downloading,
            revision,
            DownloadStatus.Stopped,
            CancellationToken
        );

        // Assert
        (committed, outcome.IsSuccess, outcome.Errors.Count).ShouldBe((true, true, 0));
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.DownloadStatus, saved.DownloadSpeed, saved.TimeRemaining).ShouldBe((DownloadStatus.Stopped, 0L, 0));
    }

    [Test]
    public async Task ShouldCommitCompletionAndNotifyOnce_WhenMoveFinishedFileCompletes()
    {
        // Arrange
        await SetupDatabase(84352, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        await db.SetDownloadStatus(file.ToKey(), DownloadStatus.MoveFinished);
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackDownloadCompletedAsync(
                    file.Id,
                    DownloadTaskType.MovieData,
                    null,
                    "movie.mkv",
                    "/dest/movie.mkv",
                    1234
                )
            )
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var (committed, outcome) = await Sut.OnFileMovedAsync(file.ToKey(), "/dest/movie.mkv", 1234);

        // Assert
        committed.ShouldBeTrue();
        outcome.IsSuccess.ShouldBeTrue();
        outcome.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBe(DownloadStatus.Completed);
        (
            await db.DownloadTaskMovieFileLogs.CountAsync(
                x => x.DownloadTaskFileId == file.Id && x.Status == DownloadStatus.Completed,
                CancellationToken
            )
        ).ShouldBe(1);
        Mock.Mock<INotificationIntegration>().Verify();
    }

    [Test]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.MovePaused)]
    public async Task ShouldNotCommitCompletion_WhenMoveWasSupersededByStopOrPause(DownloadStatus superseding)
    {
        // Arrange
        await SetupDatabase(84353, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        await db.SetDownloadStatus(file.ToKey(), DownloadStatus.MoveFinished);
        // A concurrent stop/pause wins before the move completion lands.
        await db.SetDownloadStatus(file.ToKey(), superseding);

        // Act
        var (committed, outcome) = await Sut.OnFileMovedAsync(file.ToKey(), "/dest/movie.mkv", 1234);

        // Assert — the stale completion must not resurrect a stopped/paused file.
        committed.ShouldBeFalse();
        outcome.IsSuccess.ShouldBeTrue();
        outcome.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBe(superseding);
        (
            await db.DownloadTaskMovieFileLogs.CountAsync(
                x => x.DownloadTaskFileId == file.Id && x.Status == DownloadStatus.Completed,
                CancellationToken
            )
        ).ShouldBe(0);
        Mock.Mock<INotificationIntegration>()
            .Verify(
                x =>
                    x.TrackDownloadCompletedAsync(
                        It.IsAny<Guid>(),
                        It.IsAny<DownloadTaskType>(),
                        It.IsAny<long?>(),
                        It.IsAny<string?>(),
                        It.IsAny<string?>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldSendDeletedIds_WhenStatusChangedToDeleted()
    {
        // Arrange
        await SetupDatabase(84336, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(movieFile.PlexServerId))
            .ReturnsAsync(true);

        var capturedDeletedIds = new List<IReadOnlyCollection<Guid>?>();
        var capturedUpserts = new List<IReadOnlyCollection<DownloadPatchDTO>>();
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, deletedIds, _) =>
                {
                    capturedUpserts.Add(upserts);
                    capturedDeletedIds.Add(deletedIds);
                }
            )
            .Returns(Task.CompletedTask);

        var sut = Sut;

        // Act
        await sut.OnStatusChangedAsync(movieFile.ToKey(), DownloadStatus.Deleted, CancellationToken);

        // Assert

        capturedDeletedIds.ShouldNotBeEmpty();
        var deletedPatch = capturedDeletedIds.Last();
        deletedPatch.ShouldNotBeNull();
        deletedPatch.ShouldContain(movieFile.Id);

        capturedUpserts.Last().ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldSendHundredPercentPatch_WhenMovieFileIsCompletedWithStaleStoredPercentage()
    {
        // Arrange - movie file equivalent of the completed stale-percentage regression.
        await SetupDatabase(84332, config => config.MovieDownloadTasksCount = 1);

        var movieFile = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);

        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == movieFile.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DataTotal, 2_000L)
                        .SetProperty(x => x.DataReceived, 40L)
                        .SetProperty(x => x.FileDataTransferred, 2_000L)
                        .SetProperty(x => x.CurrentFileTransferBytesOffset, 2_000L)
                        .SetProperty(x => x.FileTransferSpeed, 0L)
                        .SetProperty(x => x.DownloadSpeed, 0L)
                        .SetProperty(x => x.TimeRemaining, 0)
                        .SetProperty(x => x.Percentage, 2m)
                        .SetProperty(x => x.DownloadStatus, DownloadStatus.Completed),
                CancellationToken
            );

        var capturedPatches = new List<IReadOnlyCollection<DownloadPatchDTO>>();

        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, _, _) => capturedPatches.Add(upserts)
            )
            .Returns(Task.CompletedTask);

        var sut = Sut;

        // Act
        await sut.StartAsync(CancellationToken.None);
        sut.NotifyFileTransferProgress(movieFile.ToKey());

        await WaitForPatchCount(capturedPatches, 1);
        await sut.StopAsync(CancellationToken.None);

        // Assert
        var fileTaskPatch = capturedPatches.SelectMany(x => x).FirstOrDefault(x => x.Id == movieFile.Id);
        fileTaskPatch.ShouldNotBeNull();
        fileTaskPatch.Status.ShouldBe(DownloadStatus.Completed);
        fileTaskPatch.Percentage.ShouldBe(100m);
    }

    [Test]
    public async Task ShouldSendPatchWithFileTransferPercentage_WhenNotifyFileTransferProgressIsCalled()
    {
        // Arrange — verifies that calling NotifyFileTransferProgress triggers the dispatcher flush,
        // which reads the persisted FileDataTransferred from the DB and broadcasts the correct percentage
        // (fixing the bug where no patch was sent during the move phase).
        await SetupDatabase(84330, config => config.MovieDownloadTasksCount = 1);

        var movieFile = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);

        // Simulate mid-move DB state: 50% through the file transfer
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == movieFile.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DataTotal, 1000L)
                        .SetProperty(x => x.FileDataTransferred, 500L)
                        .SetProperty(x => x.CurrentFileTransferBytesOffset, 500L)
                        .SetProperty(x => x.FileTransferSpeed, 50_000_000L)
                        .SetProperty(x => x.DownloadStatus, DownloadStatus.Moving),
                CancellationToken
            );

        var capturedPatches = new List<IReadOnlyCollection<DownloadPatchDTO>>();
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, _, _) => capturedPatches.Add(upserts)
            )
            .Returns(Task.CompletedTask);

        var sut = Sut;
        await sut.StartAsync(CancellationToken.None);

        // Act
        sut.NotifyFileTransferProgress(movieFile.ToKey());

        await WaitForPatchCount(capturedPatches, 1);
        await sut.StopAsync(CancellationToken.None);

        // Assert — the dispatcher sent a patch carrying the current transfer progress.
        // The mapper derives Percentage from FileDataTransferred/DataTotal when in FileTransfer phase:
        // DataFormat.GetPercentage(500, 1000) = 50.00m
        capturedPatches.ShouldNotBeEmpty();
        var fileTaskPatch = capturedPatches.SelectMany(x => x).FirstOrDefault(x => x.Id == movieFile.Id);
        fileTaskPatch.ShouldNotBeNull();
        fileTaskPatch.Status.ShouldBe(DownloadStatus.Moving);
        fileTaskPatch.Percentage.ShouldBe(50.00m);
    }

    [Test]
    public async Task ShouldNotWriteDownloadingLogAfterPauseTransition()
    {
        await SetupDatabase(84329, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(movieFile.PlexServerId))
            .ReturnsAsync(true);

        var sut = Sut;
        await sut.StartAsync(CancellationToken.None);

        sut.OnProgressUpdated(
            movieFile.ToKey(),
            new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = 500,
                Percentage = 50,
                DownloadSpeed = 10,
            }
        );

        await sut.OnStatusChangedAsync(movieFile.ToKey(), DownloadStatus.Paused, CancellationToken);

        sut.OnProgressUpdated(
            movieFile.ToKey(),
            new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = 950,
                Percentage = 95,
                DownloadSpeed = 10,
            }
        );

        await WaitUntilAsync(async () =>
        {
            var logs = await IDbContext
                .DownloadTaskMovieFileLogs.AsNoTracking()
                .Where(x => x.DownloadTaskFileId == movieFile.Id)
                .OrderBy(x => x.Id)
                .ToListAsync(CancellationToken);

            var pauseLog = logs.LastOrDefault(x => x.Status == DownloadStatus.Paused);
            return pauseLog is not null && !logs.Any(x => x.Id > pauseLog.Id && x.Status == DownloadStatus.Downloading);
        });
        await sut.StopAsync(CancellationToken.None);

        var logs = await IDbContext
            .DownloadTaskMovieFileLogs.AsNoTracking()
            .Where(x => x.DownloadTaskFileId == movieFile.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);

        var pauseLog = logs.LastOrDefault(x => x.Status == DownloadStatus.Paused);
        pauseLog.ShouldNotBeNull();

        logs.ShouldContain(x => x.Status == DownloadStatus.Downloading && x.Id < pauseLog.Id);

        logs.Where(x => x.Id > pauseLog.Id && x.Status == DownloadStatus.Downloading).ShouldBeEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLogOnlyCurrentLifecycleProgress_WhenHubSendIsBlocked(bool pauseAndResume)
    {
        // Arrange
        await SetupDatabase(84350, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = file.ToKey();
        var hubEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHub = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsServerDownloading(file.PlexServerId)).ReturnsAsync(true);
        var hub = Mock.Mock<IDownloadHubService>();
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    file.PlexServerId,
                    It.IsAny<long>(),
                    It.Is<IReadOnlyCollection<DownloadPatchDTO>>(patch =>
                        patch.Any(node => node.Id == file.Id && node.DataReceived == 500)
                    ),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(() =>
            {
                hubEntered.TrySetResult();
                return releaseHub.Task;
            })
            .Verifiable(Times.Once());
        var sut = Sut;
        await sut.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken);
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                LifecycleRevision = sut.GetLifecycleRevision(key.Id),
                DataTotal = 1_000,
                DataReceived = 500,
                Percentage = 50,
            }
        );

        // Act: run one flush and hold the hub send after progress has been persisted.
        var flush = (Task)
            typeof(DownloadTaskUpdateDispatcher)
                .GetMethod(
                    "FlushProgressAsync",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .Invoke(sut, [CancellationToken])!;
        try
        {
            await hubEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (pauseAndResume)
            {
                await sut.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);
                await sut.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken);
            }
        }
        finally
        {
            releaseHub.TrySetResult();
            await flush.WaitAsync(TimeSpan.FromSeconds(5));
        }

        // Assert: resuming does not make the old progress eligible for a new journey log.
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Downloading);
        var logs = await IDbContext.DownloadTaskMovieFileLogs.CountAsync(
            x => x.DownloadTaskFileId == file.Id && x.Message.StartsWith("[DownloadTaskProgress "),
            CancellationToken
        );
        logs.ShouldBe(pauseAndResume ? 0 : 1);
        hub.Verify();
    }

    [Test]
    public async Task ShouldKeepAcceptingProgress_WhenPauseIsCancelledBeforeGateAcquisition()
    {
        await SetupDatabase(84345, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var sut = Sut;
        var gates = (SemaphoreSlim[])
            typeof(DownloadTaskUpdateDispatcher)
                .GetField(
                    "_progressGates",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .GetValue(sut)!;
        var gate = gates[(int)((uint)key.Id.GetHashCode() % (uint)gates.Length)];
        await gate.WaitAsync(CancellationToken);
        using var cancellation = new CancellationTokenSource();
        try
        {
            var pause = sut.OnStatusChangedAsync(key, DownloadStatus.Paused, cancellation.Token);
            await cancellation.CancelAsync();
            await pause;
        }
        finally
        {
            gate.Release();
        }
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 25,
                DownloadSpeed = 10,
            }
        );
        var buffered =
            (ConcurrentDictionary<Guid, BufferedProgressUpdate>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_progressByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        buffered[key.Id].Progress!.DataReceived.ShouldBe(25);
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldNotBe(DownloadStatus.Paused);
    }

    [Test]
    public async Task ShouldRestoreProgressAdmission_WhenPauseCannotPersistBufferedProgress()
    {
        await SetupDatabase(84347, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        var failing = new Mock<IReaparrDbContext>(MockBehavior.Strict);
        failing.SetupGet(x => x.DownloadTaskMovieFile).Returns(IDbContext.DownloadTaskMovieFile);
        failing.Setup(x => x.Dispose());
        factory.Setup(x => x.CreateAsync()).ReturnsAsync(failing.Object);
        var sut = new DownloadTaskUpdateDispatcher(
            Mock.Container.Resolve<ILogger>(),
            factory.Object,
            Mock.Container.Resolve<IDownloadHubService>(),
            Mock.Container.Resolve<IServerDownloadCalendar>(),
            Mock.Container.Resolve<IDownloadTaskScheduler>(),
            Mock.Container.Resolve<ITelemetry>(),
            Mock.Container.Resolve<INotificationIntegration>()
        );
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 25,
                DownloadSpeed = 10,
            }
        );

        await sut.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 50,
                DownloadSpeed = 10,
            }
        );

        var buffered =
            (ConcurrentDictionary<Guid, BufferedProgressUpdate>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_progressByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        buffered[key.Id].Progress!.DataReceived.ShouldBe(50);
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldNotBe(DownloadStatus.Paused);
        factory.Verify(x => x.CreateAsync(), Times.Once());
    }

    [Test]
    public async Task ShouldLeaveEstimateAvailableToPause_WhenTimerWaitsForProgressGate()
    {
        await SetupDatabase(84346, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var sut = Sut;
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 25,
                DownloadSpeed = 10,
            }
        );
        var buffered =
            (ConcurrentDictionary<Guid, BufferedProgressUpdate>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_progressByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        var gates = (SemaphoreSlim[])
            typeof(DownloadTaskUpdateDispatcher)
                .GetField(
                    "_progressGates",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .GetValue(sut)!;
        var gate = gates[(int)((uint)key.Id.GetHashCode() % (uint)gates.Length)];
        var statuses =
            (ConcurrentDictionary<Guid, DownloadStatus>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_statusByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        await gate.WaitAsync(CancellationToken);
        var flush = (Task)
            typeof(DownloadTaskUpdateDispatcher)
                .GetMethod(
                    "FlushProgressAsync",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .Invoke(sut, [CancellationToken])!;
        try
        {
            flush.IsCompleted.ShouldBeFalse();
            buffered.ContainsKey(key.Id).ShouldBeTrue();
            buffered.TryRemove(key.Id, out _).ShouldBeTrue();
            statuses[key.Id] = DownloadStatus.Paused;
        }
        finally
        {
            gate.Release();
            await flush.WaitAsync(TimeSpan.FromSeconds(10));
        }
        var after = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);
        after.DataReceived.ShouldNotBe(25);
    }

    [Test]
    public async Task ShouldDrainLatestProgress_WhenPauseIsWaitingForDatabaseAccess()
    {
        await SetupDatabase(84328, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(movieFile.PlexServerId))
            .ReturnsAsync(true);
        var initialProgress = new DownloadTaskProgress
        {
            DataTotal = 1000,
            DataReceived = 500,
            Percentage = 50,
            DownloadSpeed = 10,
        };

        var delayedDbContextFactory = new Mock<IReaparrDbContextFactory>();
        var createDbContextTcs = new TaskCompletionSource<IReaparrDbContext>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        delayedDbContextFactory.Setup(x => x.CreateAsync()).Returns(createDbContextTcs.Task).Verifiable(Times.Once());

        var downloadHubService = new Mock<IDownloadHubService>();
        downloadHubService
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask);

        var sut = new DownloadTaskUpdateDispatcher(
            new LoggerConfiguration().CreateLogger(),
            delayedDbContextFactory.Object,
            downloadHubService.Object,
            Mock.Container.Resolve<IServerDownloadCalendar>(),
            Mock.Mock<IDownloadTaskScheduler>().Object,
            Mock.Mock<ITelemetry>().Object,
            Mock.Container.Resolve<INotificationIntegration>()
        );

        sut.OnProgressUpdated(movieFile.ToKey(), initialProgress);

        var pauseTask = sut.OnStatusChangedAsync(movieFile.ToKey(), DownloadStatus.Paused, CancellationToken);

        sut.OnProgressUpdated(
            movieFile.ToKey(),
            new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = 999,
                Percentage = 99,
                DownloadSpeed = 10,
            }
        );

        createDbContextTcs.SetResult(IDbContext);
        await pauseTask;

        await WaitUntilAsync(async () =>
        {
            var updatedMovieFile = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);
            return updatedMovieFile.DownloadStatus == DownloadStatus.Paused && updatedMovieFile.DataReceived == 999;
        });

        var updatedMovieFile = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);
        updatedMovieFile.DownloadStatus.ShouldBe(DownloadStatus.Paused);
        updatedMovieFile.DataReceived.ShouldBe(999);
    }

    [Test]
    [Arguments(DownloadStatus.Paused, 750, 75)]
    [Arguments(DownloadStatus.DownloadFinished, 1000, 100)]
    [Arguments(DownloadStatus.Error, 400, 40)]
    [Arguments(DownloadStatus.StorageError, 400, 40)]
    [Arguments(DownloadStatus.DownloadClientError, 400, 40)]
    [Arguments(DownloadStatus.ServerUnreachable, 400, 40)]
    [Arguments(DownloadStatus.AuthError, 400, 40)]
    [Arguments(DownloadStatus.PlexPassRequired, 400, 40)]
    [Arguments(DownloadStatus.SourceUnavailable, 400, 40)]
    [Arguments(DownloadStatus.IntegrityError, 400, 40)]
    [Arguments(DownloadStatus.Queued, 400, 40)]
    public async Task ShouldPersistBufferedProgressBeforeStatusChanges(
        DownloadStatus status,
        long received,
        int percentage
    )
    {
        // Arrange
        await SetupDatabase(84327, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var movieFile = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = movieFile.ToKey();
        movieFile.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        if (status is not (DownloadStatus.Paused or DownloadStatus.DownloadFinished))
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading)).ShouldBe(1);
        var notifications = Mock.Mock<INotificationIntegration>();
        if (
            status
            is DownloadStatus.AuthError
                or DownloadStatus.PlexPassRequired
                or DownloadStatus.SourceUnavailable
                or DownloadStatus.IntegrityError
        )
            notifications
                .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, status))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
        using var sut = Sut;
        sut.OnProgressUpdated(
            movieFile.ToKey(),
            new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = received,
                Percentage = percentage,
                DownloadSpeed = status == DownloadStatus.DownloadFinished ? 0 : 10,
                TimeRemaining = status == DownloadStatus.DownloadFinished ? 0 : 25,
            }
        );

        // Act
        var (committed, outcome) = await sut.TryChangeStatusAsync(key, status, CancellationToken);

        // Assert
        committed.ShouldBeTrue();
        outcome.IsSuccess.ShouldBeTrue();
        outcome.Errors.ShouldBeEmpty();
        var updatedMovieFile = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (updatedMovieFile.ToKey(), updatedMovieFile.DownloadStatus).ShouldBe((key, status));
        (updatedMovieFile.DataReceived, updatedMovieFile.DataTotal, updatedMovieFile.Percentage).ShouldBe(
            (received, 1000L, (decimal)percentage)
        );
        (updatedMovieFile.DownloadSpeed, updatedMovieFile.FileTransferSpeed, updatedMovieFile.TimeRemaining).ShouldBe(
            (0L, 0L, 0)
        );
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldIncreaseSequenceAcrossMixedStatusAndProgressPatches()
    {
        // Arrange
        await SetupDatabase(84326, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(movieFile.PlexServerId))
            .ReturnsAsync(true);

        var sequences = new ConcurrentBag<long>();
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, sequence, _, _, _) => sequences.Add(sequence)
            )
            .Returns(Task.CompletedTask);

        var sut = Sut;
        await sut.StartAsync(CancellationToken.None);

        await sut.OnStatusChangedAsync(movieFile.ToKey(), DownloadStatus.Downloading, CancellationToken);
        sut.OnProgressUpdated(
            movieFile.ToKey(),
            new DownloadTaskProgress
            {
                LifecycleRevision = sut.GetLifecycleRevision(movieFile.Id),
                DataTotal = 2000,
                DataReceived = 1200,
                Percentage = 60,
                DownloadSpeed = 100,
            }
        );

        // Act
        await WaitForPatchCount(sequences, 2);
        await sut.StopAsync(CancellationToken.None);

        // Assert
        sequences.Count.ShouldBeGreaterThanOrEqualTo(2);
        var orderedSequences = sequences.OrderBy(x => x).ToList();
        orderedSequences.Distinct().Count().ShouldBe(orderedSequences.Count);
        for (var i = 1; i < orderedSequences.Count; i++)
            orderedSequences[i].ShouldBeGreaterThan(orderedSequences[i - 1]);
    }

    [Test]
    public async Task ShouldRequeueClaimedProgress_WhenBufferedFlushFailsAfterNewerUpdateArrives()
    {
        // Arrange
        await SetupDatabase(84348, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = movieFile.ToKey();
        var queryFailure = new InvalidOperationException("simulated flush failure");
        var failingContext = new Mock<IReaparrDbContext>(MockBehavior.Strict);
        failingContext.SetupGet(x => x.DownloadTaskMovieFile).Throws(queryFailure);
        failingContext.Setup(x => x.Dispose());
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory.Setup(x => x.CreateAsync()).ReturnsAsync(failingContext.Object).Verifiable(Times.Once());
        var sut = new DownloadTaskUpdateDispatcher(
            Mock.Container.Resolve<ILogger>(),
            factory.Object,
            Mock.Container.Resolve<IDownloadHubService>(),
            Mock.Container.Resolve<IServerDownloadCalendar>(),
            Mock.Container.Resolve<IDownloadTaskScheduler>(),
            Mock.Container.Resolve<ITelemetry>(),
            Mock.Container.Resolve<INotificationIntegration>()
        );
        var gates = (SemaphoreSlim[])
            typeof(DownloadTaskUpdateDispatcher)
                .GetField(
                    "_progressGates",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .GetValue(sut)!;
        var gate = gates[(int)((uint)key.Id.GetHashCode() % (uint)gates.Length)];
        await gate.WaitAsync(CancellationToken);
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 25,
                Percentage = 25,
                DownloadSpeed = 10,
            }
        );

        // Act
        var flush = (Task)
            typeof(DownloadTaskUpdateDispatcher)
                .GetMethod(
                    "FlushProgressAsync",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .Invoke(sut, [CancellationToken])!;
        try
        {
            flush.IsCompleted.ShouldBeFalse();
            sut.OnProgressUpdated(
                key,
                new DownloadTaskProgress
                {
                    DataTotal = 100,
                    DataReceived = 50,
                    Percentage = 50,
                    DownloadSpeed = 10,
                }
            );
        }
        finally
        {
            gate.Release();
            await flush.WaitAsync(TimeSpan.FromSeconds(10));
        }

        // Assert
        var buffered =
            (ConcurrentDictionary<Guid, BufferedProgressUpdate>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_progressByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        buffered[key.Id].Progress!.DataReceived.ShouldBe(50);
        factory.Verify();
    }

    [Test]
    public async Task ShouldRetryBufferedProgress_WhenFirstPatchSendFails()
    {
        await SetupDatabase(84325, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);

        var attempts = 0;
        var capturedPatches = new List<IReadOnlyCollection<DownloadPatchDTO>>();
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, _, _) =>
                {
                    attempts++;
                    if (attempts == 1)
                        throw new InvalidOperationException("simulated send failure");

                    capturedPatches.Add(upserts);
                }
            )
            .Returns(Task.CompletedTask);

        var sut = Sut;
        sut.OnProgressUpdated(
            movieFile.ToKey(),
            new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = 500,
                Percentage = 50,
                DownloadSpeed = 10,
            }
        );

        await sut.StartAsync(CancellationToken.None);
        await WaitForPatchCount(capturedPatches, 1);
        await sut.StopAsync(CancellationToken.None);

        attempts.ShouldBeGreaterThanOrEqualTo(2);
        capturedPatches.ShouldNotBeEmpty();
    }

    [Test]
    public async Task ShouldIncreasePatchSequence_WhenMultiplePatchesAreDispatchedForSameServer()
    {
        await SetupDatabase(84323, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(movieFile.PlexServerId))
            .ReturnsAsync(true);

        var sequences = new ConcurrentBag<long>();
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, sequence, _, _, _) => sequences.Add(sequence)
            )
            .Returns(Task.CompletedTask);

        var sut = Sut;
        await sut.StartAsync(CancellationToken.None);

        await sut.OnStatusChangedAsync(movieFile.ToKey(), DownloadStatus.Downloading, CancellationToken);
        await sut.OnStatusChangedAsync(movieFile.ToKey(), DownloadStatus.Paused, CancellationToken);

        await WaitForPatchCount(sequences, 2);
        await sut.StopAsync(CancellationToken.None);

        var orderedSequences = sequences.OrderBy(x => x).ToList();
        orderedSequences.Count.ShouldBeGreaterThanOrEqualTo(2);
        orderedSequences[1].ShouldBeGreaterThan(orderedSequences[0]);
    }

    [Test]
    public async Task ShouldPublishLatestProgressForBothRootsInOnePatch_OnTheOneSecondTick()
    {
        // Arrange
        await SetupDatabase(84346, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        var files = await IDbContext.DownloadTaskMovieFile.ToListAsync(CancellationToken);
        var serverId = files.Select(file => file.PlexServerId).Distinct().Single();
        var expectedIds = files.SelectMany(file => new[] { file.Id, file.ParentId }).Order().ToArray();
        expectedIds.Length.ShouldBe(4);
        var published = new TaskCompletionSource<(IReadOnlyCollection<DownloadPatchDTO> Patch, TimeSpan Elapsed)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var stopwatch = new Stopwatch();
        var hub = Mock.Mock<IDownloadHubService>();
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    serverId,
                    1,
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    null,
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, _, _) => published.TrySetResult((upserts, stopwatch.Elapsed))
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        using var sut = Sut;

        // Act
        foreach (var file in files)
        {
            var progress = new DownloadTaskProgress
            {
                DataReceived = 250,
                DataTotal = 1000,
                Percentage = 25,
            };
            sut.OnProgressUpdated(file.ToKey(), progress);
            sut.OnProgressUpdated(
                file.ToKey(),
                new DownloadTaskProgress
                {
                    DataReceived = 500,
                    DataTotal = 1000,
                    Percentage = 50,
                }
            );
        }
        stopwatch.Start();
        await sut.StartAsync(CancellationToken);
        (IReadOnlyCollection<DownloadPatchDTO> Patch, TimeSpan Elapsed) publication;
        try
        {
            publication = await published.Task.WaitAsync(TimeSpan.FromSeconds(4), CancellationToken);
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }

        // Assert
        publication.Elapsed.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(950));
        publication.Patch.Select(node => node.Id).Order().ToArray().ShouldBe(expectedIds);
        foreach (var file in files)
            publication.Patch.Single(node => node.Id == file.Id).DataReceived.ShouldBe(500);
        hub.Verify(
            x =>
                x.SendDownloadPatchAsync(
                    serverId,
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    null,
                    It.IsAny<CancellationToken>()
                ),
            Times.Once()
        );
        hub.Verify();
    }
}
