using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using PostHog;
using Reaparr.Identity.Contracts;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class DownloadQueueRetryCooldownUnitTests : BaseUnitTest<DownloadQueue>
{
    private readonly RetryClock _clock = new();

    public DownloadQueueRetryCooldownUnitTests() =>
        SetupDependencies(builder => builder.RegisterInstance(_clock).As<TimeProvider>());

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldReconcileBothScheduleEdgesWithoutOtherEvents_AndRespectManualPauses(
        bool manuallyPaused,
        bool custom
    )
    {
        await SetupDatabase(77901, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var active = files[0].ToKey();
        var individual = files[1].ToKey();
        await db.SetDownloadStatus(active, DownloadStatus.Downloading);
        await db.SetDownloadStatus(individual, DownloadStatus.Paused);
        // Only pause boundaries should wake the queue, not changes to the rate.
        var settings = Mock.Container.Resolve<IUserSettings>();
        var days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Thursday"] = new()
            {
                ["00:30"] = 500,
                ["01:00"] = null,
                ["01:30"] = DownloadSchedule.Pause,
                ["02:30"] = 800,
                ["03:00"] = DownloadSchedule.Pause,
            },
        };
        if (custom)
            settings.ServerSettings.Data.Add(
                PlexServerSettingItemModule.Create("", server.MachineIdentifier) with
                {
                    DownloadSchedule = new ServerDownloadSchedule
                    {
                        Enabled = true,
                        UseReaparrTime = true,
                        Days = days,
                    },
                }
            );
        else
            settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule { Enabled = true, Days = days };
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .SetupSequence(x => x.GetCurrentlyDownloadingKeysByServer(server.Id))
            .ReturnsAsync([active])
            .ReturnsAsync([active])
            .ReturnsAsync([]);
        scheduler.Setup(x => x.StartDownloadTaskJob(active, It.IsAny<CancellationToken>())).ReturnOk();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    new PauseDownloadTaskCommand(active.Id, true) { DownloadOnly = true, IsCustomSchedule = custom },
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(async () =>
            {
                await db.SetDownloadStatus(active, DownloadStatus.AutoPaused);
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        using var cancellation = new CancellationTokenSource();
        var pauseToken = cancellation.Token;
        var scheduledPause = new PausePlexServerDownloadsCommand(server.Id) { IsCustomSchedule = custom };
        var pauseHandler = Mock.Create<PausePlexServerDownloadsCommandHandler>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(scheduledPause, pauseToken))
            .Returns(() => pauseHandler.ExecuteAsync(scheduledPause, pauseToken))
            .Verifiable(Times.Once());
        var queue = Sut;
        await queue.CheckDownloadQueueForAllServers(CancellationToken);
        queue.Setup(cancellation.Token);
        try
        {
            var close = await _clock.NextTimerAsync();
            close.DueTime.ShouldBe(TimeSpan.FromMinutes(90));
            _clock.Advance(close.DueTime);
            close.Fire();
            var open = await _clock.NextTimerAsync();
            open.DueTime.ShouldBe(TimeSpan.FromHours(1));
            Mock.Mock<ICommandExecutor>().Verify();
            (await db.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.AutoPaused);
            scheduler.Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
            if (manuallyPaused)
                await db.PlexServers.ExecuteUpdateAsync(
                    p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
                    CancellationToken
                );

            _clock.DrainTimeReads();
            _clock.Advance(open.DueTime);
            open.Fire();
            if (manuallyPaused)
            {
                // The worker reads the clock when the timer expires and again after processing the server.
                await _clock.NextTimeReadAsync();
                await _clock.NextTimeReadAsync();
            }
            else
            {
                // The resumed file's retry cooldown expires before the next schedule edge.
                var cooldown = await _clock.NextTimerAsync();
                cooldown.DueTime.ShouldBe(TimeSpan.FromMinutes(1));
                scheduler.Verify(x => x.StartDownloadTaskJob(active, It.IsAny<CancellationToken>()), Times.Once());
                _clock.Advance(cooldown.DueTime);
                cooldown.Fire();
                (cooldown.DueTime + (await _clock.NextTimerAsync()).DueTime).ShouldBe(TimeSpan.FromMinutes(30));
            }
        }
        finally
        {
            await StopQueueAsync(queue, cancellation);
        }
        scheduler.Verify(
            x => x.StartDownloadTaskJob(active, It.IsAny<CancellationToken>()),
            manuallyPaused ? Times.Never() : Times.Once()
        );
        scheduler.Verify(x => x.StartDownloadTaskJob(individual, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(x => x.ScheduleEnforcementChanged(server.Id, custom, TelemetryAction.Blocked), Times.Once());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ScheduleEnforcementChanged(server.Id, custom, TelemetryAction.Released),
                manuallyPaused ? Times.Never() : Times.Once()
            );
        (await db.GetDownloadStatusAsync(individual)).ShouldBe(DownloadStatus.Paused);
        (await db.PlexServers.AsNoTracking().SingleAsync(CancellationToken)).IsDownloadsPausedByUser.ShouldBe(
            manuallyPaused
        );
    }

    [Test]
    public async Task ShouldRetryTheClosingEdgeWithoutAnotherEvent_WhenTheServerLookupFails()
    {
        // Arrange
        await SetupDatabase(77905, config => config.PlexServerCount = 1);
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        Mock.Container.Resolve<IUserSettings>().DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Thursday"] = new() { ["00:30"] = DownloadSchedule.Pause, ["01:00"] = null },
            },
        };
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory
            .SetupSequence(x => x.CreateAsync())
            .Returns(() => Task.FromResult(IDbContext))
            .ThrowsAsync(new InvalidOperationException("Database temporarily unavailable"))
            .Returns(() => Task.FromResult(IDbContext));
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([]);
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var pause = new PausePlexServerDownloadsCommand(serverId) { IsCustomSchedule = false };
        var commands = Mock.Mock<ICommandExecutor>();
        commands.Setup(x => x.Send(pause, token)).ReturnOk();
        var queue = Mock.Create<DownloadQueue>(new NamedParameter("dbContextFactory", factory.Object));
        await queue.CheckDownloadQueueServer(serverId, token);
        queue.Setup(token);
        try
        {
            // Act
            var closing = await _clock.NextTimerAsync();
            closing.DueTime.ShouldBe(TimeSpan.FromMinutes(30));
            _clock.Advance(closing.DueTime);
            closing.Fire();
            var retry = await _clock.NextTimerAsync();
            retry.DueTime.ShouldBe(TimeSpan.FromSeconds(5));
            commands.Verify(x => x.Send(pause, token), Times.Never());
            _clock.Advance(retry.DueTime);
            retry.Fire();

            // Assert
            var opening = await _clock.NextTimerAsync();
            opening.DueTime.ShouldBe(TimeSpan.FromMinutes(30) - retry.DueTime);
            commands.Verify(x => x.Send(pause, token), Times.Once());
        }
        finally
        {
            await StopQueueAsync(queue, cancellation);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepRetryWakeup_WhenSchedulerProbeThrows(bool atDeadline)
    {
        // Arrange
        await SetupDatabase(58135, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        if (atDeadline)
            Mock.Container.Resolve<IUserSettings>().DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
            {
                Enabled = true,
                Days = new() { ["Thursday"] = new() { ["00:30"] = DownloadSchedule.Pause } },
            };
        using var worker = new CancellationTokenSource();
        var token = worker.Token;
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        var probes = 0;
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .ReturnsAsync(() => ++probes == 3 ? throw new InvalidOperationException("Quartz unavailable") : [])
            .Verifiable(Times.Exactly(4));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, token))
            .Callback(() => resumed.TrySetResult())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var queue = Sut;
        var first = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        (first.IsSuccess, first.Errors.Count, first.Value.ShouldNotBeNull().ToKey()).ShouldBe((true, 0, key));
        (await db.SetDownloadStatus(key, DownloadStatus.StorageError, DownloadStatus.Queued)).ShouldBe(1);
        var blocked = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        (blocked.IsSuccess, blocked.Errors.Count).ShouldBe((true, 0));
        blocked.Value.ShouldBeNull();
        if (!atDeadline)
        {
            _clock.Advance(TimeSpan.FromSeconds(20));
            var early = await queue.CheckDownloadQueue([key.PlexServerId], CancellationToken);
            (early.IsSuccess, early.Errors.Count).ShouldBe((true, 0));
        }

        // Act
        var setup = queue.Setup(token);
        try
        {
            if (atDeadline)
            {
                var cooldown = await _clock.NextTimerAsync();
                cooldown.DueTime.ShouldBe(TimeSpan.FromMinutes(1));
                _clock.Advance(cooldown.DueTime);
                cooldown.Fire();
            }
            var retry = await _clock.NextTimerAsync();
            probes.ShouldBe(3);
            retry.DueTime.ShouldBe(TimeSpan.FromSeconds(atDeadline ? 5 : 40));
            resumed.Task.IsCompleted.ShouldBeFalse();
            _clock.Advance(retry.DueTime);
            retry.Fire();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await StopQueueAsync(queue, worker);
        }

        // Assert
        (setup.IsSuccess, setup.Errors.Count).ShouldBe((true, 0));
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.StorageError);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(2)]
    [Arguments(30)]
    public async Task ShouldRetryFailedScheduledPauseUnlessTheWindowOpensFirst(int secondsUntilOpen)
    {
        // Arrange
        await SetupDatabase(77903, config => config.PlexServerCount = 1);
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var settings = Mock.Container.Resolve<IUserSettings>();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Thursday"] = new() { ["00:00"] = DownloadSchedule.Pause, ["00:30"] = null },
            },
        };
        var remaining = TimeSpan.FromSeconds(secondsUntilOpen);
        _clock.Advance(TimeSpan.FromMinutes(30) - remaining);
        using var cancellation = new CancellationTokenSource();
        var pause = new PausePlexServerDownloadsCommand(serverId) { IsCustomSchedule = false };
        var commands = Mock.Mock<ICommandExecutor>();
        var failure = new Error("Interrupt failed");
        var attempts = 0;
        var pauseToken = cancellation.Token;
        commands
            .Setup(x => x.Send(pause, pauseToken))
            .ReturnsAsync(() => ++attempts == 1 ? Result.Fail(failure) : Result.Ok())
            .Verifiable(Times.Exactly(secondsUntilOpen == 2 ? 1 : 2));
        var queue = Sut;

        // Act
        var result = await queue.CheckDownloadQueueServer(serverId, cancellation.Token);
        var setup = queue.Setup(cancellation.Token);
        try
        {
            var timer = await _clock.NextTimerAsync();
            timer.DueTime.ShouldBe(TimeSpan.FromSeconds(Math.Min(5, secondsUntilOpen)));
            if (timer.DueTime < remaining)
            {
                _clock.Advance(timer.DueTime);
                timer.Fire();
                var opening = await _clock.NextTimerAsync();
                opening.DueTime.ShouldBe(remaining - timer.DueTime);
            }
        }
        finally
        {
            await StopQueueAsync(queue, cancellation);
        }

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(failure);
        setup.IsSuccess.ShouldBeTrue();
        setup.Errors.Count.ShouldBe(0);
        commands.Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldKeepInterruptedFileAheadOfQueuedWork_WhenServerResumesDuringCooldown()
    {
        await SetupDatabase(77902, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(1)).ReturnsAsync([]);
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        var queue = Sut;
        var interrupted = (await queue.CheckDownloadQueueServer(1, CancellationToken)).Value.ShouldNotBeNull();
        await IDbContext.SetDownloadStatus(interrupted.ToKey(), DownloadStatus.AutoPaused);

        _clock.Advance(TimeSpan.FromSeconds(59));
        (await queue.CheckDownloadQueueServer(1, CancellationToken)).Value.ShouldBeNull();
        _clock.Advance(TimeSpan.FromSeconds(1));
        (await queue.CheckDownloadQueueServer(1, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(interrupted.Id);
        scheduler.Verify(
            x => x.StartDownloadTaskJob(interrupted.ToKey(), It.IsAny<CancellationToken>()),
            Times.Exactly(2)
        );
        scheduler.Verify(
            x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2)
        );
    }

    [Test]
    public async Task ShouldSkipRecentlyAttemptedQueuedTask_AndPickAnotherInsteadOnRapidReentry()
    {
        // Arrange
        await SetupDatabase(58119, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        var movies = await IDbContext
            .DownloadTaskMovie.OrderBy(x => x.CreatedAt)
            .Include(x => x.Children)
            .ToListAsync(CancellationToken);
        var expected = movies.Select(x => x.Children.Single().ToKey()).ToArray();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(1)).ReturnsAsync([]).Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(expected[0], CancellationToken))
            .ReturnOk()
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(expected[1], CancellationToken))
            .ReturnOk()
            .Verifiable(Times.Once());

        // Act
        var firstPick = await Sut.CheckDownloadQueueServer(1, CancellationToken);
        var secondPick = await Sut.CheckDownloadQueueServer(1, CancellationToken);

        // Assert
        (firstPick.IsSuccess, firstPick.Errors.Count).ShouldBe((true, 0));
        firstPick.Value.ShouldNotBeNull().ToKey().ShouldBe(expected[0]);
        (secondPick.IsSuccess, secondPick.Errors.Count).ShouldBe((true, 0));
        secondPick.Value.ShouldNotBeNull().ToKey().ShouldBe(expected[1]);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Error)]
    [Arguments(DownloadStatus.StorageError)]
    public async Task ShouldSkipRecentlyAttemptedErrorTask_AndPickNextErrorTaskBeforeQueuedTask(
        DownloadStatus errorStatus
    )
    {
        // Arrange
        await SetupDatabase(58120, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var firstErrorTask = downloadTasks[0].Children[0];
        var secondErrorTask = downloadTasks[1].Children[0];
        var queuedTask = downloadTasks[2].Children[0];

        firstErrorTask.SetDownloadStatus(errorStatus);
        downloadTasks[0].SetDownloadStatus(errorStatus);

        secondErrorTask.SetDownloadStatus(errorStatus);
        downloadTasks[1].SetDownloadStatus(errorStatus);

        queuedTask.SetDownloadStatus(DownloadStatus.Queued);
        downloadTasks[2].SetDownloadStatus(DownloadStatus.Queued);

        await IDbContext.SaveChangesAsync(CancellationToken);

        var started = new List<DownloadTaskKey>();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(firstErrorTask.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(3));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .Callback((DownloadTaskKey key, CancellationToken _) => started.Add(key))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(3));

        // Act
        var firstPick = await Sut.CheckDownloadQueueServer(firstErrorTask.PlexServerId, CancellationToken);
        var secondPick = await Sut.CheckDownloadQueueServer(firstErrorTask.PlexServerId, CancellationToken);
        var thirdPick = await Sut.CheckDownloadQueueServer(firstErrorTask.PlexServerId, CancellationToken);

        // Assert
        firstPick.IsSuccess.ShouldBeTrue();
        firstPick.Errors.Count.ShouldBe(0);
        firstPick.Value.ShouldNotBeNull().Id.ShouldBe(firstErrorTask.Id);

        secondPick.IsSuccess.ShouldBeTrue();
        secondPick.Errors.Count.ShouldBe(0);
        secondPick.Value.ShouldNotBeNull().Id.ShouldBe(secondErrorTask.Id);
        thirdPick.IsSuccess.ShouldBeTrue();
        thirdPick.Errors.Count.ShouldBe(0);
        thirdPick.Value.ShouldNotBeNull().Id.ShouldBe(queuedTask.Id);
        started.ShouldBe([firstErrorTask.ToKey(), secondErrorTask.ToKey(), queuedTask.ToKey()]);
        scheduler.Verify();
    }

    [Test]
    [Arguments(false, DownloadStatus.Queued)]
    [Arguments(true, DownloadStatus.Queued)]
    [Arguments(false, DownloadStatus.AutoPaused)]
    public async Task ShouldKeepOriginalRetryDeadline_WhenAnotherAdmissionFails(
        bool cancelled,
        DownloadStatus competing
    )
    {
        await SetupDatabase(58130, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var retry = files[0].ToKey();
        var other = files[1].ToKey();
        other.PlexServerId.ShouldBe(retry.PlexServerId);
        await db.SetDownloadStatus(other, DownloadStatus.Paused);
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("Admission") : Result.Fail("Admission failed");
        var attempts = new ConcurrentQueue<DownloadTaskKey>();
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(retry.PlexServerId)).ReturnsAsync([]);
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    attempts.Enqueue(key);
                    if (attempts.Count == 3)
                        resumed.TrySetResult();
                    return key == other ? failure : Result.Ok();
                }
            );
        var queue = Sut;
        var first = await queue.CheckDownloadQueueServer(retry.PlexServerId, CancellationToken);
        first.Value.ShouldNotBeNull().ToKey().ShouldBe(retry);
        await db.SetDownloadStatus(retry, DownloadStatus.ServerUnreachable);
        var deferred = await queue.CheckDownloadQueueServer(retry.PlexServerId, CancellationToken);
        deferred.IsSuccess.ShouldBeTrue();
        deferred.Value.ShouldBeNull();
        _clock.Advance(TimeSpan.FromSeconds(20));
        await db.SetDownloadStatus(other, competing);

        var rejected = await queue.CheckDownloadQueueServer(retry.PlexServerId, CancellationToken);

        rejected.IsFailed.ShouldBeTrue();
        rejected.IsCancelled.ShouldBe(cancelled);
        rejected.Errors.Single().ShouldBeSameAs(failure.Errors.Single());
        attempts.ToArray().ShouldBe([retry, other]);
        using var worker = new CancellationTokenSource();
        queue.Setup(worker.Token);
        try
        {
            var timer = await _clock.NextTimerAsync();
            timer.DueTime.ShouldBe(TimeSpan.FromSeconds(40));
            _clock.Advance(TimeSpan.FromSeconds(40));
            timer.Fire();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await StopQueueAsync(queue, worker);
        }
        attempts.ToArray().ShouldBe([retry, other, competing == DownloadStatus.AutoPaused ? other : retry]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldWakeLaterSibling_WhenEarlierRetryAdmissionIsRejected(bool cancelled)
    {
        await SetupDatabase(58131, config => config.MovieDownloadTasksCount = 2);
        using var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var first = files[0].ToKey();
        var later = files[1].ToKey();
        var serverId = first.PlexServerId;
        later.PlexServerId.ShouldBe(serverId);
        (await db.SetDownloadStatus(later, DownloadStatus.Paused, DownloadStatus.Queued)).ShouldBe(1);
        var rejection = cancelled ? ResultExtensions.TaskIsCancelled("Admission") : Result.Fail("Admission failed");
        using var worker = new CancellationTokenSource();
        var token = worker.Token;
        var attempts = new ConcurrentQueue<DownloadTaskKey>();
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(5));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), token))
            .ReturnsAsync(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    attempts.Enqueue(key);
                    if (attempts.Count == 4)
                        resumed.TrySetResult();
                    return attempts.Count == 3 ? rejection : Result.Ok();
                }
            )
            .Verifiable(Times.Exactly(4));
        var queue = Sut;
        (await queue.CheckDownloadQueueServer(serverId, token)).Value.ShouldNotBeNull().ToKey().ShouldBe(first);
        (await db.SetDownloadStatus(first, DownloadStatus.ServerUnreachable, DownloadStatus.Queued)).ShouldBe(1);
        _clock.Advance(TimeSpan.FromSeconds(20));
        (await db.SetDownloadStatus(later, DownloadStatus.Queued, DownloadStatus.Paused)).ShouldBe(1);
        (await queue.CheckDownloadQueueServer(serverId, token)).Value.ShouldNotBeNull().ToKey().ShouldBe(later);
        (await db.SetDownloadStatus(later, DownloadStatus.StorageError, DownloadStatus.Queued)).ShouldBe(1);
        var deferred = await queue.CheckDownloadQueueServer(serverId, token);
        deferred.IsSuccess.ShouldBeTrue();
        deferred.Value.ShouldBeNull();

        queue.Setup(token);
        try
        {
            var firstTimer = await _clock.NextTimerAsync();
            firstTimer.DueTime.ShouldBe(TimeSpan.FromSeconds(40));
            _clock.Advance(firstTimer.DueTime);
            firstTimer.Fire();
            var laterTimer = await _clock.NextTimerAsync();
            attempts.ToArray().ShouldBe([first, later, first]);
            laterTimer.DueTime.ShouldBe(TimeSpan.FromSeconds(20));
            (await db.SetDownloadStatus(first, DownloadStatus.Stopped, DownloadStatus.ServerUnreachable)).ShouldBe(1);
            _clock.Advance(laterTimer.DueTime);
            laterTimer.Fire();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await StopQueueAsync(queue, worker);
        }

        attempts.ToArray().ShouldBe([first, later, first, later]);
        (await db.GetDownloadStatusAsync(first)).ShouldBe(DownloadStatus.Stopped);
        (await db.GetDownloadStatusAsync(later)).ShouldBe(DownloadStatus.StorageError);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnSchedulerFailureAndRetryTask_WhenSchedulingFails()
    {
        // Arrange
        await SetupDatabase(58123, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var expectedTask = downloadTasks[0].Children[0];
        expectedTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(expectedTask.PlexServerId))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .SetupSequence(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("scheduler failure"))
            .ReturnsAsync(Result.Ok());

        // Act
        var firstResult = await Sut.CheckDownloadQueueServer(expectedTask.PlexServerId);
        var secondResult = await Sut.CheckDownloadQueueServer(expectedTask.PlexServerId);

        // Assert
        firstResult.IsFailed.ShouldBeTrue();
        firstResult.IsCancelled.ShouldBeFalse();
        firstResult.Errors.Count.ShouldBe(1);
        firstResult.ValueOrDefault.ShouldBeNull();
        secondResult.IsSuccess.ShouldBeTrue();
        secondResult.Errors.Count.ShouldBe(0);
        secondResult.Value.ShouldNotBeNull().Id.ShouldBe(expectedTask.Id);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(
                        It.Is<DownloadTaskKey>(key =>
                            key.Id == expectedTask.Id && key.PlexServerId == expectedTask.PlexServerId
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Exactly(2)
            );
    }

    [Test]
    public async Task ShouldReturnSchedulerCancellationAndRetryTask_WhenSchedulingIsCancelled()
    {
        // Arrange
        await SetupDatabase(58124, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var expectedTask = downloadTasks[0].Children[0];
        expectedTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(expectedTask.PlexServerId))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .SetupSequence(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultExtensions.TaskIsCancelled(nameof(IDownloadTaskScheduler.StartDownloadTaskJob)))
            .ReturnsAsync(Result.Ok());

        // Act
        var firstResult = await Sut.CheckDownloadQueueServer(expectedTask.PlexServerId);
        var secondResult = await Sut.CheckDownloadQueueServer(expectedTask.PlexServerId);

        // Assert
        firstResult.IsCancelled.ShouldBeTrue();
        firstResult.IsFailed.ShouldBeTrue();
        firstResult.Errors.Count.ShouldBe(1);
        firstResult.ValueOrDefault.ShouldBeNull();
        secondResult.IsSuccess.ShouldBeTrue();
        secondResult.Errors.Count.ShouldBe(0);
        secondResult.Value.ShouldNotBeNull().Id.ShouldBe(expectedTask.Id);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(
                        It.Is<DownloadTaskKey>(key =>
                            key.Id == expectedTask.Id && key.PlexServerId == expectedTask.PlexServerId
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Exactly(2)
            );
    }

    [Test]
    [Arguments(false, false, 0L)]
    [Arguments(false, true, 0L)]
    [Arguments(false, true, 1024L)]
    [Arguments(true, false, 0L)]
    [Arguments(true, true, 0L)]
    [Arguments(true, true, 1024L)]
    public async Task ShouldUseBaseDeadlineOnlyAfterProgress_WhenRetryIsInFlight(
        bool progressed,
        bool checkDuringTransfer,
        long initialDataReceived
    )
    {
        // Arrange
        await SetupDatabase(58131, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        if (initialDataReceived > 0)
            await db
                .DownloadTaskMovieFile.Where(x => x.Id == file.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.DataReceived, initialDataReceived), CancellationToken);
        await db.SetDownloadStatus(key, DownloadStatus.ServerUnreachable);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(file.PlexServerId)).ReturnsAsync([]);
        scheduler.Setup(x => x.StartDownloadTaskJob(key, It.IsAny<CancellationToken>())).ReturnOk();
        var queue = Sut;
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken)).Value.ShouldNotBeNull();
        _clock.Advance(TimeSpan.FromMinutes(1));
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken)).Value.ShouldNotBeNull();

        // Act
        await db.SetDownloadStatus(key, DownloadStatus.Downloading);
        if (progressed)
            await db
                .DownloadTaskMovieFile.Where(x => x.Id == file.Id)
                .ExecuteUpdateAsync(
                    x => x.SetProperty(y => y.DataReceived, y => y.DataReceived + 1),
                    CancellationToken
                );
        if (checkDuringTransfer)
            (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken)).IsFailed.ShouldBeTrue();
        await db.SetDownloadStatus(key, DownloadStatus.ServerUnreachable);

        // Assert
        _clock.Advance(TimeSpan.FromSeconds(progressed ? 59 : 119));
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken)).Value.ShouldBeNull();
        _clock.Advance(TimeSpan.FromSeconds(1));
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(file.Id);
        scheduler.Verify(x => x.StartDownloadTaskJob(key, It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Test]
    public async Task ShouldCapRepeatedFailuresAndResetAfterProgressOrManualRequeue()
    {
        // Arrange
        await SetupDatabase(58130, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.ServerUnreachable);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(file.PlexServerId))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(file.ToKey(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        var queue = Sut;

        // Act and assert: every interval blocks until its exact deadline, including at the cap.
        foreach (var minutes in new[] { 1, 2, 4, 8, 16, 30, 30 })
        {
            var started = await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken);
            started.Value.ShouldNotBeNull().Id.ShouldBe(file.Id);
            _clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            var blocked = await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken);
            blocked.Value.ShouldBeNull();
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == file.Id)
            .ExecuteUpdateAsync(
                update => update.SetProperty(x => x.DataReceived, x => x.DataReceived + 1),
                CancellationToken
            );
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(file.Id);
        _clock.Advance(TimeSpan.FromMinutes(1));
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(file.Id);
        await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.Queued);
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(file.Id);
        await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused);
        _clock.Advance(TimeSpan.FromHours(1));
        (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken)).Value.ShouldBeNull();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.StartDownloadTaskJob(file.ToKey(), It.IsAny<CancellationToken>()), Times.Exactly(10));
    }

    [Test]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.AutoPaused)]
    [Arguments(DownloadStatus.ServerUnreachable)]
    [Arguments(DownloadStatus.DownloadClientError)]
    [Arguments(DownloadStatus.Error)]
    [Arguments(DownloadStatus.StorageError)]
    public async Task ShouldResumeExactFileWithoutAnotherEvent_WhenRetryCooldownExpires(DownloadStatus retryStatus)
    {
        // Arrange
        await SetupDatabase(58125, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var root = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken)).Single();
        var file = root.Children.Single();
        var started = new ConcurrentQueue<DownloadTaskKey>();
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(root.PlexServerId))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(file.ToKey(), It.IsAny<CancellationToken>()))
            .Returns(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    started.Enqueue(key);
                    if (started.Count == 2)
                        resumed.TrySetResult();
                    return Task.FromResult(Result.Ok());
                }
            )
            .Verifiable(Times.Exactly(2));
        var queue = Sut;
        var first = await queue.CheckDownloadQueueServer(root.PlexServerId, CancellationToken);
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        first.Value.ShouldNotBeNull().Id.ShouldBe(file.Id);
        await IDbContext.SetDownloadStatus(file.ToKey(), retryStatus);
        (await IDbContext.GetDownloadTaskStatusAsync(file.ToKey(), CancellationToken)).ShouldBe(retryStatus);
        for (var repeat = 0; repeat < 3; repeat++)
        {
            var suppressed = await queue.CheckDownloadQueueServer(root.PlexServerId, CancellationToken);
            suppressed.IsSuccess.ShouldBeTrue();
            suppressed.Errors.Count.ShouldBe(0);
            suppressed.ValueOrDefault.ShouldBeNull();
        }
        using var workerCancellation = new CancellationTokenSource();

        // Act
        queue.Setup(workerCancellation.Token);
        try
        {
            var timer = await _clock.NextTimerAsync();
            timer.DueTime.ShouldBe(TimeSpan.FromSeconds(60));
            _clock.Advance(TimeSpan.FromSeconds(59));
            started.ToArray().ShouldBe([file.ToKey()]);
            _clock.Advance(TimeSpan.FromSeconds(1));
            timer.Fire();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await StopQueueAsync(queue, workerCancellation);
        }

        // Assert
        started.ToArray().ShouldBe([file.ToKey(), file.ToKey()]);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Exactly(2)
            );
    }

    [Test]
    [Arguments(DownloadStatus.ServerUnreachable, true)]
    [Arguments(DownloadStatus.SourceUnavailable, true)]
    [Arguments(DownloadStatus.ServerUnreachable, false)]
    [Arguments(DownloadStatus.DownloadClientError, false)]
    public async Task ShouldContinueWithoutAnotherEvent_WhenFailedJobOutlivesItsQueueCheck(
        DownloadStatus failure,
        bool hasWaitingFile
    )
    {
        // Arrange
        await SetupDatabase(58133, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = hasWaitingFile ? 2 : 1;
            config.MovieDownloadTasksCount = config.MovieCount;
        });
        var files = await IDbContext.DownloadTaskMovieFile.ToListAsync(CancellationToken);
        var serverId = files.Select(x => x.PlexServerId).Distinct().Single();
        using var cancellation = new CancellationTokenSource();
        var workerToken = cancellation.Token;
        var started = new ConcurrentQueue<DownloadTaskKey>();
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<DownloadTaskKey> active = [];
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync(() => active)
            .Verifiable(Times.Exactly(hasWaitingFile ? 4 : 5));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), workerToken))
            .Callback(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    started.Enqueue(key);
                    if (started.Count == 2)
                        resumed.TrySetResult();
                }
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));
        var queue = Sut;
        var first = await queue.CheckDownloadQueueServer(serverId, workerToken);
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        var failedKey = first.Value.ShouldNotBeNull().ToKey();
        var expected = hasWaitingFile ? files.Single(x => x.Id != failedKey.Id).ToKey() : failedKey;
        (await IDbContext.SetDownloadStatus(failedKey, failure, DownloadStatus.Queued)).ShouldBe(1);
        active.Add(failedKey);
        var deadline = _clock.GetUtcNow() + TimeSpan.FromMinutes(1);

        // Act: the listener sends one check. The failed job remains visible through the first wakeup.
        var check = await queue.CheckDownloadQueue([serverId], CancellationToken);
        var setup = queue.Setup(workerToken);
        try
        {
            var firstCheck = await _clock.NextTimerAsync();
            firstCheck.DueTime.ShouldBeGreaterThan(TimeSpan.Zero);
            _clock.Advance(firstCheck.DueTime);
            firstCheck.Fire();
            var secondCheck = await _clock.NextTimerAsync();
            secondCheck.DueTime.ShouldBeGreaterThan(TimeSpan.Zero);
            started.ToArray().ShouldBe([failedKey]);
            active.Clear();
            _clock.Advance(secondCheck.DueTime);
            _clock.GetUtcNow().ShouldBeLessThan(deadline);
            secondCheck.Fire();
            if (!hasWaitingFile)
            {
                var cooldown = await _clock.NextTimerAsync();
                started.ToArray().ShouldBe([failedKey]);
                cooldown.DueTime.ShouldBe(deadline - _clock.GetUtcNow());
                _clock.Advance(cooldown.DueTime);
                cooldown.Fire();
            }
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await StopQueueAsync(queue, cancellation);
        }

        // Assert
        check.IsSuccess.ShouldBeTrue();
        check.Errors.Count.ShouldBe(0);
        setup.IsSuccess.ShouldBeTrue();
        setup.Errors.Count.ShouldBe(0);
        started.ToArray().ShouldBe([failedKey, expected]);
        (await IDbContext.GetDownloadTaskStatusAsync(failedKey, CancellationToken)).ShouldBe(failure);
        scheduler.Verify();
    }

    [Test]
    [Arguments(100)]
    [Arguments(0)]
    [Arguments(-100)]
    public async Task ShouldKeepOnlyFutureRetryDeadlines_WhenAnotherCheckSeesTheFinishingJob(int remainingMs)
    {
        // Arrange
        await SetupDatabase(58134, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var key = (await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        using var cancellation = new CancellationTokenSource();
        var workerToken = cancellation.Token;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        var checks = 0;
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .ReturnsAsync(() => ++checks == 3 ? [key] : [])
            .Verifiable(Times.Exactly(4));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, workerToken))
            .Callback(() => started.TrySetResult())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var queue = Sut;
        var first = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        first.Value.ShouldNotBeNull().ToKey().ShouldBe(key);
        (await IDbContext.SetDownloadStatus(key, DownloadStatus.ServerUnreachable, DownloadStatus.Queued)).ShouldBe(1);
        var waiting = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        waiting.IsSuccess.ShouldBeTrue();
        waiting.Errors.Count.ShouldBe(0);
        waiting.Value.ShouldBeNull();
        var remaining = TimeSpan.FromMilliseconds(remainingMs);
        _clock.Advance(TimeSpan.FromMinutes(1) - remaining);

        // Act
        var blocked = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        var setup = queue.Setup(workerToken);
        try
        {
            var timer = await _clock.NextTimerAsync();
            timer.DueTime.ShouldBe(remainingMs > 0 ? remaining : TimeSpan.FromSeconds(1));
            _clock.Advance(timer.DueTime);
            timer.Fire();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await StopQueueAsync(queue, cancellation);
        }

        // Assert
        blocked.IsFailed.ShouldBeTrue();
        blocked.Errors.Count.ShouldBe(1);
        blocked.ValueOrDefault.ShouldBeNull();
        setup.IsSuccess.ShouldBeTrue();
        setup.Errors.Count.ShouldBe(0);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldStartIndependentTraceAndKeepOnlyAccountIdentity_WhenCooldownSchedulesRetry()
    {
        // Arrange
        const string identity = "5e2c5c48-aa0f-4f21-8c65-94e72b2bd389";
        const string session = "0197af2c-8533-71b3-a351-80da30db084a";
        await SetupDatabase(58132, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var root = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken)).Single();
        var file = root.Children.Single();
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var key = file.ToKey();
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        var sourceReference = source;
        using var listener = new ActivityListener();
        listener.ShouldListenTo = candidate => ReferenceEquals(candidate, sourceReference);
        listener.Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        ActivitySource.AddActivityListener(listener);
        var user = Mock.Mock<IUserService>();
        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(identity).Verifiable(Times.Once());
        var client = Mock.Mock<IPostHogClient>();
        client
            .Setup(x =>
                x.Capture(
                    identity,
                    TelemetryProtocol.ProfileEvent,
                    It.IsAny<Dictionary<string, object>>(),
                    null,
                    null,
                    null
                )
            )
            .Returns(true)
            .Verifiable(Times.Once());
        using var telemetry = new Telemetry(
            client.Object,
            new MockAppBuildInfo
            {
                TelemetryHost = "https://telemetry.example.test",
                TelemetryProjectToken = "phc_test",
            },
            new MockAppRuntimeInfo(),
            user.Object,
            source,
            new UserSettings()
        );
        await telemetry.InitializeAsync();
        using var cancellation = new CancellationTokenSource();
        var workerToken = cancellation.Token;
        var attempts = new ConcurrentQueue<Activity?>();
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(root.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(3));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, workerToken))
            .Returns(() =>
            {
                attempts.Enqueue(Activity.Current);
                if (attempts.Count == 1)
                    return Task.FromResult(Result.Ok());

                resumed.TrySetResult();
                return Task.FromResult(Result.Fail("cooldown retry probe"));
            })
            .Verifiable(Times.Exactly(2));
        var queue = new DownloadQueue(
            Log,
            Mock.Container.Resolve<IReaparrDbContextFactory>(),
            scheduler.Object,
            Mock.Container.Resolve<DownloadAdmission>(),
            Mock.Container.Resolve<IServerDownloadCalendar>(),
            Mock.Container.Resolve<ICommandExecutor>(),
            _clock,
            telemetry
        );
        using var capture = TestCorrelator.CreateContext();
        using var request = new Activity("request")
            .SetParentId(
                ActivityTraceId.CreateFromString("0123456789abcdef0123456789abcdef"),
                ActivitySpanId.CreateFromString("0123456789abcdef")
            )
            .Start();
        request.SetTag(TelemetryProtocol.SessionIdTag, session);

        // Act: the first check starts the cooldown, the second arms the timer. No third request is sent.
        var first = await queue.CheckDownloadQueue([root.PlexServerId], CancellationToken);
        var blocked = await queue.CheckDownloadQueue([root.PlexServerId], CancellationToken);
        request.Stop();
        using var worker = new Activity("worker setup").Start();
        worker.SetTag(TelemetryProtocol.SessionIdTag, "unrelated worker session");
        var setup = queue.Setup(workerToken);
        try
        {
            var timer = await _clock.NextTimerAsync();
            attempts.Count.ShouldBe(1);
            timer.DueTime.ShouldBe(TimeSpan.FromSeconds(60));
            _clock.Advance(timer.DueTime);
            timer.Fire();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await StopQueueAsync(queue, cancellation);
        }

        // Assert
        foreach (var result in new[] { first, blocked, setup })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
        }
        var checks = attempts.ToArray();
        checks.Length.ShouldBe(2);
        var initial = checks[0].ShouldNotBeNull();
        initial.ParentSpanId.ShouldBe(request.SpanId);
        initial.TraceId.ShouldBe(request.TraceId);
        initial.GetTagItem(TelemetryProtocol.SessionIdTag).ShouldBe(session);
        var retry = checks[1].ShouldNotBeNull();
        retry.Kind.ShouldBe(ActivityKind.Consumer);
        retry.ParentSpanId.ShouldBe(default(ActivitySpanId));
        retry.TraceId.ShouldNotBe(request.TraceId);
        retry.TraceId.ShouldNotBe(worker.TraceId);
        retry.GetTagItem(TelemetryProtocol.DistinctIdTag).ShouldBe(identity);
        retry.GetTagItem(TelemetryProtocol.SessionIdTag).ShouldBeNull();
        var warning = TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Single(item =>
                item.MessageTemplate.Text == "cooldown retry probe"
                && item.Level == Serilog.Events.LogEventLevel.Warning
            );
        warning.TraceId.ShouldBe(retry.TraceId);
        warning.SpanId.ShouldBe(retry.SpanId);
        warning.GetStringProperty(TelemetryProtocol.DistinctIdTag).ShouldBe(identity);
        warning
            .Properties[TelemetryProtocol.SessionIdTag]
            .ShouldBeOfType<Serilog.Events.ScalarValue>()
            .Value.ShouldBeNull();
        scheduler.Verify();
        client.Verify();
        user.Verify();
    }

    [Test]
    [Arguments("paused")]
    [Arguments("disabled")]
    [Arguments("task stopped")]
    [Arguments("authentication rejected")]
    [Arguments("shutdown")]
    public async Task ShouldNotRetryStorageError_WhenTaskOrServerIsStoppedBeforeCooldownExpires(string stopReason)
    {
        // Arrange
        await SetupDatabase(58126, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken))
            .Single()
            .Children.Single();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(file.PlexServerId))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(file.ToKey(), It.IsAny<CancellationToken>()))
            .ReturnOk()
            .Verifiable(Times.Once());
        var queue = Sut;
        var first = await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken);
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        first.Value.ShouldNotBeNull().Id.ShouldBe(file.Id);
        await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.StorageError);
        var suppressed = await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken);
        suppressed.IsSuccess.ShouldBeTrue();
        suppressed.Errors.Count.ShouldBe(0);
        suppressed.ValueOrDefault.ShouldBeNull();
        using var workerCancellation = new CancellationTokenSource();
        queue.Setup(workerCancellation.Token);
        var timer = await _clock.NextTimerAsync();
        if (stopReason == "paused")
            await IDbContext.PlexServers.ExecuteUpdateAsync(
                update => update.SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            );
        if (stopReason == "disabled")
            await IDbContext.PlexServers.ExecuteUpdateAsync(
                update => update.SetProperty(x => x.IsEnabled, false),
                CancellationToken
            );
        if (stopReason == "task stopped")
            await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.Stopped);
        if (stopReason == "authentication rejected")
            await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.AuthError);
        _clock.DrainTimeReads();

        // Act
        try
        {
            if (stopReason == "shutdown")
                await StopQueueAsync(queue, workerCancellation);
            _clock.Advance(TimeSpan.FromSeconds(60));
            timer.Fire();
            if (stopReason != "shutdown")
            {
                await _clock.NextTimeReadAsync();
                await _clock.NextTimeReadAsync();
            }
        }
        finally
        {
            await StopQueueAsync(queue, workerCancellation);
        }

        // Assert
        await timer.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldWakeEachServerAtItsOwnDeadline_WhenCooldownsExpireAtDifferentTimes()
    {
        // Arrange
        await SetupDatabase(58127, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        var context = IDbContext;
        var roots = await context
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var otherLibrary = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.Movie && x.PlexServerId != roots[0].PlexServerId,
            CancellationToken
        );
        new List<DownloadTaskMovie> { roots[1] }.SetRelationshipIds(otherLibrary.PlexServerId, otherLibrary.Id);
        await context.SaveChangesAsync(CancellationToken);
        var files = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken))
            .SelectMany(x => x.Children)
            .OrderBy(x => x.PlexServerId)
            .ToArray();
        files.Select(x => x.PlexServerId).Distinct().Count().ShouldBe(2);
        files.Length.ShouldBe(2);
        var started = new ConcurrentQueue<DownloadTaskKey>();
        var allResumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .Returns(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    started.Enqueue(key);
                    if (started.Count == 4)
                        allResumed.TrySetResult();
                    return Task.FromResult(Result.Ok());
                }
            )
            .Verifiable(Times.Exactly(4));
        var queue = Sut;
        (await queue.CheckDownloadQueueServer(files[0].PlexServerId, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(files[0].Id);
        _clock.Advance(TimeSpan.FromSeconds(20));
        (await queue.CheckDownloadQueueServer(files[1].PlexServerId, CancellationToken))
            .Value.ShouldNotBeNull()
            .Id.ShouldBe(files[1].Id);
        foreach (var file in files)
            (await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken)).ValueOrDefault.ShouldBeNull();
        using var workerCancellation = new CancellationTokenSource();

        // Act
        queue.Setup(workerCancellation.Token);
        try
        {
            var firstTimer = await _clock.NextTimerAsync();
            firstTimer.DueTime.ShouldBe(TimeSpan.FromSeconds(40));
            _clock.Advance(TimeSpan.FromSeconds(40));
            firstTimer.Fire();
            var secondTimer = await _clock.NextTimerAsync();
            started.ToArray().ShouldBe([files[0].ToKey(), files[1].ToKey(), files[0].ToKey()]);
            secondTimer.DueTime.ShouldBe(TimeSpan.FromSeconds(20));
            _clock.Advance(TimeSpan.FromSeconds(20));
            secondTimer.Fire();
            await allResumed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await StopQueueAsync(queue, workerCancellation);
        }

        // Assert
        started.ToArray().ShouldBe([files[0].ToKey(), files[1].ToKey(), files[0].ToKey(), files[1].ToKey()]);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
    }

    [Test]
    public async Task ShouldResumeRefreshedFileWithoutAnotherEvent_WhenRestartPublishesDuringCooldown()
    {
        // Arrange
        await SetupDatabase(58128, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var root = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken)).Single();
        var file = root.Children.Single();
        var source = await IDbContext.PlexMovieData.Include(x => x.PlexMovie).SingleAsync(CancellationToken);
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == file.Id)
            .ExecuteUpdateAsync(
                update =>
                    update
                        .SetProperty(x => x.PlexApiMediaId, source.PlexApiMediaId)
                        .SetProperty(x => x.PlexApiPartId, source.PlexApiPartId)
                        .SetProperty(x => x.PlexApiRatingKey, source.PlexMovie!.PlexApiRatingKey)
                        .SetProperty(x => x.Title, "previous.mkv")
                        .SetProperty(x => x.DataReceived, 123),
                CancellationToken
            );
        var started = new ConcurrentQueue<DownloadTaskKey>();
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(file.PlexServerId))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(file.ToKey(), It.IsAny<CancellationToken>()))
            .Returns(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    started.Enqueue(key);
                    if (started.Count == 2)
                        resumed.TrySetResult();
                    return Task.FromResult(Result.Ok());
                }
            )
            .Verifiable(Times.Exactly(2));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<StopDownloadTaskCommand>(command => command.DownloadTaskGuid == file.Id),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        var queue = Sut;
        var queueHandler = new CheckDownloadQueueHandler(queue);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(notification =>
                        notification.PlexServerIds.SequenceEqual(new[] { file.PlexServerId })
                    ),
                    CancellationToken.None
                )
            )
            .Returns(
                (CheckDownloadQueueEvent notification, CancellationToken token) =>
                    queueHandler.HandleAsync(notification, token)
            )
            .Verifiable(Times.Once());
        var initial = await queue.CheckDownloadQueueServer(file.PlexServerId, CancellationToken);
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.Count.ShouldBe(0);
        initial.Value.ShouldNotBeNull().Id.ShouldBe(file.Id);
        (await IDbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.Stopped, DownloadStatus.Queued)).ShouldBe(1);
        using var workerCancellation = new CancellationTokenSource();
        queue.Setup(workerCancellation.Token);

        // Act
        Result restarted;
        try
        {
            var idleCleanupTimer = await _clock.NextTimerAsync();
            restarted = await Mock.Create<RestartDownloadTaskCommandHandler>(
                    TypedParameter.From<IDownloadTaskUpdateDispatcher>(dispatcher)
                )
                .ExecuteAsync(new RestartDownloadTaskCommand(root.Id), CancellationToken);
            await idleCleanupTimer.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var timer = await _clock.NextTimerAsync();
            timer.DueTime.ShouldBe(TimeSpan.FromSeconds(60));
            var refreshed = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
            (refreshed.Id, refreshed.DownloadStatus, refreshed.DataReceived, refreshed.FileLocationUrl).ShouldBe(
                (file.Id, DownloadStatus.Queued, 0L, source.Key)
            );
            started.ToArray().ShouldBe([file.ToKey()]);
            _clock.Advance(TimeSpan.FromSeconds(60));
            timer.Fire();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await StopQueueAsync(queue, workerCancellation);
        }

        // Assert
        restarted.IsSuccess.ShouldBeTrue();
        restarted.Errors.Count.ShouldBe(0);
        (await IDbContext.GetDownloadStatusAsync(root.ToKey())).ShouldBe(DownloadStatus.Queued);
        started.ToArray().ShouldBe([file.ToKey(), file.ToKey()]);
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSweepExpiredCooldownForCompletedOrDeletedTask_AndRetainLaterCooldown(
        bool deleteHistoricalTask
    )
    {
        // Arrange
        await SetupDatabase(58129, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        var queue = Sut;
        var firstResult = await queue.CheckDownloadQueueServer(1, CancellationToken);
        firstResult.IsSuccess.ShouldBeTrue();
        var historicalTaskId = firstResult.Value.ShouldNotBeNull().Id;
        _clock.Advance(TimeSpan.FromSeconds(20));
        var secondResult = await queue.CheckDownloadQueueServer(1, CancellationToken);
        secondResult.IsSuccess.ShouldBeTrue();
        var retainedTaskId = secondResult.Value.ShouldNotBeNull().Id;
        retainedTaskId.ShouldNotBe(historicalTaskId);

        if (deleteHistoricalTask)
        {
            await IDbContext
                .DownloadTaskMovieFile.Where(x => x.Id == historicalTaskId)
                .ExecuteDeleteAsync(CancellationToken);
        }
        else
        {
            await IDbContext
                .DownloadTaskMovieFile.Where(x => x.Id == historicalTaskId)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(x => x.DownloadStatus, DownloadStatus.DownloadFinished),
                    CancellationToken
                );
        }

        var retryCooldownUntil =
            (ConcurrentDictionary<Guid, DateTimeOffset>)
                typeof(DownloadQueue)
                    .GetField(
                        "_retryCooldownUntil",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(queue)!;
        retryCooldownUntil.Keys.Order().ShouldBe(new[] { historicalTaskId, retainedTaskId }.Order());
        using var workerCancellation = new CancellationTokenSource();

        // Act
        queue.Setup(workerCancellation.Token);
        try
        {
            var firstTimer = await _clock.NextTimerAsync();
            firstTimer.DueTime.ShouldBe(TimeSpan.FromSeconds(40));
            _clock.Advance(TimeSpan.FromSeconds(40));
            firstTimer.Fire();
            var secondTimer = await _clock.NextTimerAsync();
            secondTimer.DueTime.ShouldBe(TimeSpan.FromSeconds(20));
            retryCooldownUntil.Keys.ShouldBe([retainedTaskId]);
            _clock.Advance(TimeSpan.FromSeconds(19));
            retryCooldownUntil.Keys.ShouldBe([retainedTaskId]);
        }
        finally
        {
            await StopQueueAsync(queue, workerCancellation);
        }

        // Assert
        retryCooldownUntil.Keys.ShouldBe([retainedTaskId]);
    }

    private static async Task StopQueueAsync(DownloadQueue queue, CancellationTokenSource cancellation)
    {
        await cancellation.CancelAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await queue.WaitForShutdownAsync(timeout.Token);
    }

    private sealed class RetryClock : TimeProvider
    {
        private long _ticks = DateTimeOffset.UnixEpoch.Ticks;
        private readonly Channel<PendingTimer> _timers = Channel.CreateUnbounded<PendingTimer>();
        private readonly Channel<long> _timeReads = Channel.CreateUnbounded<long>();

        public override DateTimeOffset GetUtcNow()
        {
            var ticks = Interlocked.Read(ref _ticks);
            _timeReads.Writer.TryWrite(ticks);
            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new PendingTimer(callback, state, dueTime);
            _timers.Writer.TryWrite(timer);
            return timer;
        }

        public void Advance(TimeSpan elapsed) => Interlocked.Add(ref _ticks, elapsed.Ticks);

        public Task<PendingTimer> NextTimerAsync() =>
            _timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public Task<long> NextTimeReadAsync() =>
            _timeReads.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public void DrainTimeReads()
        {
            while (_timeReads.Reader.TryRead(out _)) { }
        }
    }

    private sealed class PendingTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
    {
        public TimeSpan DueTime { get; } = dueTime;
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => Disposed.TrySetResult();

        public ValueTask DisposeAsync()
        {
            Disposed.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
