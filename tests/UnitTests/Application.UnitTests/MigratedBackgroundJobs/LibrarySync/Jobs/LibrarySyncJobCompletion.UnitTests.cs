using System.Diagnostics;
using Quartz;

namespace Reaparr.Application.UnitTests;

[NotInParallel]
public class LibrarySyncJobCompletionUnitTests : BaseUnitTest<LibrarySyncJob>
{
    private static readonly DateTime _createdAt = new(2026, 10, 22, 11, 0, 0, DateTimeKind.Utc);

    private void SetupBeginJob()
    {
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.BeginJob(
                    TelemetryActivity.LibrarySync,
                    It.IsAny<(ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId)>()
                )
            )
            .Returns((IDisposable?)null)
            .Verifiable(Times.Once());
    }

    [Test]
    [Arguments(LibrarySyncJobStatus.Completed, false)]
    [Arguments(LibrarySyncJobStatus.Failed, false)]
    [Arguments(LibrarySyncJobStatus.Cancelled, false)]
    [Arguments(LibrarySyncJobStatus.Completed, true)]
    [Arguments(LibrarySyncJobStatus.Cancelled, true)]
    [Arguments(LibrarySyncJobStatus.Queued, false)]
    public async Task ShouldContinueQueueOnceAndPreserveComparisonEligibility_WhenSyncEnds(
        LibrarySyncJobStatus expectedStatus,
        bool notificationFails
    )
    {
        // Arrange
        var offline = expectedStatus == LibrarySyncJobStatus.Queued;
        var libraries = await SetupQueueAsync(offline);
        var current = libraries[0];
        var next = libraries[1];
        using var jobCancellation = new CancellationTokenSource();
        if (expectedStatus == LibrarySyncJobStatus.Cancelled)
            await jobCancellation.CancelAsync();
        var context = SetupContext(current, jobCancellation.Token);
        SetupRefresh(current, expectedStatus, notificationFails);
        var checker = Mock.Create<CheckQueuedPlexLibraryToSyncCommandHandler>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(),
                    It.Is<CancellationToken>(token => token.CanBeCanceled && !token.IsCancellationRequested)
                )
            )
            .Returns(
                (CheckQueuedPlexLibraryToSyncCommand command, CancellationToken token) =>
                    checker.ExecuteAsync(command, token)
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        var nextKey = LibrarySyncJob.GetJobKey(next.PlexServerId, next.Id, _createdAt);
        scheduler.Setup(x => x.Exists(nextKey, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key.Equals(nextKey)
                        && job.JobDataMap.GetPayload<LibrarySyncJobPayload>()
                            == new LibrarySyncJobPayload(next.PlexServerId, next.Id)
                    ),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(nextKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(new DateTimeOffset(2026, 10, 22, 12, 0, 0, TimeSpan.Zero))
            .Verifiable(offline ? Times.Never() : Times.Once());

        SetupBeginJob();
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications.Setup(x => x.TrackLibrarySyncStartedAsync(current.Id)).ReturnsAsync(true);
        notifications.Setup(x => x.TrackLibrarySyncCompletedAsync(current.Id)).ReturnsAsync(true);
        notifications.Setup(x => x.TrackLibrarySyncFailedAsync(current.Id)).ReturnsAsync(true);
        using var activity = new Activity("LibrarySync").Start();
        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);
        await Mock.Create<LibrarySyncJobListener>().JobWasExecuted(context.Object, null, CancellationToken);

        // Assert
        activity
            .GetTagItem(TelemetryProperty.Libraries.ItemCount)
            .ShouldBe(expectedStatus == LibrarySyncJobStatus.Completed ? current.MediaCount : (int?)null);
        notifications.Verify(
            x => x.TrackLibrarySyncStartedAsync(current.Id),
            expectedStatus is LibrarySyncJobStatus.Cancelled or LibrarySyncJobStatus.Queued
                ? Times.Never()
                : Times.Once()
        );
        notifications.Verify(
            x => x.TrackLibrarySyncCompletedAsync(current.Id),
            expectedStatus == LibrarySyncJobStatus.Completed ? Times.Once() : Times.Never()
        );
        notifications.Verify(
            x => x.TrackLibrarySyncFailedAsync(current.Id),
            expectedStatus == LibrarySyncJobStatus.Failed ? Times.Once() : Times.Never()
        );
        notifications.VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.LibrarySyncFinished(
                        It.Is<LibrarySyncJobQueue>(queue =>
                            queue.PlexServerId == current.PlexServerId
                            && queue.PlexLibraryId == current.Id
                            && queue.CreatedAt == new DateTime(2026, 10, 22, 11, 0, 0, DateTimeKind.Utc)
                        ),
                        current.Type,
                        false,
                        expectedStatus,
                        offline
                    ),
                offline ? Times.Never() : Times.Once()
            );
        var rows = await IDbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        rows.Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.IsServerOffline,
            })
            .ShouldBe([
                new
                {
                    PlexLibraryId = current.Id,
                    Status = expectedStatus,
                    IsServerOffline = offline,
                },
                new
                {
                    PlexLibraryId = next.Id,
                    Status = offline ? LibrarySyncJobStatus.Queued : LibrarySyncJobStatus.Processing,
                    IsServerOffline = offline,
                },
            ]);
        rows[0].CompletedAt.HasValue.ShouldBe(!offline);
        rows[1].StartedAt.HasValue.ShouldBe(!offline);
        rows[1].CompletedAt.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<ScheduleAffectedLibraryComparisonJobsCommand>(command =>
                            command.PlexLibraryId == current.Id
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                expectedStatus == LibrarySyncJobStatus.Completed ? Times.Once() : Times.Never()
            );
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                offline ? Times.Never() : Times.Once()
            );
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldContinueQueueWithoutComparingReplacement_WhenSuccessfulListenerArrivesLate()
    {
        var libraries = await SetupQueueAsync(offline: false);
        var current = libraries[0];
        var next = libraries[1];
        var context = SetupContext(current, CancellationToken);
        context.Object.SetResult(JobStatus.Completed);
        var replacement = _createdAt.AddMinutes(1);
        using var db = IDbContext;
        await db
            .LibrarySyncJobQueues.Where(x => x.PlexLibraryId == current.Id)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.CreatedAt, replacement)
                        .SetProperty(x => x.StartedAt, replacement.AddSeconds(1))
                        .SetProperty(x => x.CompletedAt, replacement.AddSeconds(2))
                        .SetProperty(x => x.Status, LibrarySyncJobStatus.Completed),
                CancellationToken
            );
        var checker = Mock.Create<CheckQueuedPlexLibraryToSyncCommandHandler>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (CheckQueuedPlexLibraryToSyncCommand command, CancellationToken token) =>
                    checker.ExecuteAsync(command, token)
            )
            .Verifiable(Times.Once());
        var key = LibrarySyncJob.GetJobKey(next.PlexServerId, next.Id, _createdAt);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupGet(x => x.Status).Returns(SchedulerStatus.Running).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.Exists(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key.Equals(key)
                        && job.JobDataMap.GetPayload<LibrarySyncJobPayload>()
                            == new LibrarySyncJobPayload(next.PlexServerId, next.Id)
                    ),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(key)),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(new DateTimeOffset(replacement))
            .Verifiable(Times.Once());

        await Mock.Create<LibrarySyncJobListener>().JobWasExecuted(context.Object, null, CancellationToken);

        var rows = await db
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        rows.Select(x => (x.PlexLibraryId, x.Status, x.CreatedAt))
            .ShouldBe([
                (current.Id, LibrarySyncJobStatus.Completed, replacement),
                (next.Id, LibrarySyncJobStatus.Processing, _createdAt),
            ]);
        rows[0].StartedAt.ShouldBe(replacement.AddSeconds(1));
        rows[0].CompletedAt.ShouldBe(replacement.AddSeconds(2));
        rows[1].StartedAt.ShouldNotBeNull();
        rows[1].CompletedAt.ShouldBeNull();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    private async Task<List<PlexLibrary>> SetupQueueAsync(bool offline)
    {
        SetupDependencies(builder =>
            builder
                .RegisterType<MediaOverviewRebuildCoordinator>()
                .As<IMediaOverviewRebuildCoordinator>()
                .SingleInstance()
        );
        await SetupDatabase(55109, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Select(x => x.PlexServerId).Distinct().ShouldBe([libraries[0].PlexServerId]);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(
                (library, index) =>
                    new LibrarySyncJobQueue
                    {
                        PlexServerId = library.PlexServerId,
                        PlexLibraryId = library.Id,
                        Priority = index + 1,
                        Status = index == 0 ? LibrarySyncJobStatus.Processing : LibrarySyncJobStatus.Queued,
                        CreatedAt = _createdAt,
                    }
            )
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.IsSuccessful, !offline),
            CancellationToken
        );
        (
            await dbContext
                .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
                .Select(x => x.Status)
                .ToListAsync(CancellationToken)
        ).ShouldBe([LibrarySyncJobStatus.Processing, LibrarySyncJobStatus.Queued]);
        return libraries;
    }

    private void SetupRefresh(PlexLibrary library, LibrarySyncJobStatus expectedStatus, bool notificationFails)
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RefreshLibraryMediaCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                expectedStatus == LibrarySyncJobStatus.Failed
                    ? Result.Fail<PlexLibrary>("Unauthorized").Add401UnauthorizedError()
                    : Result.Ok(library)
            )
            .Verifiable(
                expectedStatus is LibrarySyncJobStatus.Queued or LibrarySyncJobStatus.Cancelled
                    ? Times.Never()
                    : Times.Once()
            );
        var notification = Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(
                            new[] { RefreshDataType.PlexLibrary, RefreshDataType.PlexLibrarySyncStatus }
                        )
                    )
                )
            );
        if (notificationFails)
            notification.ThrowsAsync(new InvalidOperationException("Notification failed")).Verifiable(Times.Once());
        else
            notification.Returns(Task.CompletedTask).Verifiable(Times.Once());
    }

    private static Mock<IJobExecutionContext> SetupContext(PlexLibrary library, CancellationToken cancellationToken)
    {
        var payload = new LibrarySyncJobPayload(library.PlexServerId, library.Id).ToJobDataMap();
        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.JobDataMap).Returns(payload);
        jobDetail.SetupGet(x => x.Key).Returns(LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, _createdAt));
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);
        context.SetupGet(x => x.MergedJobDataMap).Returns(payload);
        context.SetupGet(x => x.FireInstanceId).Returns("test-fire-instance");
        context.SetupGet(x => x.CancellationToken).Returns(cancellationToken);
        context.SetupProperty(x => x.Result);
        return context;
    }
}
