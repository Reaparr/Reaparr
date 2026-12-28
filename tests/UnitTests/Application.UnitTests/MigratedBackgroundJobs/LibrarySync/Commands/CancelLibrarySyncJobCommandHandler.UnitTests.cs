using Quartz;

namespace Reaparr.Application.UnitTests;

public class CancelLibrarySyncJobCommandHandlerUnitTests : BaseCommandUnitTest<CancelLibrarySyncJobCommand>
{
    [Test]
    [Arguments(LibrarySyncJobStatus.Completed)]
    [Arguments(LibrarySyncJobStatus.Cancelled)]
    [Arguments(LibrarySyncJobStatus.Failed)]
    public async Task ShouldPreserveTerminalHistory_WhenCancelling(LibrarySyncJobStatus status)
    {
        // Arrange
        await SetupDatabase(3102, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var completedAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = status,
                ResumePending = status == LibrarySyncJobStatus.Cancelled,
                CreatedAt = completedAt.AddMinutes(-1),
                CompletedAt = completedAt,
                ErrorMessage = "Retained sync history",
                IsServerOffline = true,
                ForceMediaRefresh = true,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var persistedBeforeCancellation = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.ResumePending,
                x.CompletedAt,
                x.ErrorMessage,
                x.IsServerOffline,
            })
            .SingleAsync(CancellationToken);
        persistedBeforeCancellation.ShouldBe(
            new
            {
                PlexLibraryId = library.Id,
                Status = status,
                ResumePending = status == LibrarySyncJobStatus.Cancelled,
                CompletedAt = (DateTime?)completedAt,
                ErrorMessage = (string?)"Retained sync history",
                IsServerOffline = true,
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync(new CancelLibrarySyncJobCommand(library.Id, UserInitiated: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var retainedHistory = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retainedHistory.Status.ShouldBe(status);
        retainedHistory.ForceMediaRefresh.ShouldBeTrue();
        retainedHistory.ResumePending.ShouldBeFalse();
        retainedHistory.CompletedAt.ShouldBe(completedAt);
        retainedHistory.ErrorMessage.ShouldBe("Retained sync history");
        retainedHistory.IsServerOffline.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(LibrarySyncJobStatus.Queued)]
    [Arguments(LibrarySyncJobStatus.Processing)]
    public async Task ShouldLeaveReplacementAdmissionUntouched_WhenRetryTargetsEarlierSync(LibrarySyncJobStatus status)
    {
        // Arrange
        await SetupDatabase(3110, config => config.PlexMovieLibraryCount = 1);
        using var db = IDbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var observed = DateTime.UnixEpoch;
        var replacement = observed.AddMinutes(1);
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = status,
                CreatedAt = replacement,
            }
        );
        await db.SaveChangesAsync(CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(
            new CancelLibrarySyncJobCommand(library.Id) { ExpectedCreatedAt = observed }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var current = await db.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        (current.PlexLibraryId, current.CreatedAt, current.Status).ShouldBe((library.Id, replacement, status));
        current.CompletedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCancelProcessingJob_WhenQuartzInterruptCompletesExecution(bool userInitiated)
    {
        // Arrange
        await SetupDatabase(3104, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddMinutes(1);
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = createdAt,
                StartedAt = startedAt,
                ErrorMessage = "Stale processing details",
                IsServerOffline = true,
                ForceMediaRefresh = true,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.Count == 1 && types[0] == RefreshDataType.PlexLibrarySyncStatus
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(
            userInitiated
                ? new CancelLibrarySyncJobCommand(library.Id, UserInitiated: true)
                : new CancelLibrarySyncJobCommand(library.Id) { ExpectedCreatedAt = createdAt }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var updatedQueueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        updatedQueueItem.PlexLibraryId.ShouldBe(library.Id);
        updatedQueueItem.Status.ShouldBe(LibrarySyncJobStatus.Cancelled);
        updatedQueueItem.ForceMediaRefresh.ShouldBeTrue();
        updatedQueueItem.CreatedAt.ShouldBe(createdAt);
        updatedQueueItem.StartedAt.ShouldBe(startedAt);
        updatedQueueItem.CompletedAt.ShouldNotBeNull();
        updatedQueueItem.ErrorMessage.ShouldBeNull();
        updatedQueueItem.IsServerOffline.ShouldBeFalse();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnCancellation_WhenCompletionWaitIsCancelled()
    {
        // Arrange
        await SetupDatabase(3106, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddMinutes(1);
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = createdAt,
                StartedAt = startedAt,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns((FireInstanceQuery _, CancellationToken _) => throw new OperationCanceledException())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CancelLibrarySyncJobCommand(library.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var retainedQueueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retainedQueueItem.Status.ShouldBe(LibrarySyncJobStatus.Processing);
        retainedQueueItem.CreatedAt.ShouldBe(createdAt);
        retainedQueueItem.StartedAt.ShouldBe(startedAt);
        retainedQueueItem.CompletedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotCancelNewerProcessingExecution_WhenSuccessorClaimsSameKey()
    {
        // Arrange
        await SetupDatabase(3105, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddMinutes(1);
        var successorCreatedAt = createdAt.AddMinutes(2);
        var successorStartedAt = successorCreatedAt.AddMinutes(1);
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = createdAt,
                StartedAt = startedAt,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        var deleting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, CancellationToken))
            .Returns(async () =>
            {
                deleting.TrySetResult();
                await resume.Task.WaitAsync(CancellationToken);
                return false;
            })
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());

        // Act
        var cancel = TestHandlerExecuteAsync(
            new CancelLibrarySyncJobCommand(library.Id) { ExpectedCreatedAt = createdAt }
        );
        try
        {
            await Task.WhenAny(deleting.Task, cancel).WaitAsync(CancellationToken);
            deleting.Task.IsCompletedSuccessfully.ShouldBeTrue();
            await dbContext.LibrarySyncJobQueues.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.CreatedAt, successorCreatedAt)
                        .SetProperty(x => x.StartedAt, successorStartedAt),
                CancellationToken
            );
        }
        finally
        {
            resume.TrySetResult();
        }
        var result = await cancel;

        // Assert
        var successorKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, successorCreatedAt);
        Mock.Mock<IScheduler>().Verify(x => x.DeleteJob(successorKey, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>().Verify(x => x.Interrupt(successorKey, It.IsAny<CancellationToken>()), Times.Never());
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        var retainedExecution = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retainedExecution.Status.ShouldBe(LibrarySyncJobStatus.Processing);
        retainedExecution.CreatedAt.ShouldBe(successorCreatedAt);
        retainedExecution.StartedAt.ShouldBe(successorStartedAt);
        retainedExecution.CompletedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldCancelQueuedJob_WhenQuartzJobChangedStateBeforeDeletion()
    {
        // Arrange
        await SetupDatabase(3100, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var queueItem = new LibrarySyncJobQueue
        {
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Queued,
            CreatedAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc),
            ErrorMessage = "Stale queued details",
            IsServerOffline = true,
        };
        await dbContext.LibrarySyncJobQueues.AddAsync(queueItem, CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);
        var createdAt = queueItem.CreatedAt;
        var persistedBeforeCancellation = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.CreatedAt,
                x.ErrorMessage,
                x.IsServerOffline,
            })
            .SingleAsync(CancellationToken);
        persistedBeforeCancellation.ShouldBe(
            new
            {
                PlexLibraryId = library.Id,
                Status = LibrarySyncJobStatus.Queued,
                queueItem.CreatedAt,
                ErrorMessage = (string?)"Stale queued details",
                IsServerOffline = true,
            }
        );
        var command = new CancelLibrarySyncJobCommand(library.Id, UserInitiated: true);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");

        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.Count == 1 && types[0] == RefreshDataType.PlexLibrarySyncStatus
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var updatedQueueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        updatedQueueItem.PlexLibraryId.ShouldBe(library.Id);
        updatedQueueItem.Status.ShouldBe(LibrarySyncJobStatus.Cancelled);
        updatedQueueItem.CreatedAt.ShouldBe(queueItem.CreatedAt);
        updatedQueueItem.ForceMediaRefresh.ShouldBeFalse();
        updatedQueueItem.StartedAt.ShouldBeNull();
        updatedQueueItem.CompletedAt.ShouldNotBeNull();
        updatedQueueItem.ErrorMessage.ShouldBeNull();
        updatedQueueItem.IsServerOffline.ShouldBeFalse();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(LibrarySyncJobStatus.Processing, false)]
    [Arguments(LibrarySyncJobStatus.Queued, false)]
    [Arguments(LibrarySyncJobStatus.Queued, true)]
    public async Task ShouldPreserveNewerWork_WhenQueuedJobChangesDuringCancellation(
        LibrarySyncJobStatus nextStatus,
        bool promoteInPlace
    )
    {
        // Arrange
        await SetupDatabase(3107, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var nextAdmission =
            nextStatus == LibrarySyncJobStatus.Queued && !promoteInPlace ? createdAt.AddMinutes(1) : createdAt;
        DateTime? startedAt = nextStatus == LibrarySyncJobStatus.Processing ? createdAt.AddMinutes(1) : null;
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
                ForceMediaRefresh = !promoteInPlace,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .SetupSequence(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(false);
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns(
                async (FireInstanceQuery _, CancellationToken _) =>
                {
                    await dbContext
                        .LibrarySyncJobQueues.Where(x =>
                            x.PlexServerId == library.PlexServerId && x.PlexLibraryId == library.Id
                        )
                        .ExecuteUpdateAsync(
                            s =>
                                s.SetProperty(x => x.Status, nextStatus)
                                    .SetProperty(x => x.CreatedAt, nextAdmission)
                                    .SetProperty(x => x.ForceMediaRefresh, true)
                                    .SetProperty(x => x.StartedAt, startedAt),
                            CancellationToken.None
                        );
                    return new PagedResult<FireInstance>([], false);
                }
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CancelLibrarySyncJobCommand(library.Id, UserInitiated: true));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        var retainedExecution = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retainedExecution.Status.ShouldBe(nextStatus);
        retainedExecution.CreatedAt.ShouldBe(nextAdmission);
        retainedExecution.ForceMediaRefresh.ShouldBeTrue();
        retainedExecution.StartedAt.ShouldBe(startedAt);
        retainedExecution.CompletedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()), Times.Exactly(2));
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCancelProcessingJob_WhenDeletionRaceInterruptsExecution(bool claimedDuringWait)
    {
        // Arrange
        await SetupDatabase(3101, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddMinutes(1);
        var queueItem = new LibrarySyncJobQueue
        {
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            Priority = 1,
            Status = claimedDuringWait ? LibrarySyncJobStatus.Queued : LibrarySyncJobStatus.Processing,
            CreatedAt = createdAt,
            StartedAt = claimedDuringWait ? null : startedAt,
            ForceMediaRefresh = true,
        };
        await dbContext.LibrarySyncJobQueues.AddAsync(queueItem, CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new CancelLibrarySyncJobCommand(library.Id, UserInitiated: true);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .SetupSequence(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                if (claimedDuringWait)
                    await dbContext.LibrarySyncJobQueues.ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(x => x.Status, LibrarySyncJobStatus.Processing)
                                .SetProperty(x => x.StartedAt, startedAt),
                        CancellationToken
                    );
                return false;
            })
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.Count == 1 && types[0] == RefreshDataType.PlexLibrarySyncStatus
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var updatedQueueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        updatedQueueItem.PlexLibraryId.ShouldBe(library.Id);
        updatedQueueItem.Status.ShouldBe(LibrarySyncJobStatus.Cancelled);
        updatedQueueItem.CreatedAt.ShouldBe(createdAt);
        updatedQueueItem.StartedAt.ShouldBe(startedAt);
        updatedQueueItem.CompletedAt.ShouldNotBeNull();
        updatedQueueItem.ErrorMessage.ShouldBeNull();
        updatedQueueItem.IsServerOffline.ShouldBeFalse();
        updatedQueueItem.ForceMediaRefresh.ShouldBeTrue();
        Mock.Mock<IScheduler>().Verify(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()), Times.Exactly(2));
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.LibrarySyncCancellationProcessed(
                        It.Is<LibrarySyncJobQueue>(q =>
                            q.PlexServerId == library.PlexServerId
                            && q.PlexLibraryId == library.Id
                            && q.CreatedAt == createdAt
                        ),
                        It.Is<ResultBase>(r => r.IsSuccess && r.Errors.Count == 0),
                        true,
                        LibrarySyncJobStatus.Cancelled,
                        false
                    ),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldCancelOnlyTargetedLibrary_AndAdvanceQueue(bool userInitiated, bool claimedBeforeDeletion)
    {
        // Arrange
        await SetupDatabase(3103, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var libraries = dbContext.PlexLibraries.OrderBy(x => x.Id).ToList();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddMinutes(1);
        await dbContext.LibrarySyncJobQueues.AddRangeAsync(
            libraries
                .Select(
                    (library, index) =>
                        new LibrarySyncJobQueue
                        {
                            PlexServerId = library.PlexServerId,
                            PlexLibraryId = library.Id,
                            Priority = index + 1,
                            Status = LibrarySyncJobStatus.Queued,
                            CreatedAt = createdAt,
                            ForceMediaRefresh = true,
                        }
                )
                .ToList(),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        var targetLibrary = libraries[0];
        var retainedLibrary = libraries[1];
        var queueItemsBeforeCancellation = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.ForceMediaRefresh,
            })
            .ToListAsync(CancellationToken);
        queueItemsBeforeCancellation.ShouldBe([
            new
            {
                PlexLibraryId = targetLibrary.Id,
                Status = LibrarySyncJobStatus.Queued,
                ForceMediaRefresh = true,
            },
            new
            {
                PlexLibraryId = retainedLibrary.Id,
                Status = LibrarySyncJobStatus.Queued,
                ForceMediaRefresh = true,
            },
        ]);
        var jobKey = LibrarySyncJob.GetJobKey(targetLibrary.PlexServerId, targetLibrary.Id, createdAt);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var requestToken = request.Token;
        Func<Task> cancelRequest = request.CancelAsync;
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.Is<CancellationToken>(t => !t.IsCancellationRequested)))
            .ReturnsAsync("test-scheduler")
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, requestToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.Interrupt(
                    jobKey,
                    It.Is<CancellationToken>(t => t.CanBeCanceled && t != requestToken && !t.IsCancellationRequested)
                )
            )
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, requestToken))
            .Returns(async () =>
            {
                if (claimedBeforeDeletion)
                {
                    (
                        await dbContext
                            .LibrarySyncJobQueues.Where(x => x.PlexLibraryId == targetLibrary.Id)
                            .ExecuteUpdateAsync(
                                s =>
                                    s.SetProperty(x => x.Status, LibrarySyncJobStatus.Processing)
                                        .SetProperty(x => x.StartedAt, startedAt),
                                CancellationToken
                            )
                    ).ShouldBe(1);
                    await cancelRequest();
                }
                return true;
            })
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.IsAny<FireInstanceQuery>(),
                    It.Is<CancellationToken>(t => !t.IsCancellationRequested)
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.Count == 1 && types[0] == RefreshDataType.PlexLibrarySyncStatus
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Mock.Create<CancelLibrarySyncJobCommandHandler>()
            .ExecuteAsync(new CancelLibrarySyncJobCommand(targetLibrary.Id, userInitiated), requestToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        requestToken.IsCancellationRequested.ShouldBe(claimedBeforeDeletion);
        var queueItems = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        queueItems
            .Select(x => (x.PlexLibraryId, x.Priority, x.Status, x.CreatedAt))
            .ShouldBe([
                (targetLibrary.Id, 1, LibrarySyncJobStatus.Cancelled, createdAt),
                (retainedLibrary.Id, 2, LibrarySyncJobStatus.Queued, createdAt),
            ]);
        queueItems[0].ForceMediaRefresh.ShouldBe(!userInitiated || claimedBeforeDeletion);
        queueItems[0].StartedAt.ShouldBe(claimedBeforeDeletion ? startedAt : null);
        queueItems[0].CompletedAt.ShouldNotBeNull();
        queueItems[1].ForceMediaRefresh.ShouldBeTrue();
        queueItems[1].StartedAt.ShouldBeNull();
        queueItems[1].CompletedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(LibrarySyncJobStatus.Completed, true)]
    [Arguments(LibrarySyncJobStatus.Cancelled, true)]
    [Arguments(LibrarySyncJobStatus.Cancelled, false)]
    public async Task ShouldPreserveTerminalHistory_WhenJobFinishesDuringCancellation(
        LibrarySyncJobStatus terminalStatus,
        bool isSuccessor
    )
    {
        // Arrange
        await SetupDatabase(3108, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var successorCreatedAt = isSuccessor ? createdAt.AddMinutes(2) : createdAt;
        var successorStartedAt = successorCreatedAt.AddSeconds(1);
        var successorCompletedAt = successorCreatedAt.AddMinutes(1);
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var before = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        before.CreatedAt.ShouldBe(createdAt);
        before.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
        var successorKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, successorCreatedAt);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler")
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, CancellationToken))
            .Returns(
                async (JobKey _, CancellationToken token) =>
                {
                    waiting.TrySetResult();
                    await resume.Task.WaitAsync(token);
                    return false;
                }
            )
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());

        // Act
        var cancel = TestHandlerExecuteAsync(new CancelLibrarySyncJobCommand(library.Id));
        try
        {
            await Task.WhenAny(waiting.Task, cancel).WaitAsync(CancellationToken);
            waiting.Task.IsCompletedSuccessfully.ShouldBeTrue();
            await dbContext.LibrarySyncJobQueues.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.CreatedAt, successorCreatedAt)
                        .SetProperty(x => x.Status, terminalStatus)
                        .SetProperty(x => x.ResumePending, terminalStatus == LibrarySyncJobStatus.Cancelled)
                        .SetProperty(x => x.StartedAt, successorStartedAt)
                        .SetProperty(x => x.CompletedAt, successorCompletedAt),
                CancellationToken
            );
        }
        finally
        {
            resume.TrySetResult();
        }
        var result = await cancel;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var retainedHistory = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retainedHistory.PlexServerId.ShouldBe(library.PlexServerId);
        retainedHistory.PlexLibraryId.ShouldBe(library.Id);
        retainedHistory.Status.ShouldBe(terminalStatus);
        retainedHistory.ResumePending.ShouldBe(isSuccessor && terminalStatus == LibrarySyncJobStatus.Cancelled);
        retainedHistory.CreatedAt.ShouldBe(successorCreatedAt);
        if (isSuccessor)
        {
            Mock.Mock<IScheduler>()
                .Verify(x => x.DeleteJob(successorKey, It.IsAny<CancellationToken>()), Times.Never());
            Mock.Mock<IScheduler>()
                .Verify(x => x.Interrupt(successorKey, It.IsAny<CancellationToken>()), Times.Never());
        }
        retainedHistory.CompletedAt.ShouldBe(successorCompletedAt);
        retainedHistory.StartedAt.ShouldBe(successorStartedAt);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.LibrarySyncCancellationProcessed(
                        It.Is<LibrarySyncJobQueue>(q => q.PlexLibraryId == library.Id && q.CreatedAt == createdAt),
                        It.Is<ResultBase>(r => r.IsSuccess && r.Errors.Count == 0),
                        false,
                        terminalStatus,
                        true
                    ),
                Times.Once()
            );
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnWaitFailure_WhenCompletionWaitThrowsNonCancellation()
    {
        // Arrange
        await SetupDatabase(3109, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = dbContext.PlexLibraries.Single();
        var createdAt = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddMinutes(1);
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = createdAt,
                StartedAt = startedAt,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);

        var before = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        before.Status.ShouldBe(LibrarySyncJobStatus.Processing);
        before.StartedAt.ShouldBe(startedAt);
        var failure = new InvalidOperationException("Scheduler firing query failed");
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler")
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromException<PagedResult<FireInstance>>(failure))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CancelLibrarySyncJobCommand(library.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.LibrarySyncCancellationProcessed(
                        It.Is<LibrarySyncJobQueue>(q => q.PlexLibraryId == library.Id && q.CreatedAt == createdAt),
                        result,
                        true,
                        null,
                        false
                    ),
                Times.Once()
            );
        var retainedQueueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retainedQueueItem.PlexServerId.ShouldBe(library.PlexServerId);
        retainedQueueItem.PlexLibraryId.ShouldBe(library.Id);
        retainedQueueItem.Status.ShouldBe(LibrarySyncJobStatus.Processing);
        retainedQueueItem.CreatedAt.ShouldBe(createdAt);
        retainedQueueItem.StartedAt.ShouldBe(startedAt);
        retainedQueueItem.CompletedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>().Verify(x => x.DeleteJob(jobKey, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }
}
