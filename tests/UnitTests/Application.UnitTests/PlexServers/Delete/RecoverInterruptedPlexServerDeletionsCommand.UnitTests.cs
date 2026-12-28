using Quartz;

namespace Reaparr.Application.UnitTests;

public class RecoverInterruptedPlexServerDeletionsCommandUnitTests
    : BaseCommandUnitTest<RecoverInterruptedPlexServerDeletionsCommand>
{
    [Test]
    public async Task ShouldReplaceOnlyInterruptedDeletionJobs_WhenClaimsIncludeDisabledAndUnscheduledServers()
    {
        // Arrange
        await SetupDatabase(91320, config => config.PlexServerCount = 4);
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(4);
        servers.ShouldAllBe(x => x.DeletionState == PlexServerDeletionState.Active);
        var pending = servers[1];
        var deleting = servers[3];
        PlexServer[] interrupted = [pending, deleting];
        pending.DeletionState = PlexServerDeletionState.Pending;
        pending.IsEnabled = false;
        servers[2].DeletionState = PlexServerDeletionState.Failed;
        deleting.DeletionState = PlexServerDeletionState.Deleting;
        await db.SaveChangesAsync(CancellationToken);
        var expected = servers.Select(x => (x.Id, x.Name, x.IsEnabled, x.DeletionState)).ToArray();
        var scheduler = Mock.Mock<IScheduler>();
        foreach (var server in interrupted)
        {
            var key = DeletePlexServerJob.GetJobKey(server.Id);
            var payload = new DeletePlexServerJobUpdateDTO(server.Id, ServerName: server.Name);
            var sequence = new MockSequence();
            scheduler
                .InSequence(sequence)
                .Setup(x => x.DeleteJob(key, CancellationToken))
                .ReturnsAsync(server.Id == deleting.Id);
            scheduler.InSequence(sequence).Setup(x => x.Exists(key, CancellationToken)).ReturnsAsync(false);
            scheduler
                .InSequence(sequence)
                .Setup(x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job => job.Key.Equals(key)),
                        It.Is<ITrigger>(trigger => trigger.JobKey.Equals(key)),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    )
                )
                .Callback<IJobDetail, ITrigger, ScheduleJobOptions, CancellationToken>(
                    (job, trigger, _, _) =>
                    {
                        job.JobType.ShouldBe(typeof(DeletePlexServerJob));
                        job.RequestsRecovery.ShouldBeTrue();
                        job.ConcurrentExecutionDisallowed.ShouldBeTrue();
                        job.JobDataMap.GetPayload<DeletePlexServerJobUpdateDTO>().ShouldBe(payload);
                        trigger.Key.ShouldBe(new TriggerKey(key.Name, key.Group));
                        trigger.ShouldBeAssignableTo<ISimpleTrigger>().RepeatCount.ShouldBe(0);
                    }
                )
                .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UnixEpoch));
        }

        // Act
        var result = await TestHandlerExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        foreach (var server in interrupted)
        {
            var key = DeletePlexServerJob.GetJobKey(server.Id);
            scheduler.Verify(x => x.DeleteJob(key, CancellationToken), Times.Once());
            scheduler.Verify(x => x.Exists(key, CancellationToken), Times.Once());
            scheduler.Verify(
                x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job => job.Key.Equals(key)),
                        It.Is<ITrigger>(trigger => trigger.JobKey.Equals(key)),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    ),
                Times.Once()
            );
        }
        scheduler.VerifyNoOtherCalls();
        using var persisted = IDbContext;
        (await persisted.PlexServers.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.Id, x.Name, x.IsEnabled, x.DeletionState))
            .ShouldBe(expected);
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(false, true)]
    public async Task ShouldRetainDeletionClaim_WhenReplacementIsBlockedOrRejected(bool staleKey, bool cancelled)
    {
        // Arrange
        await SetupDatabase(91321, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var server = await db.PlexServers.AsTracking().SingleAsync(CancellationToken);
        server.DeletionState = PlexServerDeletionState.Deleting;
        await db.SaveChangesAsync(CancellationToken);
        var key = DeletePlexServerJob.GetJobKey(server.Id);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.DeleteJob(key, CancellationToken)).ReturnsAsync(!staleKey);
        scheduler.Setup(x => x.Exists(key, CancellationToken)).ReturnsAsync(staleKey);
        Exception error = cancelled
            ? new OperationCanceledException("startup stopped")
            : new SchedulerException("unavailable");
        if (!staleKey)
            scheduler
                .Setup(x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job => job.Key.Equals(key)),
                        It.Is<ITrigger>(trigger => trigger.JobKey.Equals(key)),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    )
                )
                .Throws(error);

        // Act
        var result = await TestHandlerExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        if (staleKey)
            result.Errors.Single().Message.ShouldBe($"Could not replace the deletion job for server {server.Id}.");
        else
            result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(error);
        scheduler.Verify(x => x.DeleteJob(key, CancellationToken), Times.Once());
        scheduler.Verify(x => x.Exists(key, CancellationToken), Times.Once());
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => job.Key.Equals(key)),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(key)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                ),
            staleKey ? Times.Never() : Times.Once()
        );
        scheduler.VerifyNoOtherCalls();
        using var persisted = IDbContext;
        var retained = await persisted.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken);
        (retained.Id, retained.DeletionState).ShouldBe((server.Id, PlexServerDeletionState.Deleting));
    }

    [Test]
    public async Task ShouldReturnSuccessWithoutScheduling_WhenNoInterruptedDeletionsExist()
    {
        // Arrange
        await SetupDatabase(91322, config => config.PlexServerCount = 2);
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(2);
        servers.ShouldAllBe(x => x.DeletionState == PlexServerDeletionState.Active);
        servers[1].DeletionState = PlexServerDeletionState.Failed;
        await db.SaveChangesAsync(CancellationToken);
        var scheduler = Mock.Mock<IScheduler>();

        // Act
        var result = await TestHandlerExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        scheduler.Verify(x => x.DeleteJob(It.IsAny<JobKey>(), CancellationToken), Times.Never());
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                ),
            Times.Never()
        );
        scheduler.VerifyNoOtherCalls();
        using var persisted = IDbContext;
        (
            await persisted
                .PlexServers.IgnoreQueryFilters()
                .OrderBy(x => x.Id)
                .Select(x => x.DeletionState)
                .ToListAsync(CancellationToken)
        ).ShouldBe([PlexServerDeletionState.Active, PlexServerDeletionState.Failed]);
    }

    [Test]
    [Arguments(1, false)]
    [Arguments(2, false)]
    [Arguments(2, true)]
    public async Task ShouldStopRecoveryAndRetainAllClaims_WhenAReplacementFailsAmongSeveralServers(
        int failAt,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(91323, config => config.PlexServerCount = 5);
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers[0].DeletionState = PlexServerDeletionState.Deleting;
        servers[1].DeletionState = PlexServerDeletionState.Pending;
        servers[1].IsEnabled = false;
        servers[2].DeletionState = PlexServerDeletionState.Deleting;
        servers[3].DeletionState = PlexServerDeletionState.Failed;
        await db.SaveChangesAsync(CancellationToken);
        var expected = servers.Select(x => (x.Id, x.Name, x.IsEnabled, x.DeletionState)).ToArray();
        var keys = servers.Take(3).Select(x => DeletePlexServerJob.GetJobKey(x.Id)).ToArray();
        var attempted = new List<JobKey>();
        Exception failure = cancelled
            ? new OperationCanceledException("startup stopped")
            : new SchedulerException("unavailable");
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.DeleteJob(It.Is<JobKey>(k => keys.Any(key => key.Equals(k))), CancellationToken))
            .ReturnsAsync(true);
        scheduler
            .Setup(x => x.Exists(It.Is<JobKey>(k => keys.Any(key => key.Equals(k))), CancellationToken))
            .ReturnsAsync(false);
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => keys.Any(key => key.Equals(job.Key))),
                    It.Is<ITrigger>(trigger => keys.Any(key => key.Equals(trigger.JobKey))),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns<IJobDetail, ITrigger, ScheduleJobOptions, CancellationToken>(
                (job, trigger, _, _) =>
                {
                    trigger.JobKey.ShouldBe(job.Key);
                    attempted.Add(job.Key);
                    if (attempted.Count == failAt)
                        throw failure;
                    return new ValueTask<DateTimeOffset>(DateTimeOffset.UnixEpoch);
                }
            );

        // Act
        var result = await TestHandlerExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        attempted.Count.ShouldBe(failAt);
        attempted.Distinct().Count().ShouldBe(failAt);
        foreach (var key in attempted)
        {
            keys.ShouldContain(key);
            scheduler.Verify(x => x.DeleteJob(key, CancellationToken), Times.Once());
            scheduler.Verify(x => x.Exists(key, CancellationToken), Times.Once());
            scheduler.Verify(
                x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job => job.Key == key),
                        It.Is<ITrigger>(trigger => trigger.JobKey == key),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    ),
                Times.Once()
            );
        }
        scheduler.VerifyNoOtherCalls();
        using var persisted = IDbContext;
        (await persisted.PlexServers.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.Id, x.Name, x.IsEnabled, x.DeletionState))
            .ShouldBe(expected);
    }
}
