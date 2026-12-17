using System.Diagnostics;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class MediaOverviewSnapshotJobUnitTests : BaseUnitTest<MediaOverviewSnapshotJob>
{
    [Test]
    public void ShouldFireOnlyAtFiveMinutesPastEachUtcHour()
    {
        var trigger = MediaOverviewSnapshotJob.CreateTrigger();
        trigger.JobKey.ShouldBe(MediaOverviewSnapshotJob.GetJobKey());
        trigger.ShouldBeAssignableTo<ICronTrigger>().TimeZone.ShouldBe(TimeZoneInfo.Utc);
        var schedule = trigger.GetTriggerBuilder().StartAt(DateTimeOffset.UnixEpoch).Build();
        var hour = new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero);

        schedule.GetFireTimeAfter(hour.AddSeconds(-1)).ShouldBe(hour.AddMinutes(5));
        schedule.GetFireTimeAfter(hour.AddMinutes(5)).ShouldBe(hour.AddMinutes(65));
        schedule.GetFireTimeAfter(hour.AddMinutes(65)).ShouldBe(hour.AddMinutes(125));
    }

    [Test]
    public async Task ShouldDispatchRebuildAndMarkJobCompleted()
    {
        // Arrange
        var context = CreateJobContext();
        context.SetupProperty(x => x.Result);
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        Mock.SetupCommand(() => new RebuildMediaOverviewCommand()).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(x => x.TriggerJob(It.IsAny<JobKey>(), null, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(
                x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        context.Object.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Completed);
    }

    [Test]
    public async Task ShouldDispatchOnlyRequestedMediaType_WhenSpecificRebuildIsQueued()
    {
        // Arrange
        var context = CreateJobContext();
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        coordinator.RequestRebuild(PlexMediaType.PhotoAlbum, DateTimeOffset.UtcNow).ShouldBeTrue();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RebuildMediaOverviewCommand>(command =>
                        command.MediaTypes != null
                        && command.MediaTypes.SequenceEqual(new[] { PlexMediaType.PhotoAlbum })
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(x => x.TriggerJob(It.IsAny<JobKey>(), null, It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldMarkJobFailedWithoutChangingRecurringSchedule_WhenRebuildFails()
    {
        // Arrange
        var context = CreateJobContext();
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeTrue();
        Mock.SetupCommand(() => new RebuildMediaOverviewCommand())
            .ReturnsAsync(Result.Fail("rebuild failed"))
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(x => x.TriggerJob(It.IsAny<JobKey>(), null, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(
                x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReleaseCoordinatorAndAllowRetry_WhenRebuildFails()
    {
        // Arrange
        var context = CreateJobContext();
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeTrue();
        Mock.SetupCommand(() => new RebuildMediaOverviewCommand())
            .ReturnsAsync(Result.Fail("rebuild failed"))
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);
        var retryAccepted = coordinator.RequestRebuild(null, DateTimeOffset.UtcNow);

        // Assert
        retryAccepted.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReleaseCoordinatorAndAllowRetry_WhenRebuildIsCancelled()
    {
        // Arrange
        var context = CreateJobContext();
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeTrue();
        Mock.SetupCommand(() => new RebuildMediaOverviewCommand())
            .ReturnsAsync(ResultExtensions.TaskIsCancelled(nameof(RebuildMediaOverviewCommand)))
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);
        var retryAccepted = coordinator.RequestRebuild(null, DateTimeOffset.UtcNow);

        // Assert
        retryAccepted.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldContainExceptionAndReleaseCoordinator_WhenCommandDispatchThrows()
    {
        // Arrange
        var context = CreateJobContext();
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeTrue();
        Mock.SetupCommand(() => new RebuildMediaOverviewCommand())
            .ThrowsAsync(new InvalidOperationException("dispatch failed"))
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);
        var retryAccepted = coordinator.RequestRebuild(null, DateTimeOffset.UtcNow);

        // Assert
        retryAccepted.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.CaptureErrors(
                        It.Is<ResultBase>(result => result.IsFailed),
                        TelemetryActivity.MediaOverviewSnapshot
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldTriggerFollowUpRebuild_WhenInvalidatedDuringSuccessfulRebuild()
    {
        // Arrange
        var context = CreateJobContext();
        var coordinator = new MediaOverviewRebuildCoordinator();
        var rebuildStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishRebuild = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        Mock.SetupCommand(() => new RebuildMediaOverviewCommand())
            .Returns(() =>
            {
                rebuildStarted.SetResult();
                return finishRebuild.Task;
            })
            .Verifiable(Times.Once());

        Mock.Mock<IScheduler>()
            .Setup(x => x.TriggerJob(MediaOverviewSnapshotJob.GetJobKey(), null, context.Object.CancellationToken))
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Once());
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeTrue();
        // Act
        var executeTask = Sut.Execute(context.Object, context.Object.CancellationToken);
        await rebuildStarted.Task;
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeFalse();
        coordinator.RequestRebuild(null, DateTimeOffset.UtcNow).ShouldBeFalse();
        finishRebuild.SetResult(Result.Ok());
        await executeTask;

        // Assert
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldDisposeTelemetryScopeAndMarkJobCompleted_WhenNoRebuildIsPending()
    {
        // Arrange
        var context = CreateJobContext();
        context.SetupProperty(x => x.Result);
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        var completedAt = DateTimeOffset.UtcNow;
        var initialScope = coordinator.BeginRebuild(completedAt);
        initialScope.ShouldNotBeNull();
        coordinator.CompleteRebuild(true, completedAt).ShouldBeNull();

        var telemetryScope = new Mock<IDisposable>(MockBehavior.Strict);
        telemetryScope.Setup(x => x.Dispose()).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.BeginJob(
                    TelemetryActivity.MediaOverviewSnapshot,
                    It.IsAny<(ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId)>()
                )
            )
            .Returns(telemetryScope.Object)
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var terminalResult = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        terminalResult.Status.ShouldBe(JobStatus.Completed);
        terminalResult.ErrorSummary.ShouldBeNull();
        context.VerifySet(
            x =>
                x.Result = It.Is<BackgroundJobResult>(result =>
                    result.Status == JobStatus.Completed && result.ErrorSummary == null
                ),
            Times.Once()
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RebuildMediaOverviewCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(x => x.TriggerJob(It.IsAny<JobKey>(), null, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ITelemetry>().Verify();
        telemetryScope.Verify();
    }

    private static Mock<IJobExecutionContext> CreateJobContext()
    {
        var context = new Mock<IJobExecutionContext>(MockBehavior.Loose);
        context
            .SetupGet(x => x.JobDetail)
            .Returns(
                JobBuilder.Create<MediaOverviewSnapshotJob>().WithIdentity(MediaOverviewSnapshotJob.GetJobKey()).Build()
            );
        context.SetupGet(x => x.FireInstanceId).Returns("test-fire-instance");
        context.SetupGet(x => x.CancellationToken).Returns(CancellationToken.None);
        var mergedJobDataMap = new JobDataMap();
        context.SetupGet(x => x.MergedJobDataMap).Returns(mergedJobDataMap);
        return context;
    }
}
