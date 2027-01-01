using System.Diagnostics;
using Quartz;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class CheckAllConnectionsStatusByPlexServerJobUnitTests : BaseUnitTest<CheckAllConnectionsStatusByPlexServerJob>
{
    private static Mock<IJobExecutionContext> SetupJobContext(CancellationToken cancellationToken = default)
    {
        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.Key).Returns(CheckAllConnectionsStatusByPlexServerJob.GetJobKey());

        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.CancellationToken).Returns(cancellationToken);
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);
        context.SetupGet(x => x.MergedJobDataMap).Returns(new JobDataMap());
        context.SetupGet(x => x.FireInstanceId).Returns("connection-check-test");
        context.SetupGet(x => x.FireTimeUtc).Returns(DateTimeOffset.UnixEpoch);
        context.SetupProperty(x => x.Result);
        return context;
    }

    private void SetupBeginJob()
    {
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.BeginJob(
                    TelemetryActivity.ScheduledConnectionCheck,
                    It.IsAny<(ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId)>()
                )
            )
            .Returns((IDisposable?)null)
            .Verifiable(Times.Once());
    }

    [Test]
    public async Task ShouldSetFailedStatus_WhenCommandThrows()
    {
        // Arrange
        await SetupDatabase(135045, config => config.PlexServerCount = 1);
        var server = await IDbContext.PlexServers.Include(x => x.PlexServerConnections).SingleAsync(CancellationToken);
        var expectedConnectionIds = server.PlexServerConnections.Select(x => x.Id).Order().ToArray();
        var exception = new InvalidOperationException("connection check failed");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckAllConnectionsStatusByPlexServerCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception)
            .Verifiable(Times.Once());
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>(value =>
                        value.Id == "connection-check-test"
                        && value.JobStartTime == DateTime.UnixEpoch
                        && value.Status == JobStatus.Started
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        ResultBase? capturedResult = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.ScheduledConnectionCheck))
            .Callback<ResultBase, TelemetryActivity>((captured, _) => capturedResult = captured)
            .Verifiable(Times.Once());
        var context = SetupJobContext();

        SetupBeginJob();
        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var report = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        report.Status.ShouldBe(JobStatus.Failed);
        var update = report.CronUpdate.ShouldBeOfType<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>();
        update.Status.ShouldBe(JobStatus.Failed);
        update.Data.PlexServersWithConnectionIds.Keys.ShouldBe([server.Id]);
        update.Data.PlexServersWithConnectionIds[server.Id].Order().ShouldBe(expectedConnectionIds);
        capturedResult.ShouldNotBeNull();
        capturedResult!.HasException<InvalidOperationException>(out var capturedErrors).ShouldBeTrue();
        capturedErrors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(exception);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IProgressHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldSetCancelledStatus_WhenCommandIsCancelled()
    {
        // Arrange
        await SetupDatabase(135046, config => config.PlexServerCount = 1);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckAllConnectionsStatusByPlexServerCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                ResultExtensions
                    .TaskIsCancelled(nameof(CheckAllConnectionsStatusByPlexServerJob))
                    .ToResult<List<PlexServerStatus>>()
            )
            .Verifiable(Times.Once());
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.ScheduledConnectionCheck))
            .Verifiable(Times.Once());
        var context = SetupJobContext();

        SetupBeginJob();

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        var report = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        report.Status.ShouldBe(JobStatus.Cancelled);
        var update = report.CronUpdate.ShouldBeOfType<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>();
        update.Status.ShouldBe(JobStatus.Cancelled);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IProgressHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldFail_WhenOneOrMorePlexServersAreUnavailable()
    {
        // Arrange
        await SetupDatabase(135044, config =>
        {
            config.PlexServerCount = 2;
        });

        var plexServers = await IDbContext
            .PlexServers.Include(x => x.PlexServerConnections)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var plexServerIds = plexServers.Select(x => x.Id).ToList();
        var expectedPayload = plexServers.ToDictionary(
            x => x.Id,
            x => x.PlexServerConnections.Select(y => y.Id).ToList()
        );

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>()))
            .Returns(Task.CompletedTask);
        var dispatchedCommands = new List<CheckAllConnectionsStatusByPlexServerCommand>();
        var offline = new PlexServerOfflineError("Plex server is unavailable");
        using var logContext = TestCorrelator.CreateContext();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckAllConnectionsStatusByPlexServerCommand>(), It.IsAny<CancellationToken>()))
            .Returns<ICommand<Result<List<PlexServerStatus>>>, CancellationToken>(
                (request, _) =>
                {
                    var command = (CheckAllConnectionsStatusByPlexServerCommand)request;
                    dispatchedCommands.Add(command);
                    return Task.FromResult(
                        command.PlexServerId == plexServerIds[0]
                            ? Result.Fail<List<PlexServerStatus>>(offline)
                            : Result.Ok(new List<PlexServerStatus>())
                    );
                }
            );
        var context = SetupJobContext();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CaptureErrors(
                    It.Is<ResultBase>(r => r.IsFailed && r.Errors.Count == 1 && r.Errors[0] == offline),
                    TelemetryActivity.ScheduledConnectionCheck
                )
            )
            .Verifiable(Times.Once());
        SetupBeginJob();

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var report = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        ((IJobRunReport)report).Result.ShouldBe(JobRunResult.Failed);
        var update = report.CronUpdate.ShouldBeOfType<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>();
        update.Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ITelemetry>().Verify();
        update.Data.PlexServersWithConnectionIds.Count.ShouldBe(expectedPayload.Count);
        update.Data.PlexServersWithConnectionIds.ShouldAllBe(pair =>
            expectedPayload.ContainsKey(pair.Key) && pair.Value.SequenceEqual(expectedPayload[pair.Key])
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckAllConnectionsStatusByPlexServerCommand>(), It.IsAny<CancellationToken>()),
                Times.Exactly(plexServerIds.Count)
            );
        dispatchedCommands.Select(command => command.PlexServerId).Order().ShouldBe(plexServerIds);
        TestCorrelator.GetLogEventsFromCurrentContext().Where(e => e.Level >= LogEventLevel.Warning).ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldRetainFailureDiagnosticsAndActiveServerPayload_WhenAnotherCheckIsCancelled()
    {
        // Arrange
        await SetupDatabase(135045, config =>
        {
            config.PlexServerCount = 5;
            config.PlexServerConnectionPerServerCount = 2;
        });
        using var db = IDbContext;
        var servers = await db
            .PlexServers.Include(x => x.PlexServerConnections)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        (
            await db
                .PlexServers.Where(x => x.Id == servers[3].Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        (
            await db
                .PlexServers.Where(x => x.Id == servers[4].Id)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(x => x.DeletionState, PlexServerDeletionState.Pending),
                    CancellationToken
                )
        ).ShouldBe(1);
        var expected = servers
            .Take(3)
            .ToDictionary(x => x.Id, x => x.PlexServerConnections.Select(c => c.Id).Order().ToArray());
        JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>? started = null;
        var progress = Mock.Mock<IProgressHubService>();
        progress
            .Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>()))
            .Callback<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>(update => started = update)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var exception = new InvalidOperationException("connection transport failed");
        var failure = Result.Fail<List<PlexServerStatus>>(new Error("Check failed").CausedBy(exception));
        var cancelled = ResultExtensions.TaskIsCancelled("Check cancelled").ToResult<List<PlexServerStatus>>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckAllConnectionsStatusByPlexServerCommand(servers[0].Id), CancellationToken))
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new CheckAllConnectionsStatusByPlexServerCommand(servers[1].Id), CancellationToken))
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new CheckAllConnectionsStatusByPlexServerCommand(servers[2].Id), CancellationToken))
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        var captured = new List<ResultBase>();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.ScheduledConnectionCheck))
            .Callback<ResultBase, TelemetryActivity>((result, _) => captured.Add(result))
            .Verifiable(Times.Exactly(2));
        var context = SetupJobContext(CancellationToken);
        SetupBeginJob();

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var report = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        report.Status.ShouldBe(JobStatus.Cancelled);
        ((IJobRunReport)report).Result.ShouldBe(JobRunResult.Cancelled);
        var terminal = report.CronUpdate.ShouldBeOfType<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>();
        terminal.Status.ShouldBe(JobStatus.Cancelled);
        started.ShouldNotBeNull().Status.ShouldBe(JobStatus.Started);
        foreach (var update in new[] { started, terminal })
        {
            var actual = update.Data.PlexServersWithConnectionIds;
            actual.Keys.Order().ShouldBe(expected.Keys.Order());
            foreach (var (id, connectionIds) in expected)
                actual[id].Order().ShouldBe(connectionIds);
        }
        captured.Single(x => x.IsCancelled).ShouldBeSameAs(cancelled);
        var failed = captured.Single(x => !x.IsCancelled);
        failed.ShouldBeSameAs(failure);
        failed.Errors.Single().Reasons.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(exception);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        progress.Verify();
        progress.VerifyNoOtherCalls();
        telemetry.Verify();
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSetFailedStatus_WhenDatabaseAccessFails()
    {
        // Arrange
        var exception = new InvalidOperationException("Connection catalog unavailable");
        var database = new Mock<IReaparrDbContext>();
        database.SetupGet(x => x.PlexServers).Throws(exception);
        SetupDependencies(builder => builder.RegisterInstance(database.Object).As<IReaparrDbContext>());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.ScheduledConnectionCheck))
            .Verifiable(Times.Once());
        var context = SetupJobContext();

        SetupBeginJob();
        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var report = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        ((IJobRunReport)report).Result.ShouldBe(JobRunResult.Failed);
        var update = report.CronUpdate.ShouldBeOfType<JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>>();
        update.Status.ShouldBe(JobStatus.Failed);
        update.Data.PlexServersWithConnectionIds.ShouldBeEmpty();
        Mock.Mock<ITelemetry>().Verify();
    }
}
