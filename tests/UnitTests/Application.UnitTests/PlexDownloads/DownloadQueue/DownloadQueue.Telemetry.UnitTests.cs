using System.Diagnostics;
using PostHog;
using Reaparr.Identity.Contracts;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class DownloadQueueTelemetryUnitTests : BaseUnitTest<DownloadQueue>
{
    [Test]
    public async Task ShouldCarryOnlyTheEnqueuingContext_WhenWorkerProcessesConsecutiveChecks()
    {
        // Arrange
        const string identity = "5e2c5c48-aa0f-4f21-8c65-94e72b2bd389";
        const string session = "0197af2c-8533-71b3-a351-80da30db084a";
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        var sourceReference = source;
        using var listener = new ActivityListener();
        listener.ShouldListenTo = candidate => ReferenceEquals(candidate, sourceReference);
        listener.Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        ActivitySource.AddActivityListener(listener);
        var user = new Mock<IUserService>(MockBehavior.Strict);
        var client = new Mock<IPostHogClient>(MockBehavior.Strict);
        var telemetry = new Telemetry(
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
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            builder.RegisterInstance(telemetry).As<ITelemetry>();
        });
        await SetupDatabase(58131, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var root = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken)).Single();
        var key = root.Children.Single().ToKey();
        using var cancellation = new CancellationTokenSource();
        var workerToken = cancellation.Token;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = new List<Activity?>();
        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(identity).Verifiable(Times.Once());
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
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(root.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, workerToken))
            .Returns(() =>
            {
                checks.Add(Activity.Current);
                if (checks.Count == 2)
                    completed.TrySetResult();
                return Task.FromResult(Result.Fail("queue scheduling probe"));
            })
            .Verifiable(Times.Exactly(2));
        await telemetry.InitializeAsync();
        var queue = Sut;
        using var capture = TestCorrelator.CreateContext();
        using var request = new Activity("request")
            .SetParentId(
                ActivityTraceId.CreateFromString("0123456789abcdef0123456789abcdef"),
                ActivitySpanId.CreateFromString("0123456789abcdef")
            )
            .Start();
        request.SetTag(TelemetryProtocol.SessionIdTag, session);
        using var child = new Activity("operation").Start();

        // Act
        var first = await queue.CheckDownloadQueue([root.PlexServerId], CancellationToken);
        child.Stop();
        request.Stop();
        var sender = Activity.Current;
        var next = await queue.CheckDownloadQueue([root.PlexServerId], CancellationToken);
        using var unrelated = new Activity("worker setup").Start();
        var setup = queue.Setup(workerToken);
        try
        {
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await cancellation.CancelAsync();
            await queue.WaitForShutdownAsync(CancellationToken);
        }

        // Assert
        foreach (var result in new[] { first, next, setup })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
        }
        checks.Count.ShouldBe(2);
        var consumer = checks[0].ShouldNotBeNull();
        consumer.Kind.ShouldBe(ActivityKind.Consumer);
        consumer.TraceId.ShouldBe(request.TraceId);
        consumer.ParentSpanId.ShouldBe(child.SpanId);
        consumer.GetTagItem(TelemetryProtocol.SessionIdTag).ShouldBe(session);
        consumer.GetTagItem(TelemetryProtocol.DistinctIdTag).ShouldBe(identity);
        var second = checks[1].ShouldNotBeNull();
        second.TraceId.ShouldNotBe(request.TraceId);
        second.ParentSpanId.ShouldBe(sender?.SpanId ?? default);
        second.ParentSpanId.ShouldNotBe(unrelated.SpanId);
        second.GetTagItem(TelemetryProtocol.SessionIdTag).ShouldBeNull();
        var failures = TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Where(item =>
                item.MessageTemplate.Text == "queue scheduling probe"
                && item.Level == Serilog.Events.LogEventLevel.Warning
            )
            .ToArray();
        failures.Length.ShouldBe(2);
        failures[0].TraceId.ShouldBe(consumer.TraceId);
        failures[0].GetStringProperty(TelemetryProtocol.SessionIdTag).ShouldBe(session);
        failures[1].TraceId.ShouldBe(second.TraceId);
        failures[1]
            .Properties[TelemetryProtocol.SessionIdTag]
            .ShouldBeOfType<Serilog.Events.ScalarValue>()
            .Value.ShouldBeNull();
        failures[1].GetStringProperty(TelemetryProtocol.DistinctIdTag).ShouldBe(identity);
        scheduler.Verify();
        user.Verify();
        client.Verify();
    }
}
