using Quartz;

namespace Reaparr.Application.UnitTests;

public class AllJobListenerUnitTests : BaseUnitTest<AllJobListener>
{
    [Test]
    public async Task ShouldCaptureTheOriginalEscapingException_AndPublishFailedStatus_WhenJobThrowsUnexpectedly()
    {
        // Arrange
        var failure = new IOException("Unexpected job transport failure");
        var fireTimeUtc = new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);
        var jobDetail = JobBuilder
            .Create<OptimizeDatabaseJob>()
            .WithIdentity(nameof(OptimizeDatabaseJob), nameof(JobTypes.OptimizeDatabaseJob))
            .Build();
        var dataMap = new JobDataMap();
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail);
        context.SetupGet(x => x.MergedJobDataMap).Returns(dataMap);
        context.SetupGet(x => x.FireInstanceId).Returns("optimize-fire");
        context.SetupGet(x => x.FireTimeUtc).Returns(fireTimeUtc);
        context.SetupGet(x => x.CancellationToken).Returns(CancellationToken.None);
        JobStatusUpdate<string>? update = null;
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<string>>(value =>
                        value.Status == JobStatus.Failed
                        && value.JobType == JobTypes.OptimizeDatabaseJob
                        && value.Id == "optimize-fire"
                        && value.JobStartTime == fireTimeUtc.UtcDateTime
                        && value.Data == "{}"
                    )
                )
            )
            .Callback<JobStatusUpdate<string>>(value => update = value)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureException(failure, TelemetryActivity.BackgroundJob))
            .Verifiable(Times.Once());

        // Act
        await Sut.JobWasExecuted(context.Object, new JobExecutionException(failure));

        // Assert
        update.ShouldNotBeNull();
        update.Status.ShouldBe(JobStatus.Failed);
        update.JobType.ShouldBe(JobTypes.OptimizeDatabaseJob);
        update.Id.ShouldBe("optimize-fire");
        update.JobStartTime.ShouldBe(fireTimeUtc.UtcDateTime);
        update.Data.ShouldBe("{}");
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<IProgressHubService>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCaptureUnexpectedCancellationOnly_WithoutChangingQuartzTerminalSemantics_WhenRequestCancellationStateVaries(
        bool requestedCancellation
    )
    {
        // Arrange
        var failure = new OperationCanceledException("transport cancelled");
        var fireTimeUtc = new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);
        var jobDetail = JobBuilder
            .Create<OptimizeDatabaseJob>()
            .WithIdentity(nameof(OptimizeDatabaseJob), nameof(JobTypes.OptimizeDatabaseJob))
            .Build();
        var dataMap = new JobDataMap();
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail);
        context.SetupGet(x => x.MergedJobDataMap).Returns(dataMap);
        context.SetupGet(x => x.FireInstanceId).Returns("optimize-fire");
        context.SetupGet(x => x.FireTimeUtc).Returns(fireTimeUtc);
        context.SetupGet(x => x.CancellationToken).Returns(new CancellationToken(requestedCancellation));
        JobStatusUpdate<string>? update = null;
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<string>>(value =>
                        value.Status == JobStatus.Cancelled
                        && value.JobType == JobTypes.OptimizeDatabaseJob
                        && value.Id == "optimize-fire"
                        && value.JobStartTime == fireTimeUtc.UtcDateTime
                        && value.Data == "{}"
                    )
                )
            )
            .Callback<JobStatusUpdate<string>>(value => update = value)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.JobWasExecuted(context.Object, new JobExecutionException(failure));

        // Assert
        update.ShouldNotBeNull();
        update.Status.ShouldBe(JobStatus.Cancelled);
        update.JobType.ShouldBe(JobTypes.OptimizeDatabaseJob);
        update.Id.ShouldBe("optimize-fire");
        update.JobStartTime.ShouldBe(fireTimeUtc.UtcDateTime);
        update.Data.ShouldBe("{}");
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.CaptureException(failure, TelemetryActivity.BackgroundJob),
                requestedCancellation ? Times.Never() : Times.Once()
            );
        Mock.Mock<IProgressHubService>().Verify();
    }

    [Test]
    public async Task ShouldPublishEachConnectionPayloadOnlyForItsOwnFiring_WhenTheNextRunRecovers()
    {
        // Arrange
        var job = JobBuilder
            .Create<CheckAllConnectionsStatusByPlexServerJob>()
            .WithIdentity(CheckAllConnectionsStatusByPlexServerJob.GetJobKey())
            .Build();
        IJobExecutionContext CreateFiring(string id, DateTimeOffset start)
        {
            var context = new Mock<IJobExecutionContext>();
            context.SetupGet(x => x.JobDetail).Returns(job);
            context.SetupGet(x => x.FireInstanceId).Returns(id);
            context.SetupGet(x => x.FireTimeUtc).Returns(start);
            context.SetupProperty(x => x.Result);
            return context.Object;
        }
        var failed = CreateFiring("check-a", DateTimeOffset.UnixEpoch);
        var recovered = CreateFiring("check-b", DateTimeOffset.UnixEpoch.AddMinutes(1));
        var updates = new List<JobStatusUpdate<string>>();
        var hub = Mock.Mock<IProgressHubService>();
        hub.Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<string>>()))
            .Callback<JobStatusUpdate<string>>(updates.Add)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(4));
        var listener = Sut;

        // Act
        await listener.JobToBeExecuted(failed);
        failed.SetCronJobPayload(
            JobStatus.Failed,
            new CheckAllConnectionStatusUpdateDTO { PlexServersWithConnectionIds = new() { [17] = [101, 102] } }
        );
        await listener.JobWasExecuted(failed, null);
        await listener.JobToBeExecuted(recovered);
        recovered.SetCronJobPayload(
            JobStatus.Started,
            new CheckAllConnectionStatusUpdateDTO { PlexServersWithConnectionIds = new() { [23] = [201] } }
        );
        await listener.JobWasExecuted(recovered, null);

        // Assert
        updates
            .Select(x => (x.Id, x.JobStartTime, x.Status))
            .ShouldBe([
                ("check-a", DateTime.UnixEpoch, JobStatus.Started),
                ("check-a", DateTime.UnixEpoch, JobStatus.Failed),
                ("check-b", DateTime.UnixEpoch.AddMinutes(1), JobStatus.Started),
                ("check-b", DateTime.UnixEpoch.AddMinutes(1), JobStatus.Completed),
            ]);
        updates.ShouldAllBe(x => x.JobType == JobTypes.CheckAllConnectionsStatusByPlexServerJob);
        updates[0].Data.ShouldBe("{}");
        updates[2].Data.ShouldBe("{}");
        var failedPayload = JsonSerializer
            .Deserialize<CheckAllConnectionStatusUpdateDTO>(updates[1].Data)
            .ShouldNotBeNull();
        var recoveredPayload = JsonSerializer
            .Deserialize<CheckAllConnectionStatusUpdateDTO>(updates[3].Data)
            .ShouldNotBeNull();
        failedPayload.PlexServersWithConnectionIds.Keys.ShouldBe([17]);
        failedPayload.PlexServersWithConnectionIds[17].ShouldBe([101, 102]);
        recoveredPayload.PlexServersWithConnectionIds.Keys.ShouldBe([23]);
        recoveredPayload.PlexServersWithConnectionIds[23].ShouldBe([201]);
        hub.Verify();
        hub.VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveAnAlreadyReportedBusinessOutcome_WithoutCapturingItAgain_WhenJobProvidedTerminalResult(
        bool reportedException
    )
    {
        // Arrange
        var fireTimeUtc = new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);
        var jobDetail = JobBuilder
            .Create<OptimizeDatabaseJob>()
            .WithIdentity(nameof(OptimizeDatabaseJob), nameof(JobTypes.OptimizeDatabaseJob))
            .Build();
        var dataMap = new JobDataMap();
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail);
        context.SetupGet(x => x.MergedJobDataMap).Returns(dataMap);
        context.SetupGet(x => x.FireInstanceId).Returns("optimize-fire");
        context.SetupGet(x => x.FireTimeUtc).Returns(fireTimeUtc);
        context
            .SetupGet(x => x.Result)
            .Returns(new BackgroundJobResult(JobStatus.Failed, "Handled at the job boundary"));
        var exception = reportedException
            ? new JobExecutionException(
                (Exception)
                    Activator.CreateInstance(
                        typeof(JobReportedFailureException),
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                        binder: null,
                        args: new object[] { new BackgroundJobResult(JobStatus.Failed, "Handled at the job boundary") },
                        culture: null
                    )!
            )
            : null;
        JobStatusUpdate<string>? update = null;
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<string>>(value =>
                        value.Status == JobStatus.Failed
                        && value.JobType == JobTypes.OptimizeDatabaseJob
                        && value.Id == "optimize-fire"
                        && value.JobStartTime == fireTimeUtc.UtcDateTime
                        && value.Data == "{}"
                    )
                )
            )
            .Callback<JobStatusUpdate<string>>(value => update = value)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.JobWasExecuted(context.Object, exception);

        // Assert
        update.ShouldNotBeNull();
        update.Status.ShouldBe(JobStatus.Failed);
        update.JobType.ShouldBe(JobTypes.OptimizeDatabaseJob);
        update.Id.ShouldBe("optimize-fire");
        update.JobStartTime.ShouldBe(fireTimeUtc.UtcDateTime);
        update.Data.ShouldBe("{}");
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureException(It.IsAny<Exception>(), It.IsAny<TelemetryActivity>()), Times.Never());
        Mock.Mock<IProgressHubService>().Verify();
    }
}
