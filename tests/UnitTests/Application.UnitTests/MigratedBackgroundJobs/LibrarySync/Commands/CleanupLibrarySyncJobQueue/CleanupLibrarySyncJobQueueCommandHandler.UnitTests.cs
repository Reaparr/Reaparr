using Quartz;

namespace Reaparr.Application.UnitTests;

public class CleanupLibrarySyncJobQueueCommandHandlerUnitTests : BaseCommandUnitTest<CleanupLibrarySyncJobQueueCommand>
{
    [Test]
    public async Task ShouldDeleteStaleJobsAndRequeueInterruptedRows_WhenRecoveringAtStartup()
    {
        // Arrange
        await SetupDatabase(2001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 5;
            config.PlexAccountCount = 1;
        });

        // Use a single context instance to ensure data is saved and visible
        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddHours(1);
        var completedAt = createdAt.AddHours(2);

        await dbContext.LibrarySyncJobQueues.AddRangeAsync(
            [
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[0].Id,
                    Priority = 1,
                    Status = LibrarySyncJobStatus.Completed,
                    CreatedAt = createdAt,
                    CompletedAt = completedAt,
                    ForceMediaRefresh = true,
                },
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[1].Id,
                    Priority = 2,
                    Status = LibrarySyncJobStatus.Failed,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    CompletedAt = completedAt,
                    IsServerOffline = true,
                    ErrorMessage = "failed sync",
                    ForceMediaRefresh = true,
                },
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[2].Id,
                    Priority = 3,
                    Status = LibrarySyncJobStatus.Processing,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    IsServerOffline = true,
                },
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[3].Id,
                    Priority = 4,
                    Status = LibrarySyncJobStatus.Queued,
                    CreatedAt = createdAt,
                    ForceMediaRefresh = true,
                },
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[4].Id,
                    Priority = 5,
                    Status = LibrarySyncJobStatus.Cancelled,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    CompletedAt = completedAt,
                    IsServerOffline = true,
                    ErrorMessage = "user cancelled",
                    ForceMediaRefresh = true,
                },
            ],
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        // Verify the items were saved
        var before = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Priority,
                x.Status,
                x.CreatedAt,
                x.StartedAt,
                x.CompletedAt,
                x.IsServerOffline,
                x.ErrorMessage,
                x.ForceMediaRefresh,
            })
            .ToListAsync(CancellationToken);
        before.Count.ShouldBe(5);
        before.Select(x => x.PlexLibraryId).ShouldBe(libraries.Select(x => x.Id).ToList());
        before
            .Select(x => x.Status)
            .ShouldBe([
                LibrarySyncJobStatus.Completed,
                LibrarySyncJobStatus.Failed,
                LibrarySyncJobStatus.Processing,
                LibrarySyncJobStatus.Queued,
                LibrarySyncJobStatus.Cancelled,
            ]);

        var staleJobKeys = new[]
        {
            LibrarySyncJob.GetJobKey(server.Id, libraries[1].Id, createdAt),
            LibrarySyncJob.GetJobKey(server.Id, libraries[2].Id, createdAt),
            new JobKey("orphaned-library-sync", nameof(JobTypes.LibrarySyncJob)),
        };
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(
                new PagedResult<JobHeader>(
                    staleJobKeys
                        .Select(key => new JobHeader(
                            key,
                            null,
                            typeof(LibrarySyncJob).FullName!,
                            false,
                            true,
                            false,
                            true
                        ))
                        .ToArray(),
                    false
                )
            )
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.DeleteJobs(
                    It.Is<IReadOnlyCollection<JobKey>>(keys => keys.SequenceEqual(staleJobKeys)),
                    CancellationToken
                )
            )
            .ReturnsAsync(staleJobKeys.ToList())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(new List<RefreshDataType> { RefreshDataType.PlexLibrarySyncStatus })
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        // Use AsNoTracking to see ExecuteDeleteAsync and ExecuteUpdateAsync changes
        var after = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Priority,
                x.Status,
                x.CreatedAt,
                x.StartedAt,
                x.CompletedAt,
                x.IsServerOffline,
                x.ErrorMessage,
                x.ForceMediaRefresh,
            })
            .ToListAsync(CancellationToken);
        // Completed items should be deleted, failed and processing items requeued, and queued/cancelled items retained.
        after.Count.ShouldBe(4);
        after
            .Select(x => x.PlexLibraryId)
            .ShouldBe([libraries[1].Id, libraries[2].Id, libraries[3].Id, libraries[4].Id]);

        var requeuedFailed = after.Single(x => x.PlexLibraryId == libraries[1].Id);
        requeuedFailed.Priority.ShouldBe(2);
        requeuedFailed.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        requeuedFailed.CreatedAt.ShouldBeGreaterThan(createdAt);
        requeuedFailed.StartedAt.ShouldBeNull();
        requeuedFailed.CompletedAt.ShouldBeNull();
        requeuedFailed.IsServerOffline.ShouldBeFalse();
        requeuedFailed.ErrorMessage.ShouldBeNull();
        requeuedFailed.ForceMediaRefresh.ShouldBeTrue();

        var requeuedProcessing = after.Single(x => x.PlexLibraryId == libraries[2].Id);
        requeuedProcessing.Priority.ShouldBe(3);
        requeuedProcessing.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        requeuedProcessing.CreatedAt.ShouldBeGreaterThan(createdAt);
        requeuedProcessing.StartedAt.ShouldBeNull();
        requeuedProcessing.CompletedAt.ShouldBeNull();
        requeuedProcessing.IsServerOffline.ShouldBeFalse();
        requeuedProcessing.ErrorMessage.ShouldBeNull();
        requeuedProcessing.ForceMediaRefresh.ShouldBeFalse();

        var remainingQueued = after.Single(x => x.PlexLibraryId == libraries[3].Id);
        remainingQueued.ShouldBe(
            new
            {
                PlexLibraryId = libraries[3].Id,
                Priority = 4,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
                StartedAt = (DateTime?)null,
                CompletedAt = (DateTime?)null,
                IsServerOffline = false,
                ErrorMessage = (string?)null,
                ForceMediaRefresh = true,
            }
        );

        var remainingCancelled = after.Single(x => x.PlexLibraryId == libraries[4].Id);
        remainingCancelled.ShouldBe(
            new
            {
                PlexLibraryId = libraries[4].Id,
                Priority = 5,
                Status = LibrarySyncJobStatus.Cancelled,
                CreatedAt = createdAt,
                StartedAt = (DateTime?)startedAt,
                CompletedAt = (DateTime?)completedAt,
                IsServerOffline = true,
                ErrorMessage = (string?)"user cancelled",
                ForceMediaRefresh = true,
            }
        );

        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReturnFailureAndLeaveQueueUnchanged_WhenDeletingStaleJobsReturnsFalse()
    {
        // Arrange
        await SetupDatabase(2002, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        // Use a single context instance to ensure data is saved and visible
        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var createdAt = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddHours(1);
        await dbContext.LibrarySyncJobQueues.AddRangeAsync(
            [
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[0].Id,
                    Priority = 1,
                    Status = LibrarySyncJobStatus.Failed,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    ErrorMessage = "failed sync",
                    ForceMediaRefresh = true,
                },
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = libraries[1].Id,
                    Priority = 2,
                    Status = LibrarySyncJobStatus.Processing,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    ForceMediaRefresh = false,
                },
            ],
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        var staleJobKey = LibrarySyncJob.GetJobKey(server.Id, libraries[0].Id, createdAt);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(
                new PagedResult<JobHeader>(
                    [new JobHeader(staleJobKey, null, typeof(LibrarySyncJob).FullName!, false, true, false, true)],
                    false
                )
            )
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.DeleteJobs(
                    It.Is<IReadOnlyCollection<JobKey>>(keys => keys.SequenceEqual(new[] { staleJobKey })),
                    CancellationToken
                )
            )
            .ReturnsAsync(new List<JobKey>())
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.Exists(staleJobKey, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);

        // Use AsNoTracking to inspect the persisted queue state after cleanup
        var after = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Priority,
                x.Status,
                x.CreatedAt,
                x.StartedAt,
                x.CompletedAt,
                x.IsServerOffline,
                x.ErrorMessage,
                x.ForceMediaRefresh,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe([
            new
            {
                PlexLibraryId = libraries[0].Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Failed,
                CreatedAt = createdAt,
                StartedAt = (DateTime?)startedAt,
                CompletedAt = (DateTime?)null,
                IsServerOffline = false,
                ErrorMessage = (string?)"failed sync",
                ForceMediaRefresh = true,
            },
            new
            {
                PlexLibraryId = libraries[1].Id,
                Priority = 2,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = createdAt,
                StartedAt = (DateTime?)startedAt,
                CompletedAt = (DateTime?)null,
                IsServerOffline = false,
                ErrorMessage = (string?)null,
                ForceMediaRefresh = false,
            },
        ]);

        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
    }

    [Test]
    public async Task ShouldReturnCancellationAndLeaveQueueUnchanged_WhenDeletingStaleJobsIsCancelled()
    {
        // Arrange
        await SetupDatabase(2006, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var createdAt = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddHours(1);

        await dbContext.LibrarySyncJobQueues.AddRangeAsync(
            [
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.Id,
                    PlexLibraryId = library.Id,
                    Priority = 1,
                    Status = LibrarySyncJobStatus.Processing,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                },
            ],
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        var staleJobKey = LibrarySyncJob.GetJobKey(server.Id, library.Id, createdAt);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(
                new PagedResult<JobHeader>(
                    [new JobHeader(staleJobKey, null, typeof(LibrarySyncJob).FullName!, false, true, false, true)],
                    false
                )
            )
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.DeleteJobs(It.IsAny<IReadOnlyCollection<JobKey>>(), CancellationToken))
            .ThrowsAsync(new OperationCanceledException())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);

        var retained = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        retained.Status.ShouldBe(LibrarySyncJobStatus.Processing);
        retained.CreatedAt.ShouldBe(createdAt);
        retained.StartedAt.ShouldBe(startedAt);
        retained.CompletedAt.ShouldBeNull();

        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
    }

    [Test]
    [Arguments("no-token")]
    [Arguments("disabled-library")]
    [Arguments("disabled-server")]
    [Arguments("deleting-server")]
    public async Task ShouldRequeueInterruptedProcessingRowButLeaveFailedRowDormant_WhenLibraryIsNotSyncable(
        string reason
    )
    {
        // Arrange
        await SetupDatabase(2005, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var db = IDbContext;
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        switch (reason)
        {
            case "no-token":
                await db.PlexAccountServers.ExecuteDeleteAsync(CancellationToken);
                break;
            case "disabled-library":
                await db.PlexLibraries.ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.IsEnabled, false),
                    CancellationToken
                );
                break;
            case "disabled-server":
                await db.PlexServers.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);
                break;
            case "deleting-server":
                await db.PlexServers.ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Deleting),
                    CancellationToken
                );
                break;
        }
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);

        var createdAt = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var startedAt = createdAt.AddHours(1);
        await db.LibrarySyncJobQueues.AddRangeAsync(
            [
                new LibrarySyncJobQueue
                {
                    PlexServerId = libraries[0].PlexServerId,
                    PlexLibraryId = libraries[0].Id,
                    Priority = 1,
                    Status = LibrarySyncJobStatus.Failed,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    ErrorMessage = "Previous failure",
                    ForceMediaRefresh = true,
                },
                new LibrarySyncJobQueue
                {
                    PlexServerId = libraries[1].PlexServerId,
                    PlexLibraryId = libraries[1].Id,
                    Priority = 2,
                    Status = LibrarySyncJobStatus.Processing,
                    CreatedAt = createdAt,
                    StartedAt = startedAt,
                    IsServerOffline = true,
                    PendingCancellationAccountId = accountId,
                },
            ],
            CancellationToken
        );
        await db.SaveChangesAsync(CancellationToken);

        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<JobHeader>([], false));
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(new List<RefreshDataType> { RefreshDataType.PlexLibrarySyncStatus })
            )
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var rows = await db
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        rows.Select(x => (x.PlexServerId, x.PlexLibraryId)).ShouldBe(libraries.Select(x => (x.PlexServerId, x.Id)));

        var dormantFailed = rows.Single(x => x.PlexLibraryId == libraries[0].Id);
        dormantFailed.Status.ShouldBe(LibrarySyncJobStatus.Failed);
        dormantFailed.Priority.ShouldBe(1);
        dormantFailed.CreatedAt.ShouldBe(createdAt);
        dormantFailed.StartedAt.ShouldBe(startedAt);
        dormantFailed.ErrorMessage.ShouldBe("Previous failure");
        dormantFailed.ForceMediaRefresh.ShouldBeTrue();

        var requeuedProcessing = rows.Single(x => x.PlexLibraryId == libraries[1].Id);
        requeuedProcessing.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        requeuedProcessing.Priority.ShouldBe(2);
        requeuedProcessing.PendingCancellationAccountId.ShouldBe(accountId);
        requeuedProcessing.CreatedAt.ShouldBeGreaterThan(createdAt);
        requeuedProcessing.StartedAt.ShouldBeNull();
        requeuedProcessing.CompletedAt.ShouldBeNull();
        requeuedProcessing.IsServerOffline.ShouldBeFalse();
        requeuedProcessing.ErrorMessage.ShouldBeNull();
        requeuedProcessing.ForceMediaRefresh.ShouldBeFalse();
        Mock.Mock<IScheduler>().Verify(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken), Times.Once());
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>()
            .Verify(
                x =>
                    x.SendRefreshNotificationAsync(new List<RefreshDataType> { RefreshDataType.PlexLibrarySyncStatus }),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldLeaveFailedSyncDormantUntilAccessReturns_WhenRecoveringAtStartup()
    {
        await SetupDatabase(2004, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var db = IDbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var link = await db.PlexAccountServers.SingleAsync(CancellationToken);
        await db.PlexAccountServers.ExecuteDeleteAsync(CancellationToken);
        var created = DateTime.UnixEpoch;
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Failed,
                CreatedAt = created,
                ErrorMessage = "Previous failure",
                ForceMediaRefresh = true,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<JobHeader>([], false));
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(new List<RefreshDataType> { RefreshDataType.PlexLibrarySyncStatus })
            )
            .Returns(Task.CompletedTask);

        (await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand())).IsSuccess.ShouldBeTrue();
        var dormant = await db.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        dormant.Status.ShouldBe(LibrarySyncJobStatus.Failed);
        dormant.CreatedAt.ShouldBe(created);
        dormant.ErrorMessage.ShouldBe("Previous failure");
        (await db.PlexLibraries.SingleAsync(CancellationToken)).MovieCount.ShouldBe(1);

        db.PlexAccountServers.Add(link);
        await db.SaveChangesAsync(CancellationToken);
        (await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand())).IsSuccess.ShouldBeTrue();
        var resumed = await db.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        resumed.PlexLibraryId.ShouldBe(library.Id);
        resumed.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        resumed.ForceMediaRefresh.ShouldBeTrue();
        resumed.ErrorMessage.ShouldBeNull();
    }

    [Test]
    public async Task ShouldNotifyAndLeaveQueueEmpty_WhenNoRowsOrStaleJobsExist()
    {
        // Arrange
        await SetupDatabase(2003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<JobHeader>([], false))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(new List<RefreshDataType> { RefreshDataType.PlexLibrarySyncStatus })
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CleanupLibrarySyncJobQueueCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await IDbContext.LibrarySyncJobQueues.AsNoTracking().ToListAsync(CancellationToken)).ShouldBeEmpty();

        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x => x.DeleteJobs(It.IsAny<IReadOnlyCollection<JobKey>>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>().Verify();
    }
}
