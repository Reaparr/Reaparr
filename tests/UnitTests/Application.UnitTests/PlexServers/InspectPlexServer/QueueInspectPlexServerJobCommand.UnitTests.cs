using Quartz;

namespace Reaparr.Application.UnitTests;

public class QueueInspectPlexServerJobCommandUnitTests : BaseCommandUnitTest<QueueInspectPlexServerJobCommand>
{
    [Test]
    [Arguments(false, JobStatus.Completed)]
    [Arguments(true, JobStatus.Completed)]
    [Arguments(true, JobStatus.Failed)]
    [Arguments(true, JobStatus.Cancelled)]
    public async Task ShouldScheduleOnlyRemainingServers_WhenAnInspectionIsAlreadyExecuting(
        bool includeNew,
        JobStatus outcome
    )
    {
        // Arrange
        await SetupDatabase(90007, config => config.PlexServerCount = 2);
        using var db = IDbContext;
        var ids = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var activeId = ids[0];
        var otherId = ids[1];
        var active = InspectPlexServerJob.GetJobKey(activeId);
        var other = InspectPlexServerJob.GetJobKey(otherId);
        var fire = new FireInstance(
            "active",
            new TriggerKey(active.Name, active.Group),
            active,
            "node",
            FireInstanceState.Executing,
            DateTimeOffset.UnixEpoch,
            null,
            null
        );
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>())).ReturnsAsync("node");
        scheduler.Setup(x => x.Exists(It.IsAny<JobKey>(), CancellationToken)).ReturnsAsync(false);
        scheduler
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([fire], false));
        var admission = scheduler.Setup(x =>
            x.ScheduleJob(
                It.IsAny<IJobDetail>(),
                It.IsAny<ITrigger>(),
                It.IsAny<ScheduleJobOptions>(),
                CancellationToken
            )
        );
        Exception? error = outcome switch
        {
            JobStatus.Failed => new SchedulerException("Unavailable scheduler"),
            JobStatus.Cancelled => new OperationCanceledException("Inspection cancelled"),
            _ => null,
        };
        if (error is not null)
            admission.Throws(error);
        else
            admission.ReturnsAsync(DateTimeOffset.UnixEpoch);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueInspectPlexServerJobCommand(includeNew ? ids : [ids[0]]));

        // Assert
        result.IsSuccess.ShouldBe(error is null);
        result.IsCancelled.ShouldBe(outcome == JobStatus.Cancelled);
        if (error is null)
            result.Errors.Count.ShouldBe(0);
        else
            result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(error);
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key == other
                        && job.JobType == typeof(InspectPlexServerJob)
                        && job.ConcurrentExecutionDisallowed
                        && job.RequestsRecovery
                        && job.JobDataMap.GetPayload<InspectPlexServerJobPayload>()!
                            .PlexServerIds.SequenceEqual(new[] { otherId })
                    ),
                    It.Is<ITrigger>(trigger =>
                        trigger.JobKey == other && trigger.Key == new TriggerKey(other.Name, other.Group)
                    ),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                ),
            includeNew ? Times.Once : Times.Never
        );
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                ),
            includeNew ? Times.Once : Times.Never
        );
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldOnlyAcceptLiveInspection_WhenAnotherRequestAdmitsTheSameKey(bool skipped, bool live)
    {
        // Arrange
        await SetupDatabase(90011, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var key = InspectPlexServerJob.GetJobKey(serverId);
        var trigger = new TriggerKey(key.Name, key.Group);
        var conflict = new ObjectAlreadyExistsException("Inspection already stored");
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.GetSchedulerInstanceId(CancellationToken)).ReturnsAsync("node");
        scheduler
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([], false));
        var checks = 0;
        scheduler.Setup(x => x.Exists(key, CancellationToken)).ReturnsAsync(() => ++checks >= (skipped ? 2 : 3));
        var header = new TriggerHeader(
            trigger,
            key,
            null,
            "SIMPLE",
            live ? TriggerState.Normal : TriggerState.Complete,
            DateTimeOffset.UnixEpoch,
            null,
            null,
            null,
            null,
            5,
            null,
            null,
            0
        );
        scheduler
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(q => q.Job == key), CancellationToken))
            .ReturnsAsync(new PagedResult<TriggerHeader>([header], false))
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key == key
                        && job.JobDataMap.GetPayload<InspectPlexServerJobPayload>()!
                            .PlexServerIds.SequenceEqual(new[] { serverId })
                    ),
                    It.Is<ITrigger>(t => t.JobKey == key && t.Key == trigger),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .ThrowsAsync(conflict)
            .Verifiable(skipped ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new QueueInspectPlexServerJobCommand([serverId]));

        // Assert
        result.IsSuccess.ShouldBe(live);
        result.IsCancelled.ShouldBeFalse();
        if (live)
            result.Errors.ShouldBeEmpty();
        else if (skipped)
            result.Errors.Single().Message.ShouldContain(key.ToString());
        else
            result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(conflict);
        scheduler.Verify();
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                ),
            skipped ? Times.Never() : Times.Once()
        );
        scheduler.Verify(x => x.DeleteJob(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepBothErrorsAndScheduleHealthyServer_WhenInspectionsFailAndCancelInOneBatch(
        bool lookupFails
    )
    {
        // Arrange
        await SetupDatabase(90012, config => config.PlexServerCount = 3);
        using var db = IDbContext;
        var ids = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        ids.Count.ShouldBe(3);
        Exception failure = lookupFails
            ? new SchedulerException("Inspection lookup failed")
            : new ObjectAlreadyExistsException("Competing inspection is no longer live");
        var cancellation = new OperationCanceledException("Inspection cancelled");
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.GetSchedulerInstanceId(CancellationToken)).ReturnsAsync("node");
        scheduler.Setup(x => x.Exists(It.IsAny<JobKey>(), CancellationToken)).ReturnsAsync(false);
        scheduler
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([], false));
        foreach (var id in ids)
        {
            var key = InspectPlexServerJob.GetJobKey(id);
            if (lookupFails && id == ids[0])
            {
                scheduler.SetupSequence(x => x.Exists(key, CancellationToken)).ReturnsAsync(false).ThrowsAsync(failure);
                continue;
            }
            var schedule = scheduler.Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key == key
                        && job.JobDataMap.GetPayload<InspectPlexServerJobPayload>()!
                            .PlexServerIds.SequenceEqual(new[] { id })
                    ),
                    It.Is<ITrigger>(trigger => trigger.JobKey == key),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            );
            if (id == ids[0])
                schedule.ThrowsAsync(failure).Verifiable(Times.Once());
            else if (id == ids[1])
                schedule.ThrowsAsync(cancellation).Verifiable(Times.Once());
            else
                schedule.ReturnsAsync(DateTimeOffset.UnixEpoch).Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new QueueInspectPlexServerJobCommand(ids));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        var exceptions = result.Errors.Select(x => x.ShouldBeOfType<ExceptionalError>().Exception).ToList();
        exceptions.ShouldContain(failure);
        exceptions.ShouldContain(cancellation);
        scheduler.Verify();
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                ),
            Times.Exactly(lookupFails ? 2 : 3)
        );
    }

    [Test]
    public async Task ShouldRejectEmptySelectionBeforeScheduling_WhenNoServerIdsAreSupplied()
    {
        // Arrange
        var command = new QueueInspectPlexServerJobCommand([]);

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenNoRequestedServerExists()
    {
        // Arrange
        await SetupDatabase(90008, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueInspectPlexServerJobCommand([serverId + 1]));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnBadRequest_WhenAllRequestedServersAreDisabled()
    {
        // Arrange
        await SetupDatabase(90009, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        await db.PlexServers.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueInspectPlexServerJobCommand([serverId]));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldScheduleOnlyEnabledServers_WhenBatchContainsDisabledAndMissingServers()
    {
        // Arrange
        await SetupDatabase(90010, config => config.PlexServerCount = 2);
        using var db = IDbContext;
        var ids = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var disabledId = ids[0];
        var enabledId = ids[1];
        await db
            .PlexServers.Where(x => x.Id == disabledId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);

        var enabledKey = InspectPlexServerJob.GetJobKey(enabledId);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>())).ReturnsAsync("node");
        scheduler.Setup(x => x.Exists(It.IsAny<JobKey>(), CancellationToken)).ReturnsAsync(false);
        scheduler
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([], false));
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .ReturnsAsync(DateTimeOffset.UnixEpoch);

        // Act
        var result = await TestHandlerExecuteAsync(
            new QueueInspectPlexServerJobCommand([disabledId, enabledId, int.MaxValue, enabledId])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key == enabledKey
                        && job.JobDataMap.GetPayload<InspectPlexServerJobPayload>()!
                            .PlexServerIds.SequenceEqual(new[] { enabledId })
                    ),
                    It.Is<ITrigger>(trigger => trigger.JobKey == enabledKey),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                ),
            Times.Once()
        );
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                ),
            Times.Once()
        );
    }
}
