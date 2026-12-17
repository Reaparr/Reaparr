using Quartz;

namespace Reaparr.Application.UnitTests;

public class QueueInspectPlexServerJobCommandUnitTests : BaseCommandUnitTest<QueueInspectPlexServerJobCommand>
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldScheduleOnlyRemainingServers_WhenAnInspectionIsAlreadyExecuting(
        bool includeNew,
        bool rejectScheduling
    )
    {
        // Arrange
        await SetupDatabase(90007, config => config.PlexServerCount = 2);
        using var db = IDbContext;
        var ids = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var active = InspectPlexServerJob.GetJobKey(ids[0]);
        var other = InspectPlexServerJob.GetJobKey(ids[1]);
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
                It.Is<IJobDetail>(job => job.Key == other),
                It.Is<ITrigger>(trigger => trigger.JobKey == other),
                It.IsAny<ScheduleJobOptions>(),
                CancellationToken
            )
        );
        if (rejectScheduling)
            admission.Throws(new SchedulerException("Unavailable scheduler"));
        else
            admission.ReturnsAsync(DateTimeOffset.UnixEpoch);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueInspectPlexServerJobCommand(includeNew ? ids : [ids[0]]));

        // Assert
        result.IsSuccess.ShouldBe(!rejectScheduling);
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                ),
            includeNew ? Times.Once : Times.Never
        );
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => job.Key == active),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                ),
            Times.Never
        );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRejectWithoutScheduling_WhenNoRequestedServerIsEnabled(bool missing)
    {
        // Arrange
        await SetupDatabase(90008, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        await db.PlexServers.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(
            new QueueInspectPlexServerJobCommand([missing ? int.MaxValue : serverId])
        );

        // Assert
        result.Errors.Single().Message.ShouldContain(missing ? "No Plex servers" : "No enabled Plex servers");
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }
}
