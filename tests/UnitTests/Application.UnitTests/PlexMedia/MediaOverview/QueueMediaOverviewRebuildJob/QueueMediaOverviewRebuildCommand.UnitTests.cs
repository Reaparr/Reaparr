using Quartz;

namespace Reaparr.Application.UnitTests;

public class QueueMediaOverviewRebuildCommandUnitTests : BaseCommandUnitTest<QueueMediaOverviewRebuildCommand>
{
    [Test]
    public async Task ShouldTriggerQuartzOnce_WhenRepeatedInvalidationsAreQueued()
    {
        // Arrange
        SetupDependencies(builder =>
            builder
                .RegisterInstance(new MediaOverviewRebuildCoordinator())
                .As<IMediaOverviewRebuildCoordinator>()
                .SingleInstance()
        );
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.TriggerJob(
                    It.Is<JobKey>(key => key.Equals(MediaOverviewSnapshotJob.GetJobKey())),
                    null,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var firstResult = await TestHandlerExecuteAsync(new QueueMediaOverviewRebuildCommand());
        var secondResult = await TestHandlerExecuteAsync(new QueueMediaOverviewRebuildCommand());

        // Assert
        firstResult.IsSuccess.ShouldBeTrue();
        secondResult.IsSuccess.ShouldBeTrue();
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldCoalesceSpecificMediaTypesIntoOneQueuedRebuild()
    {
        // Arrange
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder =>
            builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>().SingleInstance()
        );
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.TriggerJob(
                    It.Is<JobKey>(key => key.Equals(MediaOverviewSnapshotJob.GetJobKey())),
                    null,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var firstResult = await TestHandlerExecuteAsync(new QueueMediaOverviewRebuildCommand(PlexMediaType.PhotoAlbum));
        var secondResult = await TestHandlerExecuteAsync(
            new QueueMediaOverviewRebuildCommand(PlexMediaType.OtherVideos)
        );

        // Assert
        firstResult.IsSuccess.ShouldBeTrue();
        firstResult.Errors.Count.ShouldBe(0);
        secondResult.IsSuccess.ShouldBeTrue();
        secondResult.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>().Verify();
        var scope = coordinator.BeginRebuild(DateTimeOffset.UtcNow);
        scope.ShouldNotBeNull();
        scope.RebuildAll.ShouldBeFalse();
        scope
            .MediaTypes.OrderBy(x => x)
            .ShouldBe(new[] { PlexMediaType.PhotoAlbum, PlexMediaType.OtherVideos }.OrderBy(x => x));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPermitRetry_WhenQuartzTriggerFails(bool cancelled)
    {
        // Arrange
        var coordinator = new MediaOverviewRebuildCoordinator();
        SetupDependencies(builder => builder.RegisterInstance(coordinator).As<IMediaOverviewRebuildCoordinator>());
        Exception failure = cancelled
            ? new OperationCanceledException()
            : new InvalidOperationException("trigger failed");
        var attempts = 0;
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.TriggerJob(
                    It.Is<JobKey>(key => key.Equals(MediaOverviewSnapshotJob.GetJobKey())),
                    null,
                    CancellationToken
                )
            )
            .Returns(() => ++attempts == 1 ? ValueTask.FromException(failure) : ValueTask.CompletedTask)
            .Verifiable(Times.Exactly(2));

        // Act
        var failedResult = await TestHandlerExecuteAsync(new QueueMediaOverviewRebuildCommand(PlexMediaType.Movie));
        var retryResult = await TestHandlerExecuteAsync(new QueueMediaOverviewRebuildCommand(PlexMediaType.TvShow));
        var scope = coordinator.BeginRebuild(DateTimeOffset.UtcNow);

        // Assert
        failedResult.IsFailed.ShouldBeTrue();
        failedResult.IsCancelled.ShouldBe(cancelled);
        failedResult.Errors.Count.ShouldBe(1);
        failedResult.Errors[0].ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        retryResult.IsSuccess.ShouldBeTrue();
        retryResult.Errors.Count.ShouldBe(0);
        scope.ShouldNotBeNull();
        scope.RebuildAll.ShouldBeFalse();
        scope.MediaTypes.Order().ShouldBe(new[] { PlexMediaType.Movie, PlexMediaType.TvShow }.Order());
        Mock.Mock<IScheduler>().Verify();
    }
}
