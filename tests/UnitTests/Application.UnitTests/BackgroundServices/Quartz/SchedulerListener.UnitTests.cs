using Quartz;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class SchedulerListenerUnitTests : BaseUnitTest<SchedulerListener>
{
    [Test]
    public async Task ShouldWarnAboutStalledDownloads_WhenQuartzCannotAcquireTriggers()
    {
        var error = new SchedulerErrorContext
        {
            Message = "An error occurred while scanning for the next trigger to fire.",
            Exception = new JobPersistenceException(
                "private payload",
                new Microsoft.Data.Sqlite.SqliteException("private path", 11, 779)
            ),
        };
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken))
            .Returns(Task.CompletedTask);
        using var context = TestCorrelator.CreateContext();

        Mock.Mock<IScheduler>().SetupGet(x => x.SchedulerName).Returns("Test Scheduler");
        await Sut.SchedulerError(Mock.Mock<IScheduler>().Object, error, CancellationToken);

        publisher.Verify(
            x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.Result.Errors.Single().Message.Contains("Queued downloads may stall")
                        && !n.Result.Errors.Single().Message.Contains("private payload")
                    ),
                    CancellationToken
                ),
            Times.Once
        );
        var entry = TestCorrelator
            .GetLogEventsFromContextId(context.Id)
            .Single(x => x.Properties.ContainsKey("Operation"));
        entry.RenderMessage().ShouldContain("AcquireNextTriggersAndFireDue");
        entry.RenderMessage().ShouldNotContain("private payload");
        entry.RenderMessage().ShouldContain("Test Scheduler");
        entry.RenderMessage().ShouldContain("SQLite 11/779");
        entry.RenderMessage().ShouldNotContain("private path");
        entry.Exception.ShouldBeNull();
    }

    [Test]
    public async Task ShouldLogOnlySafeIdentities_WhenQuartzReportsAFiringFailure()
    {
        var error = new SchedulerErrorContext
        {
            Message = "An error occurred while firing triggers 'private payload'",
            Exception = new JobPersistenceException("credential"),
            JobKey = new JobKey("job", "downloads"),
            TriggerKey = new TriggerKey("trigger", "downloads"),
        };
        using var context = TestCorrelator.CreateContext();

        Mock.Mock<IScheduler>().SetupGet(x => x.SchedulerName).Returns("Test Scheduler");
        await Sut.SchedulerError(Mock.Mock<IScheduler>().Object, error, CancellationToken);

        var entry = TestCorrelator
            .GetLogEventsFromContextId(context.Id)
            .Single(x => x.Properties.ContainsKey("Operation"));
        var message = entry.RenderMessage();
        message.ShouldContain("FireTriggers");
        message.ShouldContain("downloads.job");
        message.ShouldContain("downloads.trigger");
        message.ShouldNotContain("private payload");
        message.ShouldNotContain("credential");
        entry.Exception.ShouldBeNull();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }
}
