using System.Collections.Concurrent;

namespace Reaparr.Application.UnitTests;

public class DownloadTaskUpdateDispatcherCommonUnitTests : BaseUnitTest<DownloadTaskUpdateDispatcher>
{
    private async Task WaitUntilAsync(Func<Task<bool>> predicate, int timeoutMs = 5_000, int pollIntervalMs = 100)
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
    public async Task ShouldReleaseDeletedNodeTracking_WhenRootDeletionCascadesAndLateProgressArrives()
    {
        // Arrange
        await SetupDatabase(84342, config => config.MovieDownloadTasksCount = 2);
        var dbContext = IDbContext;
        var roots = await dbContext.DownloadTaskMovie.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = await dbContext.DownloadTaskMovieFile.FirstAsync(
            x => x.ParentId == roots[0].Id,
            CancellationToken
        );
        var control = await dbContext.DownloadTaskMovieFile.FirstAsync(
            x => x.ParentId == roots[1].Id,
            CancellationToken
        );
        var progress = new DownloadTaskProgress
        {
            DataTotal = 100,
            DataReceived = 25,
            Percentage = 25,
        };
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
            .Returns(Task.CompletedTask)
            .Verifiable(Times.AtLeastOnce());
        var sut = Sut;
        foreach (var file in new[] { target, control })
        {
            var (committed, outcome) = await sut.PersistProgressAsync(file.ToKey(), progress);
            committed.ShouldBeTrue();
            outcome.IsSuccess.ShouldBeTrue();
            outcome.Errors.ShouldBeEmpty();
        }

        // Act
        await dbContext.DownloadTaskMovie.Where(x => x.Id == roots[0].Id).ExecuteDeleteAsync(CancellationToken);
        await sut.OnStatusChangedAsync(roots[0].ToKey(), DownloadStatus.Deleted, CancellationToken);
        var retainedAfterDeletion = (System.Collections.IDictionary)
            typeof(DownloadTaskUpdateDispatcher)
                .GetField(
                    "_finalizedProgressNodes",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .GetValue(sut)!;
        retainedAfterDeletion.Contains(target.Id).ShouldBeFalse();
        sut.OnProgressUpdated(target.ToKey(), progress);
        var (applied, lateResult) = await sut.PersistProgressAsync(target.ToKey(), progress);

        // Assert
        applied.ShouldBeFalse();
        lateResult.IsSuccess.ShouldBeTrue();
        lateResult.Errors.Count.ShouldBe(0);
        (await dbContext.DownloadTaskMovieFile.AnyAsync(x => x.Id == target.Id, CancellationToken)).ShouldBeFalse();
        var remaining = await dbContext.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (remaining.Id, remaining.ParentId, remaining.DataReceived, remaining.DataTotal).ShouldBe(
            (control.Id, roots[1].Id, 25L, 100L)
        );
        Mock.Mock<IDownloadHubService>()
            .Verify(
                x =>
                    x.SendDownloadPatchAsync(
                        target.PlexServerId,
                        3,
                        It.Is<IReadOnlyCollection<DownloadPatchDTO>>(p => p.Count == 0),
                        It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { roots[0].Id })),
                        CancellationToken
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadHubService>()
            .Verify(
                x =>
                    x.SendDownloadPatchAsync(
                        It.IsAny<int>(),
                        It.IsAny<long>(),
                        It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                        It.IsAny<IReadOnlyCollection<Guid>?>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Exactly(3)
            );
        foreach (
            var name in new[]
            {
                "_progressByNodeId",
                "_scopeByNodeId",
                "_statusByNodeId",
                "_finalizedProgressNodes",
                "_lastProgressLogByNodeId",
            }
        )
        {
            var state = (System.Collections.IDictionary)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(sut)!;
            state.Contains(target.Id).ShouldBeFalse(name);
            state.Contains(roots[0].Id).ShouldBeFalse(name);
        }
        var finalized =
            (ConcurrentDictionary<Guid, byte>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_finalizedProgressNodes",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        finalized.Keys.ShouldBe([control.Id]);
        Mock.Mock<IDownloadHubService>().Verify();
    }

    [Test]
    public async Task ShouldPublishDeletionAndRetryRetirement_WhenCleanupDatabaseReadFails()
    {
        await SetupDatabase(84344, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var key = (await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        await dbContext.DownloadTaskMovieFile.Where(x => x.Id == key.Id).ExecuteDeleteAsync(CancellationToken);
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        var attempts = new int[1];
        factory
            .Setup(x => x.CreateAsync())
            .Returns(() =>
            {
                if (Interlocked.Increment(ref attempts[0]) == 1)
                    throw new InvalidOperationException("cleanup unavailable");
                return Mock.Container.Resolve<IReaparrDbContextFactory>().CreateAsync();
            });
        var hub = new Mock<IDownloadHubService>(MockBehavior.Strict);
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    key.PlexServerId,
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.Contains(key.Id)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var sut = new DownloadTaskUpdateDispatcher(
            Mock.Container.Resolve<ILogger>(),
            factory.Object,
            hub.Object,
            Mock.Container.Resolve<IServerDownloadCalendar>(),
            Mock.Container.Resolve<IDownloadTaskScheduler>(),
            Mock.Container.Resolve<ITelemetry>(),
            Mock.Container.Resolve<INotificationIntegration>()
        );
        var statuses =
            (ConcurrentDictionary<Guid, DownloadStatus>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_statusByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        statuses[key.Id] = DownloadStatus.Downloading;

        await sut.OnStatusChangedAsync(key, DownloadStatus.Deleted, CancellationToken);

        hub.Verify();
        statuses.ContainsKey(key.Id).ShouldBeTrue();
        await sut.StartAsync(CancellationToken);
        try
        {
            await WaitUntilAsync(() => Task.FromResult(!statuses.ContainsKey(key.Id)));
            Volatile.Read(ref attempts[0]).ShouldBeGreaterThanOrEqualTo(2);
            hub.Verify();
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await sut.StopAsync(stop.Token);
            sut.Dispose();
        }
    }

    [Test]
    public async Task ShouldWaitForInFlightProgressBeforeRetiringState_WhenDownloadIsDeleted()
    {
        // Arrange
        await SetupDatabase(84343, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var key = (await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    key.PlexServerId,
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                async (_, _, _, deleted, _) =>
                {
                    if (deleted is null)
                    {
                        entered.TrySetResult();
                        await release.Task;
                    }
                }
            )
            .Verifiable(Times.Exactly(2));
        var sut = Sut;

        // Act
        var persistence = sut.PersistProgressAsync(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 25,
                Percentage = 25,
            }
        );
        Task? deletion = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await dbContext.DownloadTaskMovieFile.Where(x => x.Id == key.Id).ExecuteDeleteAsync(CancellationToken);
            deletion = sut.OnStatusChangedAsync(key, DownloadStatus.Deleted, CancellationToken);
            var gates = (SemaphoreSlim[])
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_progressGates",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
            var gate = gates[(int)((uint)key.Id.GetHashCode() % (uint)gates.Length)];
            var asyncHead = typeof(SemaphoreSlim).GetField(
                "m_asyncHead",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
            )!;
            await WaitUntilAsync(() => Task.FromResult(asyncHead.GetValue(gate) is not null));
            var scopes = (System.Collections.IDictionary)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_scopeByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
            scopes.Contains(key.Id).ShouldBeTrue();
            release.TrySetResult();
            var (committed, result) = await persistence.WaitAsync(TimeSpan.FromSeconds(10));
            await deletion.WaitAsync(TimeSpan.FromSeconds(10));

            committed.ShouldBeTrue();
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            scopes.Contains(key.Id).ShouldBeFalse();
        }
        finally
        {
            release.TrySetResult();
            await persistence.WaitAsync(TimeSpan.FromSeconds(10));
            if (deletion is not null)
                await deletion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Mock.Mock<IDownloadHubService>().Verify();
    }

    [Test]
    public async Task ShouldNotSendPatch_WhenProgressIsUpdatedForUnknownKey()
    {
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
        sut.OnProgressUpdated(
            new DownloadTaskKey
            {
                Id = Guid.NewGuid(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Type = DownloadTaskType.EpisodeData,
            },
            new DownloadTaskProgress
            {
                DataTotal = 10,
                DataReceived = 5,
                Percentage = 50,
                DownloadSpeed = 1,
            }
        );

        await sut.StartAsync(CancellationToken.None);
        await Task.Delay(1500, CancellationToken);
        await sut.StopAsync(CancellationToken.None);

        capturedPatches.ShouldBeEmpty();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldDiscardOldOffsetsAndAcceptFreshTicks_WhenResetRacesAFlush(bool resetFirst)
    {
        await SetupDatabase(84351, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var old = new DirectDownloadSnapshot
        {
            SaveProgress = 75,
            Status = 1,
            Urls = [],
            TotalFileSize = 100,
            FileName = file.DownloadFilePath.RemoveReapTempSuffix(),
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            Chunks = [],
            IsSupportDownloadInRange = true,
        };
        var estimate = new DownloadTaskProgress
        {
            DataTotal = 100,
            DataReceived = 75,
            Percentage = 75,
        };
        await db.UpdateDownloadProgress(key, estimate, old, CancellationToken);
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    key.PlexServerId,
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask);
        var sut = Sut;
        sut.OnProgressUpdated(key, estimate, old);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var gates = (SemaphoreSlim[])
            typeof(DownloadTaskUpdateDispatcher).GetField("_progressGates", flags)!.GetValue(sut)!;
        var gate = gates[(int)((uint)key.Id.GetHashCode() % (uint)gates.Length)];
        Task Flush() =>
            (Task)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetMethod("FlushProgressAsync", flags)!
                    .Invoke(sut, [CancellationToken])!;

        await gate.WaitAsync(CancellationToken);
        Task<Result> reset;
        Task<(bool Committed, Result Outcome)> lateCompletion;
        Task flush;
        try
        {
            var first = resetFirst ? sut.ResetProgressAsync(key, 0L, 100, CancellationToken) : null;
            flush = Flush();
            reset = first ?? sut.ResetProgressAsync(key, 0L, 100, CancellationToken);
            lateCompletion = sut.PersistProgressAsync(key, estimate, old, CancellationToken);
            lateCompletion.IsCompleted.ShouldBeFalse();
            flush.IsCompleted.ShouldBeFalse();
            reset.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            gate.Release();
        }
        await Task.WhenAll(reset, flush, lateCompletion).WaitAsync(TimeSpan.FromSeconds(10));
        var (committed, outcome) = await lateCompletion;
        committed.ShouldBeFalse();
        outcome.IsSuccess.ShouldBeTrue();
        outcome.Errors.ShouldBeEmpty();
        (await reset).IsSuccess.ShouldBeTrue();
        (await reset).Errors.Count.ShouldBe(0);
        await Flush();
        var cleared = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (cleared.DataTotal, cleared.DataReceived, cleared.Percentage).ShouldBe((100L, 0L, 0m));
        cleared.DirectDownloadSnapshot.ShouldBeNull();

        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                LifecycleRevision = 1,
                DataTotal = 100,
                DataReceived = 3,
                Percentage = 3,
            },
            old with
            {
                SaveProgress = 3,
            }
        );
        sut.OnProgressUpdated(key, estimate, old);
        await Flush();
        var fresh = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        fresh.DataReceived.ShouldBe(3);
        fresh.DirectDownloadSnapshot.ShouldNotBeNull().SaveProgress.ShouldBe(3);
    }

    [Test]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.Restarting)]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.Moving)]
    [Arguments(DownloadStatus.MoveFinished)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldRejectBufferedAndFinalProgress_WhenPersistedStateHasAdvanced(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(84354, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = files[0];
        var control = files[1];
        target.DownloadStatus = control.DownloadStatus = DownloadStatus.Downloading;
        target.DataTotal = control.DataTotal = 1000;
        target.DataReceived = status == DownloadStatus.AutoPaused ? 250 : 1000;
        target.Percentage = target.DataReceived / 10m;
        await db.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        var estimate = new DownloadTaskProgress
        {
            DataTotal = 2000,
            DataReceived = 500,
            Percentage = 25,
            DownloadSpeed = 40,
            TimeRemaining = 38,
        };
        var staleSnapshot = new DirectDownloadSnapshot
        {
            SaveProgress = 25,
            Status = 2,
            Urls = ["/old"],
            TotalFileSize = 2000,
            FileName = target.FileName,
            DownloadingFileExtension = ".reaptemp",
            Chunks = [],
            IsSupportDownloadInRange = true,
        };
        var published = new TaskCompletionSource<IReadOnlyCollection<DownloadPatchDTO>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var hub = Mock.Mock<IDownloadHubService>();
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    control.PlexServerId,
                    1,
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    null,
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, patches, _, _) => published.TrySetResult(patches)
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        using var sut = Sut;
        sut.OnProgressUpdated(key, estimate, staleSnapshot);
        var reset = status is DownloadStatus.Stopped or DownloadStatus.Restarting;
        if (reset)
            (await db.ResetDownloadTaskProgress(key, status, CancellationToken)).IsSuccess.ShouldBeTrue();
        else
            (await db.SetDownloadStatus(key, status)).ShouldBe(1);
        sut.OnProgressUpdated(control.ToKey(), estimate);

        // Act — a sibling in the same batch makes the flush observable even if the stale write is ignored.
        await sut.StartAsync(CancellationToken);
        IReadOnlyCollection<DownloadPatchDTO> batch;
        try
        {
            batch = await published.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
        var (committed, late) = await sut.PersistProgressAsync(
            key,
            estimate with
            {
                DataReceived = 2000,
                Percentage = 100,
            },
            staleSnapshot,
            CancellationToken
        );

        var revision = sut.GetLifecycleRevision(key.Id);
        var replacement = await sut.ResetProgressAsync(key, revision, 2000, CancellationToken);

        // Assert
        committed.ShouldBeFalse();
        late.IsSuccess.ShouldBeTrue();
        late.Errors.Count.ShouldBe(0);
        replacement.IsFailed.ShouldBeTrue();
        replacement.IsCancelled.ShouldBeTrue();
        replacement.HasError<DownloadSupersededError>().ShouldBeTrue();
        replacement.Errors.Count.ShouldBe(1);
        sut.GetLifecycleRevision(key.Id).ShouldBe(revision);
        batch.Select(x => x.Id).Order().ShouldBe(new[] { control.ParentId, control.Id }.Order());
        batch.Single(x => x.Id == control.Id).DataReceived.ShouldBe(500);
        var after = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(x => x.Id == key.Id, CancellationToken);
        (
            after.DownloadStatus,
            after.DataReceived,
            after.DataTotal,
            after.Percentage,
            after.DownloadSpeed,
            after.TimeRemaining
        ).ShouldBe((status, reset ? 0L : target.DataReceived, 1000L, reset ? 0m : target.Percentage, 0L, 0));
        after.DirectDownloadSnapshot.ShouldBeNull();
        (
            await db.DownloadTaskMovieFileLogs.AnyAsync(x => x.DownloadTaskFileId == target.Id, CancellationToken)
        ).ShouldBeFalse();
        hub.Verify();
        hub.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRetireDeletedFileWithoutAuthorizingReplacement_WhenResetLosesItsRow()
    {
        // Arrange
        await SetupDatabase(84411, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        using var dispatcher = Sut;
        var initial = await dispatcher.ResetProgressAsync(key, 0L, 1000, CancellationToken);
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.Count.ShouldBe(0);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(1L);
        (await db.DownloadTaskMovieFile.Where(x => x.Id == key.Id).ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);

        // Act
        var result = await dispatcher.ResetProgressAsync(key, 1L, 2000, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(0L);
        (await db.GetDownloadStatusAsync(key)).ShouldBeNull();
        Mock.Mock<IDownloadHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.Restarting)]
    [Arguments(DownloadStatus.Downloading)]
    public async Task ShouldAcceptFreshProgress_WhenTerminalWriteIsRejectedOrCancelled(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(84410, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var reset = await db.ResetDownloadTaskProgress(key, status, CancellationToken);
        reset.IsSuccess.ShouldBeTrue();
        reset.Errors.ShouldBeEmpty();
        var terminal = new DownloadTaskProgress
        {
            DataTotal = 1000,
            DataReceived = 1000,
            Percentage = 100,
        };
        using var dispatcher = Sut;

        // Act
        if (status == DownloadStatus.Downloading)
        {
            await Should.ThrowAsync<OperationCanceledException>(() =>
                dispatcher.PersistProgressAsync(key, terminal, cancellationToken: new CancellationToken(true))
            );
        }
        else
        {
            var (committed, rejected) = await dispatcher.PersistProgressAsync(
                key,
                terminal,
                cancellationToken: CancellationToken
            );
            committed.ShouldBeFalse();
            rejected.IsSuccess.ShouldBeTrue();
            rejected.Errors.ShouldBeEmpty();
            var stopped = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
            (stopped.DownloadStatus, stopped.DataReceived, stopped.Percentage).ShouldBe((status, 0L, 0m));
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading)).ShouldBe(1);
        }
        dispatcher.OnProgressUpdated(key, terminal with { DataReceived = 370, Percentage = 37 });
        await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);

        // Assert — pausing flushes only the new attempt's bytes.
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
        (saved.Id, saved.DownloadStatus, saved.DataTotal, saved.DataReceived, saved.Percentage).ShouldBe(
            (file.Id, DownloadStatus.Paused, 1000L, 370L, 37m)
        );
        Mock.Mock<IDownloadHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepPendingAndFreshProgress_WhenTerminalPersistenceThrows(bool freshTick)
    {
        // Arrange
        await SetupDatabase(84412, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (file.DownloadStatus, file.DataReceived).ShouldBe((DownloadStatus.Queued, 0L));
        var estimate = new DownloadTaskProgress
        {
            DataTotal = 100,
            DataReceived = 25,
            Percentage = 25,
        };
        var failure = new IOException("Database unavailable");
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory.SetupSequence(x => x.CreateAsync()).ThrowsAsync(failure).ReturnsAsync(IDbContext);
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>(
            new NamedParameter("dbContextFactory", factory.Object)
        );
        dispatcher.OnProgressUpdated(key, estimate);

        // Act
        var (committed, outcome) = await dispatcher.PersistProgressAsync(
            key,
            estimate with
            {
                DataReceived = 100,
                Percentage = 100,
            },
            cancellationToken: CancellationToken
        );
        if (freshTick)
            dispatcher.OnProgressUpdated(key, estimate with { DataReceived = 40, Percentage = 40 });
        var (paused, pause) = await dispatcher.TryChangeStatusAsync(key, DownloadStatus.Paused, CancellationToken);

        // Assert
        committed.ShouldBeFalse();
        outcome.IsFailed.ShouldBeTrue();
        outcome.IsCancelled.ShouldBeFalse();
        outcome.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        paused.ShouldBeTrue();
        pause.IsSuccess.ShouldBeTrue();
        pause.Errors.ShouldBeEmpty();
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DownloadStatus, saved.DataTotal, saved.DataReceived, saved.Percentage).ShouldBe(
            (key, DownloadStatus.Paused, 100L, freshTick ? 40L : 25L, freshTick ? 40m : 25m)
        );
        factory.Verify(x => x.CreateAsync(), Times.Exactly(2));
        Mock.Mock<IDownloadHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPersistTerminalProgressAfterBufferedEstimate_WhenFinalProgressArrives()
    {
        // Arrange
        await SetupDatabase(84332, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = downloadTask.ToKey();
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
            .Returns(Task.CompletedTask)
            .Verifiable(Times.AtLeastOnce());

        var finalProgress = new DownloadTaskProgress
        {
            DataTotal = 4_321,
            DataReceived = 4_321,
            Percentage = 100m,
            DownloadSpeed = 0,
            TimeRemaining = 0,
        };
        var sut = Sut;
        await sut.StartAsync(CancellationToken.None);
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 999,
                DataReceived = 500,
                Percentage = 50m,
                DownloadSpeed = 100,
                TimeRemaining = 12,
            }
        );

        // Act
        var (committed, result) = await sut.PersistProgressAsync(
            key,
            finalProgress,
            cancellationToken: CancellationToken.None
        );
        committed.ShouldBeTrue();
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 111,
                DataReceived = 100,
                Percentage = 1m,
                DownloadSpeed = 2,
                TimeRemaining = 30,
            }
        );
        await sut.StopAsync(CancellationToken.None);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var persisted = await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken);
        persisted.ShouldNotBeNull();
        persisted.DataTotal.ShouldBe(4_321);
        persisted.DataReceived.ShouldBe(4_321);
        persisted.Percentage.ShouldBe(100m);
        persisted.DownloadSpeed.ShouldBe(0);
        persisted.TimeRemaining.ShouldBe(0);
        capturedPatches
            .SelectMany(x => x)
            .ShouldContain(x =>
                x.Id == key.Id && x.DataTotal == 4_321 && x.DataReceived == 4_321 && x.Percentage == 100m
            );
        Mock.Mock<IDownloadHubService>().Verify();
    }

    [Test]
    public async Task ShouldPublishTransferProgressAfterTerminalProgress_WhenLateDownloadEstimateArrives()
    {
        // Arrange
        await SetupDatabase(84333, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = downloadTask.ToKey();
        var capturedPatches = new ConcurrentQueue<IReadOnlyCollection<DownloadPatchDTO>>();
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
                (_, _, upserts, _, _) => capturedPatches.Enqueue(upserts)
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.AtLeastOnce());

        var sut = Sut;
        await sut.StartAsync(CancellationToken.None);
        var finalProgress = new DownloadTaskProgress
        {
            DataTotal = 4_321,
            DataReceived = 4_321,
            Percentage = 100m,
            DownloadSpeed = 0,
            TimeRemaining = 0,
        };

        // Act
        var (committed, result) = await sut.PersistProgressAsync(
            key,
            finalProgress,
            cancellationToken: CancellationToken.None
        );
        committed.ShouldBeTrue();
        sut.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 999,
                DataReceived = 500,
                Percentage = 50m,
                DownloadSpeed = 100,
                TimeRemaining = 12,
            }
        );
        var patchCountBeforeTransfer = capturedPatches.Count;
        sut.NotifyFileTransferProgress(key);
        await WaitUntilAsync(() =>
            Task.FromResult(
                capturedPatches
                    .Skip(patchCountBeforeTransfer)
                    .Any(batch =>
                        batch.Any(x =>
                            x.Id == key.Id && x.DataTotal == 4_321 && x.DataReceived == 4_321 && x.Percentage == 100m
                        )
                    )
            )
        );
        await sut.StopAsync(CancellationToken.None);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var persisted = await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken);
        persisted.ShouldNotBeNull();
        persisted.DataTotal.ShouldBe(4_321);
        persisted.DataReceived.ShouldBe(4_321);
        persisted.Percentage.ShouldBe(100m);
        capturedPatches
            .SelectMany(x => x)
            .ShouldContain(x =>
                x.Id == key.Id && x.DataTotal == 4_321 && x.DataReceived == 4_321 && x.Percentage == 100m
            );
        Mock.Mock<IDownloadHubService>().Verify();
    }

    [Test]
    public async Task ShouldReadCommittedProgressWhilePatchSendIsBlocked()
    {
        // Arrange
        await SetupDatabase(84334, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = movieFile.ToKey();
        var patchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
                (_, _, _, _, _) => patchEntered.TrySetResult()
            )
            .Returns(() => releasePatch.Task)
            .Verifiable(Times.Once());

        var progress = new DownloadTaskProgress
        {
            DataTotal = 4_321,
            DataReceived = 1_234,
            Percentage = 28.6m,
            DownloadSpeed = 456,
            TimeRemaining = 19,
        };
        var sut = Sut;

        // Act
        var persistTask = sut.PersistProgressAsync(key, progress, cancellationToken: CancellationToken.None);
        Task<DownloadSnapshotDTO>? snapshotTask = null;
        try
        {
            await patchEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            snapshotTask = sut.GetSnapshotAsync(CancellationToken.None);
            var snapshot = await snapshotTask.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken);
            releasePatch.TrySetResult();
            var (committed, persistResult) = await persistTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

            // Assert
            committed.ShouldBeTrue();
            persistResult.IsSuccess.ShouldBeTrue();
            persistResult.Errors.Count.ShouldBe(0);
            snapshot.PatchSequenceByServer.ShouldBe(new Dictionary<int, long> { [key.PlexServerId] = 1 });
            snapshot.Downloads.Select(x => x.Id).ShouldBe([key.PlexServerId]);
            var root = snapshot.Downloads.Single().Downloads.Single();
            root.Children.Select(x => x.Id).ShouldBe([key.Id]);
            var child = root.Children.Single();
            child.DataTotal.ShouldBe(progress.DataTotal);
            child.DataReceived.ShouldBe(progress.DataReceived);
            // The tree mapper derives file percentage from DataReceived/DataTotal.
            child.Percentage.ShouldBe(28.56m);
            child.DownloadSpeed.ShouldBe(progress.DownloadSpeed);
            child.TimeRemaining.ShouldBe(progress.TimeRemaining);
            Mock.Mock<IDownloadHubService>().Verify();
        }
        finally
        {
            releasePatch.TrySetResult();
            await persistTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            if (snapshotTask is not null)
                await snapshotTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPublishDeletedIds_WhenParentLoadingFails(bool failCreatingContext)
    {
        // Arrange
        await SetupDatabase(84358, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var movie = await db.DownloadTaskMovie.Include(x => x.Children).SingleAsync(CancellationToken);
        var deleted = movie.Children.Single().ToKey();
        (await db.DownloadTaskMovieFile.Where(x => x.Id == deleted.Id).ExecuteDeleteAsync(CancellationToken)).ShouldBe(
            1
        );
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        var context = new Mock<IReaparrDbContext>(MockBehavior.Strict);
        var failure = new InvalidOperationException("Parent lookup unavailable");
        if (failCreatingContext)
            factory.Setup(x => x.CreateAsync()).ThrowsAsync(failure).Verifiable(Times.Once());
        else
        {
            context.SetupGet(x => x.DownloadTaskMovie).Throws(failure).Verifiable(Times.Once());
            context.Setup(x => x.Dispose()).Verifiable(Times.Once());
            factory.Setup(x => x.CreateAsync()).ReturnsAsync(context.Object).Verifiable(Times.Once());
        }
        SetupDependencies(builder =>
            builder.RegisterInstance(factory.Object).As<IReaparrDbContextFactory>().SingleInstance()
        );
        var hub = Mock.Mock<IDownloadHubService>();
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    movie.PlexServerId,
                    1,
                    It.Is<IReadOnlyCollection<DownloadPatchDTO>>(rows => rows.Count == 0),
                    It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.SequenceEqual(new[] { deleted.Id })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.OnTasksDeletedAsync([deleted], [movie.ToKey()], CancellationToken);

        // Assert
        factory.Verify();
        context.Verify();
        hub.Verify();
        hub.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPublishSurvivingAncestorTotalsWithDeletedBranch_WhenRemovingOneEpisode(bool clear)
    {
        await SetupDatabase(84357, config =>
        {
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var show = await db.DownloadTaskTvShow.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        var season = show.Children.Single();
        var episodes = season.Children.OrderBy(x => x.Id).ToArray();
        var completed = episodes[0].Children.Single();
        var queued = episodes[1].Children.Single();
        episodes[0].DownloadStatus = completed.DownloadStatus = DownloadStatus.Completed;
        completed.DataTotal = completed.DataReceived = 100;
        queued.DataTotal = 300;
        await db.SaveChangesAsync(CancellationToken);
        var sut = Sut;
        var hub = Mock.Mock<IDownloadHubService>();
        DownloadPatchDTO[] updated = [];
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    show.PlexServerId,
                    1,
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.Is<IReadOnlyCollection<Guid>?>(ids =>
                        ids != null && ids.SequenceEqual(new[] { episodes[0].Id })
                    ),
                    CancellationToken
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, patches, _, _) => updated = patches.ToArray()
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        if (clear)
        {
            var result = await new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(db, sut).ExecuteAsync(
                new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([episodes[0].ToKey()]),
                CancellationToken
            );
            (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, 1));
        }
        else
        {
            var result = await new DeleteDownloadTasksByKeyCommandHandler(db, sut).ExecuteAsync(
                new DeleteDownloadTasksByKeyCommand([episodes[0].ToKey()]),
                CancellationToken
            );
            (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        }

        hub.Verify();
        hub.VerifyNoOtherCalls();
        updated.Select(x => x.Id).Order().ShouldBe(new[] { show.Id, season.Id }.Order());
        updated.ShouldAllBe(x =>
            x.Status == DownloadStatus.Queued && x.DataTotal == 300 && x.DataReceived == 0 && x.Percentage == 0
        );
        updated.Single(x => x.Id == season.Id).ParentId.ShouldBe(show.Id);
        using var after = IDbContext;
        var retained = await after.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        (retained.Id, retained.ParentId, retained.DataTotal, retained.DownloadStatus).ShouldBe(
            (queued.Id, episodes[1].Id, 300L, DownloadStatus.Queued)
        );
    }

    [Test]
    public async Task ShouldSupersedePendingAncestorTotals_WhenAnotherServerDelaysDeliveryDuringClear()
    {
        // Arrange
        await SetupDatabase(84356, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = config.PlexTvShowLibraryCount = 1;
            config.MovieDownloadTasksCount = config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var libraries = await db.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        var first = libraries.First(x => x.Type == PlexMediaType.Movie);
        var second = libraries.Single(x => x.Type == PlexMediaType.TvShow && x.PlexServerId != first.PlexServerId);
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var show = await db.DownloadTaskTvShow.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        new[] { movie }.SetRelationshipIds(first.PlexServerId, first.Id);
        new[] { show }.SetRelationshipIds(second.PlexServerId, second.Id);
        new[] { show }.SetDownloadStatus(DownloadStatus.Paused);
        var episodes = show.Children.Single().Children.OrderBy(x => x.Id).ToArray();
        var completed = episodes[0].Children.Single();
        var paused = episodes[1].Children.Single();
        episodes[0].DownloadStatus = completed.DownloadStatus = DownloadStatus.Completed;
        completed.DataTotal = completed.DataReceived = 100;
        paused.DataTotal = 300;
        await db.SaveChangesAsync(CancellationToken);
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hub = Mock.Mock<IDownloadHubService>();
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    first.PlexServerId,
                    1,
                    It.Is<IReadOnlyCollection<DownloadPatchDTO>>(rows => rows.Any(r => r.Id == movie.Id)),
                    null,
                    CancellationToken
                )
            )
            .Returns(() =>
            {
                blocked.TrySetResult();
                return release.Task;
            })
            .Verifiable(Times.Once());
        long delivered = 0;
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    second.PlexServerId,
                    It.IsAny<long>(),
                    It.Is<IReadOnlyCollection<DownloadPatchDTO>>(rows =>
                        rows.Any(r => r.Id == completed.Id) && rows.Any(r => r.Id == show.Id && r.DataTotal == 400)
                    ),
                    null,
                    CancellationToken
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, sequence, _, _, _) => delivered = sequence
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var sut = Sut;
        sut.NotifyFileTransferProgress(movie.Children.Single().ToKey());
        sut.NotifyFileTransferProgress(completed.ToKey());

        // Act
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var flush = (Task)
            typeof(DownloadTaskUpdateDispatcher)
                .GetMethod("FlushProgressAsync", flags)!
                .Invoke(sut, [CancellationToken])!;
        DownloadSnapshotDTO snapshot;
        try
        {
            await blocked.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            var clear = await new ClearCompletedDownloadTasksByServerIdCommandHandler(db).ExecuteAsync(
                new ClearCompletedDownloadTasksByServerIdCommand(second.PlexServerId),
                CancellationToken
            );
            clear.IsSuccess.ShouldBeTrue();
            clear.Errors.ShouldBeEmpty();
            clear.Value.ShouldBe(1);
            snapshot = await sut.GetSnapshotAsync(CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            delivered.ShouldBe(0);
        }
        finally
        {
            release.TrySetResult();
            await flush.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        }

        // Assert
        var retained = snapshot.Downloads.Single(x => x.Id == second.PlexServerId).Downloads.Single();
        (retained.Id, retained.DataTotal, retained.Status).ShouldBe((show.Id, 300L, DownloadStatus.Paused));
        retained.Children.Single().Children.Single().Children.Single().Id.ShouldBe(paused.Id);
        delivered.ShouldBe(1);
        snapshot.PatchSequenceByServer[second.PlexServerId].ShouldBe(delivered);
        hub.Verify();
        hub.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPublishPatchWhileSnapshotIsReading_WithReplayableSequence()
    {
        // Arrange
        await SetupDatabase(84335, config => config.MovieDownloadTasksCount = 1);
        var movieFile = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = movieFile.ToKey();
        var snapshotDataContext = IDbContext;
        var patchDataContext = IDbContext;
        var snapshotCreateEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSnapshotCreate = new TaskCompletionSource<IReaparrDbContext>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var snapshotReadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSnapshotRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var snapshotDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSnapshotDispose = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publicationOrder = new ConcurrentQueue<string>();
        var patchRootReadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePatchRootRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var patchRootReadCount = 0;
        var patchContext = new Mock<IReaparrDbContext>(MockBehavior.Strict);
        patchContext
            .SetupGet(x => x.DownloadTaskMovie)
            .Returns(() =>
            {
                if (Interlocked.Exchange(ref patchRootReadCount, 1) == 0)
                {
                    publicationOrder.Enqueue("patch-root-read");
                    patchRootReadEntered.TrySetResult();
                    releasePatchRootRead.Task.GetAwaiter().GetResult();
                }

                return patchDataContext.DownloadTaskMovie;
            });
        patchContext.SetupGet(x => x.DownloadTaskMovieFile).Returns(patchDataContext.DownloadTaskMovieFile);
        patchContext.Setup(x => x.Dispose()).Callback(() => patchDataContext.Dispose());
        var snapshotContext = new Mock<IReaparrDbContext>(MockBehavior.Loose);
        snapshotContext.SetupGet(x => x.DownloadTaskMovie).Returns(snapshotDataContext.DownloadTaskMovie);
        snapshotContext
            .SetupGet(x => x.DownloadTaskTvShow)
            .Returns(() =>
            {
                snapshotReadEntered.TrySetResult();
                releaseSnapshotRead.Task.GetAwaiter().GetResult();
                return snapshotDataContext.DownloadTaskTvShow;
            });
        snapshotContext.SetupGet(x => x.DownloadTaskMusicArtists).Returns(snapshotDataContext.DownloadTaskMusicArtists);
        snapshotContext.SetupGet(x => x.DownloadTaskPhotoFolders).Returns(snapshotDataContext.DownloadTaskPhotoFolders);
        snapshotContext
            .SetupGet(x => x.DownloadTaskPhotoImageFiles)
            .Returns(snapshotDataContext.DownloadTaskPhotoImageFiles);
        snapshotContext.SetupGet(x => x.DownloadTaskOtherVideos).Returns(snapshotDataContext.DownloadTaskOtherVideos);
        snapshotContext.SetupGet(x => x.DownloadTaskMovieFile).Returns(snapshotDataContext.DownloadTaskMovieFile);
        snapshotContext.SetupGet(x => x.DownloadTaskTvShowSeason).Returns(snapshotDataContext.DownloadTaskTvShowSeason);
        snapshotContext
            .SetupGet(x => x.DownloadTaskTvShowEpisode)
            .Returns(snapshotDataContext.DownloadTaskTvShowEpisode);
        snapshotContext
            .SetupGet(x => x.DownloadTaskTvShowEpisodeFile)
            .Returns(snapshotDataContext.DownloadTaskTvShowEpisodeFile);
        snapshotContext.SetupGet(x => x.DownloadTaskMusicAlbums).Returns(snapshotDataContext.DownloadTaskMusicAlbums);
        snapshotContext.SetupGet(x => x.DownloadTaskMusicTracks).Returns(snapshotDataContext.DownloadTaskMusicTracks);
        snapshotContext
            .SetupGet(x => x.DownloadTaskMusicTrackFiles)
            .Returns(snapshotDataContext.DownloadTaskMusicTrackFiles);
        snapshotContext
            .SetupGet(x => x.DownloadTaskOtherVideoFiles)
            .Returns(snapshotDataContext.DownloadTaskOtherVideoFiles);
        snapshotContext.SetupGet(x => x.PlexMovies).Returns(snapshotDataContext.PlexMovies);
        snapshotContext.SetupGet(x => x.PlexTvShows).Returns(snapshotDataContext.PlexTvShows);
        snapshotContext.SetupGet(x => x.PlexTvShowSeason).Returns(snapshotDataContext.PlexTvShowSeason);
        snapshotContext.SetupGet(x => x.PlexTvShowEpisodes).Returns(snapshotDataContext.PlexTvShowEpisodes);
        snapshotContext.SetupGet(x => x.PlexMusicArtists).Returns(snapshotDataContext.PlexMusicArtists);
        snapshotContext.SetupGet(x => x.PlexMusicAlbums).Returns(snapshotDataContext.PlexMusicAlbums);
        snapshotContext.SetupGet(x => x.PlexMusicTracks).Returns(snapshotDataContext.PlexMusicTracks);
        snapshotContext.SetupGet(x => x.PlexOtherVideos).Returns(snapshotDataContext.PlexOtherVideos);
        snapshotContext.SetupGet(x => x.PlexLibraries).Returns(snapshotDataContext.PlexLibraries);
        snapshotContext.SetupGet(x => x.PlexServers).Returns(snapshotDataContext.PlexServers);
        snapshotContext
            .Setup(x => x.Dispose())
            .Callback(() =>
            {
                publicationOrder.Enqueue("snapshot");
                snapshotDisposed.TrySetResult();
                releaseSnapshotDispose.Task.GetAwaiter().GetResult();
                snapshotDataContext.Dispose();
            });
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory
            .SetupSequence(x => x.CreateAsync())
            .Returns(() =>
            {
                snapshotCreateEntered.TrySetResult();
                return releaseSnapshotCreate.Task;
            })
            .ReturnsAsync(patchContext.Object);
        SetupDependencies(builder =>
            builder.RegisterInstance(factory.Object).As<IReaparrDbContextFactory>().SingleInstance()
        );
        var published = new List<(long Sequence, List<Guid> Upserts)>();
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
                (_, sequence, upserts, _, _) =>
                {
                    publicationOrder.Enqueue("patch");
                    published.Add((sequence, upserts.Select(x => x.Id).ToList()));
                }
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var sut = Sut;
        var progress = new DownloadTaskProgress
        {
            DataTotal = 1_000,
            DataReceived = 500,
            Percentage = 50,
            DownloadSpeed = 10,
            TimeRemaining = 30,
        };

        // Act
        Task<DownloadSnapshotDTO>? snapshotTask = null;
        Task<(bool Committed, Result Outcome)>? patchTask = null;
        try
        {
            snapshotTask = sut.GetSnapshotAsync(CancellationToken.None);
            await snapshotCreateEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            releaseSnapshotCreate.TrySetResult(snapshotContext.Object);
            await snapshotReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            patchTask = Task.Run(
                () => sut.PersistProgressAsync(key, progress, cancellationToken: CancellationToken.None),
                CancellationToken
            );
            await patchRootReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken);
            releasePatchRootRead.TrySetResult();
            var (committed, patchResult) = await patchTask.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken);
            snapshotTask.IsCompleted.ShouldBeFalse();
            releaseSnapshotRead.TrySetResult();
            await snapshotDisposed.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            releaseSnapshotDispose.TrySetResult();
            var snapshot = await snapshotTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

            // Assert
            snapshot.PatchSequenceByServer.ShouldBeEmpty();
            snapshot.Downloads.Select(x => x.Id).ShouldBe([key.PlexServerId]);
            committed.ShouldBeTrue();
            patchResult.IsSuccess.ShouldBeTrue();
            patchResult.Errors.Count.ShouldBe(0);
            published.Count.ShouldBe(1);
            published[0].Sequence.ShouldBe(1);
            published[0].Upserts.ShouldContain(key.Id);
            publicationOrder.ToArray().ShouldBe(["patch-root-read", "patch", "snapshot"]);
            Mock.Mock<IDownloadHubService>().Verify();
        }
        finally
        {
            releaseSnapshotCreate.TrySetResult(snapshotContext.Object);
            releaseSnapshotRead.TrySetResult();
            releaseSnapshotDispose.TrySetResult();
            releasePatchRootRead.TrySetResult();
            if (snapshotTask is not null)
                await snapshotTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            if (patchTask is not null)
                await patchTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        }
    }

    [Test]
    public async Task ShouldRetainDeletionWatermark_WhenSnapshotTreeIsEmpty()
    {
        // Arrange
        await SetupDatabase(84336, config => config.PlexServerCount = 1);
        var key = new DownloadTaskKey
        {
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 0,
            Type = DownloadTaskType.MovieData,
        };
        var published = new List<(int ServerId, long Sequence, List<Guid> DeletedIds)>();
        var deletionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDeletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
                (serverId, sequence, _, deletedIds, _) =>
                {
                    published.Add((serverId, sequence, deletedIds?.ToList() ?? []));
                    deletionEntered.TrySetResult();
                }
            )
            .Returns(() => releaseDeletion.Task)
            .Verifiable(Times.Once());
        var sut = Sut;

        // Act
        Task? deletionTask = null;
        Task<DownloadSnapshotDTO>? snapshotTask = null;
        try
        {
            deletionTask = sut.OnStatusChangedAsync(key, DownloadStatus.Deleted, CancellationToken.None);
            await deletionEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            snapshotTask = sut.GetSnapshotAsync(CancellationToken.None);
            var snapshot = await snapshotTask.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken);
            releaseDeletion.TrySetResult();
            await deletionTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

            // Assert
            snapshot.Downloads.ShouldBeEmpty();
            snapshot.PatchSequenceByServer.ShouldBe(new Dictionary<int, long> { [key.PlexServerId] = 1 });
            published.Count.ShouldBe(1);
            published[0].ServerId.ShouldBe(key.PlexServerId);
            published[0].Sequence.ShouldBe(1);
            published[0].DeletedIds.ShouldBe([key.Id]);
            Mock.Mock<IDownloadHubService>().Verify();
        }
        finally
        {
            releaseDeletion.TrySetResult();
            if (deletionTask is not null)
                await deletionTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            if (snapshotTask is not null)
                await snapshotTask.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        }
    }

    [Test]
    public async Task ShouldReleasePublicationGate_WhenSnapshotQueryFails()
    {
        // Arrange
        await SetupDatabase(84337, config => config.PlexServerCount = 1);
        var queryFailure = new InvalidOperationException("query failed");
        var failingContext = new Mock<IReaparrDbContext>(MockBehavior.Strict);
        failingContext.SetupGet(x => x.DownloadTaskMovie).Throws(queryFailure).Verifiable(Times.Once());
        failingContext.Setup(x => x.Dispose()).Verifiable(Times.Once());
        var succeedingContext = IDbContext;
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory.SetupSequence(x => x.CreateAsync()).ReturnsAsync(failingContext.Object).ReturnsAsync(succeedingContext);
        SetupDependencies(builder =>
            builder.RegisterInstance(factory.Object).As<IReaparrDbContextFactory>().SingleInstance()
        );
        var sut = Sut;

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(() =>
            sut.GetSnapshotAsync(CancellationToken.None)
        );
        var snapshot = await sut.GetSnapshotAsync(CancellationToken.None);

        // Assert
        exception.ShouldBe(queryFailure);
        snapshot.Downloads.ShouldBeEmpty();
        snapshot.PatchSequenceByServer.ShouldBeEmpty();
        failingContext.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReleasePublicationGate_WhenPatchSendFails(bool cancelled)
    {
        await SetupDatabase(cancelled ? 84339 : 84338, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        var root = (await db.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var failure = new InvalidOperationException("send failed");
        var published =
            new List<(
                int Server,
                long Sequence,
                IReadOnlyCollection<DownloadPatchDTO> Upserts,
                IReadOnlyCollection<Guid>? Deleted
            )>();
        var hub = Mock.Mock<IDownloadHubService>();
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (server, sequence, upserts, deleted, _) =>
                {
                    published.Add((server, sequence, upserts, deleted));
                    if (published.Count > 1)
                        return Task.CompletedTask;
                    return cancelled ? Task.FromCanceled(new CancellationToken(true)) : Task.FromException(failure);
                }
            )
            .Verifiable(Times.Exactly(2));
        var sut = Sut;

        // Act
        var (committed, result) = await sut.PersistProgressAsync(
            key,
            new DownloadTaskProgress
            {
                DataTotal = 100,
                DataReceived = 25,
                Percentage = 25,
                DownloadSpeed = 5,
            },
            cancellationToken: CancellationToken.None
        );
        committed.ShouldBeTrue();
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DataReceived, saved.DataTotal, saved.Percentage).ShouldBe((key, 25L, 100L, 25m));
        (await db.DownloadTaskMovie.Where(x => x.Id == root.Id).ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
        await sut.OnTasksDeletedAsync([root], [], CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var snapshot = await sut.GetSnapshotAsync(CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        var error = result.Errors.Single().ShouldBeOfType<ExceptionalError>();
        if (!cancelled)
            error.Exception.ShouldBeSameAs(failure);
        published.Select(x => (x.Server, x.Sequence)).ShouldBe([(key.PlexServerId, 1L), (key.PlexServerId, 2L)]);
        published[0].Deleted.ShouldBeNull();
        published[0].Upserts.Select(x => x.Id).Order().ShouldBe(new[] { key.Id, root.Id }.Order());
        foreach (var upsert in published[0].Upserts)
            (upsert.DataReceived, upsert.DataTotal, upsert.Percentage).ShouldBe((25L, 100L, 25m));
        published[1].Upserts.ShouldBeEmpty();
        published[1].Deleted.ShouldNotBeNull().ShouldBe([root.Id]);
        snapshot.Downloads.ShouldBeEmpty();
        snapshot.PatchSequenceByServer.ShouldBe(new Dictionary<int, long> { [key.PlexServerId] = 2 });
        hub.Verify();
        hub.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldTrackOnlyCommittedRootLifecycleTransition_AndIgnoreDuplicateStatusRequests(bool attributed)
    {
        // Arrange
        await SetupDatabase(84340, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.RadarrIntegrationCount = attributed ? 1 : 0;
            config.AssignUnownedDownloadTasksToRadarrIntegration = attributed;
        });
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var root = await IDbContext.DownloadTaskMovie.FirstAsync(CancellationToken);
        var rootKey = root.ToKey();
        var expectedCreatedAt = root.CreatedAt;
        var expectedIntegration = (root.SonarrIntegrationId, root.RadarrIntegrationId).ToIntegrationIdentity();
        if (attributed)
            expectedIntegration.ShouldBe(
                new IntegrationIdentity(
                    IntegrationType.Radarr,
                    await IDbContext.RadarrIntegrations.Select(x => x.Id).SingleAsync(CancellationToken)
                )
            );
        else
            expectedIntegration.ShouldBeNull();
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        var lifecycleEvents =
            new List<(
                DownloadTaskKey Key,
                DownloadStatus Status,
                DateTime CreatedAt,
                IntegrationIdentity? Integration,
                DateTime ObservedAt
            )>();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadLifecycleChanged(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.Downloading,
                    It.IsAny<DateTime>(),
                    It.IsAny<IntegrationIdentity?>(),
                    It.IsAny<DateTime>()
                )
            )
            .Callback<DownloadTaskKey, DownloadStatus, DateTime, IntegrationIdentity?, DateTime>(
                (eventKey, status, createdAt, integration, observedAt) =>
                    lifecycleEvents.Add((eventKey, status, createdAt, integration, observedAt))
            )
            .Verifiable(Times.Once());

        // Act
        await Sut.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken.None);
        await Sut.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken.None);

        // Assert
        lifecycleEvents.Count.ShouldBe(1);
        lifecycleEvents[0].Key.ShouldBe(rootKey);
        lifecycleEvents[0].Status.ShouldBe(DownloadStatus.Downloading);
        lifecycleEvents[0].CreatedAt.ShouldBe(expectedCreatedAt);
        lifecycleEvents[0].Integration.ShouldBe(expectedIntegration);
        lifecycleEvents[0].ObservedAt.ShouldBeGreaterThanOrEqualTo(expectedCreatedAt);
        (
            await IDbContext.DownloadTaskMovie.SingleAsync(x => x.Id == rootKey.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(DownloadStatus.Downloading);
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        calendar.Verify();
    }

    [Test]
    public async Task ShouldNotifyOncePerSavedFileTransitionAndSkipRetryableFailures()
    {
        // Arrange
        await SetupDatabase(84342, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        notifications
            .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, DownloadStatus.AutoPaused))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        notifications
            .Setup(x => x.TrackDownloadResumedAsync(key.Id, key.Type, DownloadStatus.Downloading))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        notifications
            .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, DownloadStatus.AuthError))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        notifications
            .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, DownloadStatus.PlexPassRequired))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsServerDownloading(key.PlexServerId)).ReturnsAsync(false);

        // Act
        var dispatcher = Sut;
        foreach (
            var status in new[]
            {
                DownloadStatus.Downloading,
                DownloadStatus.Downloading,
                DownloadStatus.AutoPaused,
                DownloadStatus.Downloading,
                DownloadStatus.Paused,
                DownloadStatus.StorageError,
                DownloadStatus.ServerUnreachable,
                DownloadStatus.DownloadClientError,
                DownloadStatus.MoveError,
                DownloadStatus.AuthError,
                DownloadStatus.AuthError,
                DownloadStatus.PlexPassRequired,
            }
        )
            await dispatcher.OnStatusChangedAsync(key, status, CancellationToken.None);

        // Assert
        (
            await IDbContext.DownloadTaskMovieFile.SingleAsync(x => x.Id == key.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(DownloadStatus.PlexPassRequired);
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRestoreCompletedGroup_WhenRestartIsCancelledAfterAdmission()
    {
        // Arrange
        await SetupDatabase(84343, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var file = movie.Children.Single();
        movie.DownloadStatus = file.DownloadStatus = DownloadStatus.Completed;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        using var cancellation = new CancellationTokenSource();
        var factory = new Mock<IReaparrDbContextFactory>();
        var statusDb = IDbContext;
        factory
            .Setup(x => x.CreateAsync())
            .Callback(cancellation.Cancel)
            .ReturnsAsync(statusDb)
            .Verifiable(Times.Once());
        using var sut = Mock.Create<DownloadTaskUpdateDispatcher>(
            new NamedParameter("dbContextFactory", factory.Object)
        );

        // Act
        await sut.OnStatusChangedAsync(movie.ToKey(), DownloadStatus.Restarting, cancellation.Token);

        // Assert
        factory.Verify();
        sut.GetLifecycleRevision(movie.Id).ShouldBe(1);
        (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBe(DownloadStatus.Completed);
        (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBe(DownloadStatus.Completed);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPublishLifecycleEventAndPatch_WhenCallerCancelsAfterCommit()
    {
        // Arrange
        await SetupDatabase(84341, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var rootKey = (await IDbContext.DownloadTaskMovie.FirstAsync(CancellationToken)).ToKey();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        using var cancellation = new CancellationTokenSource();
        Action cancel = cancellation.Cancel;
        var lifecycleEvents =
            new List<(
                DownloadTaskKey Key,
                DownloadStatus Status,
                DateTime CreatedAt,
                IntegrationIdentity? Integration,
                DateTime ObservedAt
            )>();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadLifecycleChanged(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.Downloading,
                    It.IsAny<DateTime>(),
                    It.IsAny<IntegrationIdentity?>(),
                    It.IsAny<DateTime>()
                )
            )
            .Callback<DownloadTaskKey, DownloadStatus, DateTime, IntegrationIdentity?, DateTime>(
                (eventKey, status, createdAt, integration, observedAt) =>
                {
                    lifecycleEvents.Add((eventKey, status, createdAt, integration, observedAt));
                    cancel();
                }
            )
            .Verifiable(Times.Once());

        var published = new TaskCompletionSource<IReadOnlyCollection<DownloadPatchDTO>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    key.PlexServerId,
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    null,
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, patches, _, _) => published.TrySetResult(patches)
            )
            .Returns(Task.CompletedTask);
        var dispatcher = Sut;
        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            // Act — telemetry cancels the caller between the root rollup and the UI update.
            await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Downloading, cancellation.Token);
            cancellation.IsCancellationRequested.ShouldBeTrue();
            var patches = await published.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            patches.Count.ShouldBe(2);
            patches.Single(x => x.Id == key.Id).Status.ShouldBe(DownloadStatus.Downloading);
            patches.Single(x => x.Id == rootKey.Id).Status.ShouldBe(DownloadStatus.Downloading);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }

        lifecycleEvents.Count.ShouldBe(1);
        lifecycleEvents[0].Key.ShouldBe(rootKey);
        lifecycleEvents[0].Status.ShouldBe(DownloadStatus.Downloading);
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
    }

    [Test]
    [Arguments("success")]
    [Arguments("failure")]
    [Arguments("transport-cancelled")]
    [Arguments("caller-cancelled")]
    public async Task ShouldRetireDeletedNodesOnceAndPublishOnePatchPerServer_WhenOnTasksDeletedAsyncIsCalledWithBatch(
        string firstSend
    )
    {
        // Arrange
        await SetupDatabase(84399, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 4;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var movieTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        movieTasks.Count.ShouldBe(4);
        foreach (var task in movieTasks.Skip(2))
        {
            task.PlexServerId = libraries[1].PlexServerId;
            task.PlexLibraryId = libraries[1].Id;
            foreach (var child in task.Children)
            {
                child.PlexServerId = libraries[1].PlexServerId;
                child.PlexLibraryId = libraries[1].Id;
            }
        }
        await dbContext.SaveChangesAsync(CancellationToken);

        var allKeys = await dbContext
            .DownloadTaskMovieFile.ProjectToKey()
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        allKeys.Count.ShouldBe(4);
        var server1Keys = allKeys.Where(x => x.PlexServerId == allKeys[0].PlexServerId).ToList();
        var server2Keys = allKeys.Where(x => x.PlexServerId != allKeys[0].PlexServerId).ToList();
        var deletedKeys = new List<DownloadTaskKey> { server1Keys[0], server1Keys[1], server1Keys[0], server2Keys[0] };
        var survivorKey = server2Keys[1];
        var deletedIds = deletedKeys.Select(x => x.Id).Distinct().ToHashSet();
        await dbContext
            .DownloadTaskMovieFile.Where(x => deletedIds.Contains(x.Id))
            .ExecuteDeleteAsync(CancellationToken);

        var dbContextCreations = 0;
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory
            .Setup(x => x.CreateAsync())
            .Returns(() =>
            {
                Interlocked.Increment(ref dbContextCreations);
                return Mock.Container.Resolve<IReaparrDbContextFactory>().CreateAsync();
            });

        using var caller = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var token = caller.Token;
        var cancelCaller = caller.CancelAsync;
        var dispatchedPatches = new List<(int ServerId, long Sequence, Guid[] DeletedIds)>();
        var hub = new Mock<IDownloadHubService>(MockBehavior.Strict);
        hub.Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.Is<IReadOnlyCollection<DownloadPatchDTO>>(upserts => upserts.Count == 0),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    token
                )
            )
            .Returns(
                async (
                    int serverId,
                    long sequence,
                    IReadOnlyCollection<DownloadPatchDTO> _,
                    IReadOnlyCollection<Guid>? deleted,
                    CancellationToken ct
                ) =>
                {
                    dispatchedPatches.Add((serverId, sequence, deleted?.ToArray() ?? []));
                    if (dispatchedPatches.Count > 1)
                        return;
                    switch (firstSend)
                    {
                        case "caller-cancelled":
                            await cancelCaller();
                            ct.ThrowIfCancellationRequested();
                            break;
                        case "failure":
                            throw new IOException("Hub unavailable");
                        case "transport-cancelled":
                            throw new OperationCanceledException(new CancellationToken(true));
                    }
                }
            )
            .Verifiable(Times.Exactly(firstSend == "caller-cancelled" ? 1 : 2));

        using var sut = new DownloadTaskUpdateDispatcher(
            Mock.Container.Resolve<ILogger>(),
            factory.Object,
            hub.Object,
            Mock.Container.Resolve<IServerDownloadCalendar>(),
            Mock.Container.Resolve<IDownloadTaskScheduler>(),
            Mock.Container.Resolve<ITelemetry>(),
            Mock.Container.Resolve<INotificationIntegration>()
        );
        var statuses =
            (ConcurrentDictionary<Guid, DownloadStatus>)
                typeof(DownloadTaskUpdateDispatcher)
                    .GetField(
                        "_statusByNodeId",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(sut)!;
        foreach (var key in allKeys)
            statuses[key.Id] = DownloadStatus.Downloading;

        // Act
        await sut.OnTasksDeletedAsync(deletedKeys, [], token);

        // Assert
        dbContextCreations.ShouldBe(1);
        hub.Verify();
        hub.VerifyNoOtherCalls();
        statuses.Keys.ShouldBe([survivorKey.Id]);
        var expectedSequences = new Dictionary<int, long> { [server1Keys[0].PlexServerId] = 1 };
        if (firstSend != "caller-cancelled")
            expectedSequences.Add(server2Keys[0].PlexServerId, 1);
        dispatchedPatches.Select(x => x.ServerId).ShouldBe(expectedSequences.Keys);
        dispatchedPatches.ShouldAllBe(x => x.Sequence == 1);
        dispatchedPatches[0].DeletedIds.Order().ShouldBe(new[] { server1Keys[0].Id, server1Keys[1].Id }.Order());
        if (firstSend != "caller-cancelled")
            dispatchedPatches[1].DeletedIds.ShouldBe([server2Keys[0].Id]);
        (await sut.GetSnapshotAsync(CancellationToken)).PatchSequenceByServer.ShouldBe(expectedSequences);
    }
}
