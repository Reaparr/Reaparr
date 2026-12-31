using Quartz;

namespace Reaparr.Application.UnitTests;

public class CheckQueuedPlexLibraryToSyncCommandUnitTests : BaseCommandUnitTest<CheckQueuedPlexLibraryToSyncCommand>
{
    [Test]
    public async Task ShouldKeepOneProcessingLibrary_WhenConcurrentChecksSelectDifferentLibraries()
    {
        // Arrange
        await SetupDatabase(55200, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var firstLibrary = libraries[0];
        var secondLibrary = libraries[1];
        var createdAt = new DateTime(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(
                (library, index) =>
                    new LibrarySyncJobQueue
                    {
                        PlexServerId = library.PlexServerId,
                        PlexLibraryId = library.Id,
                        Priority = index + 1,
                        Status = LibrarySyncJobStatus.Queued,
                        CreatedAt = createdAt,
                    }
            )
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var before = await dbContext
            .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
            .Select(x => new { x.PlexLibraryId, x.Status })
            .ToListAsync(CancellationToken);
        before.ShouldBe(
            libraries.Select(x => new { PlexLibraryId = x.Id, Status = LibrarySyncJobStatus.Queued }).ToList()
        );

        var firstKey = LibrarySyncJob.GetJobKey(firstLibrary.PlexServerId, firstLibrary.Id, createdAt);
        var secondKey = LibrarySyncJob.GetJobKey(secondLibrary.PlexServerId, secondLibrary.Id, createdAt);
        var firstCheckReachedClaim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstKeyChecks = 0;
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(firstKey, CancellationToken))
            .Returns(async () =>
            {
                if (Interlocked.Increment(ref firstKeyChecks) == 1)
                {
                    firstCheckReachedClaim.TrySetResult();
                    await releaseFirstCheck.Task.WaitAsync(CancellationToken);
                }

                return false;
            })
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(secondKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key.Equals(secondKey)
                        && job.JobDataMap.GetPayload<LibrarySyncJobPayload>()
                            == new LibrarySyncJobPayload(secondLibrary.PlexServerId, secondLibrary.Id)
                    ),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(secondKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        // Act
        var firstCheck = TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());
        Result secondResult;
        try
        {
            await firstCheckReachedClaim.Task.WaitAsync(CancellationToken);
            await dbContext
                .LibrarySyncJobQueues.Where(x => x.PlexLibraryId == secondLibrary.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Priority, 0), CancellationToken);
            secondResult = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());
        }
        finally
        {
            releaseFirstCheck.TrySetResult();
        }

        var firstResult = await firstCheck;

        // Assert
        firstResult.IsSuccess.ShouldBeTrue();
        firstResult.Errors.Count.ShouldBe(0);
        secondResult.IsSuccess.ShouldBeTrue();
        secondResult.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        after
            .Select(x => new { x.PlexLibraryId, x.Status })
            .ShouldBe([
                new { PlexLibraryId = firstLibrary.Id, Status = LibrarySyncJobStatus.Queued },
                new { PlexLibraryId = secondLibrary.Id, Status = LibrarySyncJobStatus.Processing },
            ]);
        after[0].StartedAt.ShouldBeNull();
        after[1].StartedAt.ShouldNotBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job => job.Key.Equals(firstKey)),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldScheduleHighestPriorityLibraryForEachServer_WhenLibrariesAreQueued()
    {
        // Arrange
        await SetupDatabase(55201, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext
            .PlexLibraries.OrderBy(x => x.PlexServerId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var selectedIds = libraries.GroupBy(x => x.PlexServerId).Select(x => x.Last().Id).ToList();
        var createdAt = new DateTime(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(library => new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = selectedIds.Contains(library.Id) ? 1 : 2,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
                IsServerOffline = true,
                ForceMediaRefresh = selectedIds.Contains(library.Id),
            })
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var before = await dbContext
            .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.IsServerOffline,
            })
            .ToListAsync(CancellationToken);
        before.ShouldBe(
            libraries
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    PlexLibraryId = x.Id,
                    Status = LibrarySyncJobStatus.Queued,
                    IsServerOffline = true,
                })
                .ToList()
        );

        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        foreach (var library in libraries.Where(x => selectedIds.Contains(x.Id)))
        {
            var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
            Mock.Mock<IScheduler>()
                .Setup(x => x.Exists(jobKey, CancellationToken))
                .ReturnsAsync(false)
                .Verifiable(Times.Exactly(2));
            Mock.Mock<IScheduler>()
                .Setup(x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job =>
                            job.Key.Equals(jobKey)
                            && job.JobDataMap.GetPayload<LibrarySyncJobPayload>()
                                == new LibrarySyncJobPayload(library.PlexServerId, library.Id)
                        ),
                        It.Is<ITrigger>(trigger => trigger.JobKey.Equals(jobKey)),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    )
                )
                .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.IsServerOffline,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        after
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.IsServerOffline,
            })
            .ShouldBe(
                libraries
                    .OrderBy(x => x.Id)
                    .Select(x => new
                    {
                        PlexLibraryId = x.Id,
                        Status = selectedIds.Contains(x.Id)
                            ? LibrarySyncJobStatus.Processing
                            : LibrarySyncJobStatus.Queued,
                        IsServerOffline = false,
                    })
                    .ToList()
            );
        foreach (var item in after)
        {
            if (selectedIds.Contains(item.PlexLibraryId))
                item.StartedAt.ShouldNotBeNull();
            else
                item.StartedAt.ShouldBeNull();
        }

        Mock.Mock<IScheduler>().Verify();
        foreach (var library in libraries.Where(x => !selectedIds.Contains(x.Id)))
        {
            var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
            Mock.Mock<IScheduler>().Verify(x => x.Exists(jobKey, It.IsAny<CancellationToken>()), Times.Never());
        }
    }

    [Test]
    public async Task ShouldKeepQueuedLibrariesWaiting_WhenServerIsOffline()
    {
        // Arrange
        await SetupDatabase(55202, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(library => new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = DateTime.UtcNow,
            })
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, false),
            CancellationToken
        );
        (
            await dbContext
                .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
                .Select(x => x.PlexLibraryId)
                .ToListAsync(CancellationToken)
        ).ShouldBe(libraries.Select(x => x.Id).ToList());

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.IsServerOffline,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            libraries
                .Select(x => new
                {
                    PlexLibraryId = x.Id,
                    Status = LibrarySyncJobStatus.Queued,
                    IsServerOffline = true,
                    StartedAt = (DateTime?)null,
                })
                .ToList()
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
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPreserveProcessingAndQueuedRows_WhenServerAlreadyHasAnActiveLibrary()
    {
        // Arrange
        await SetupDatabase(55203, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var startedAt = new DateTime(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(
                (library, index) =>
                    new LibrarySyncJobQueue
                    {
                        PlexServerId = library.PlexServerId,
                        PlexLibraryId = library.Id,
                        Priority = 1,
                        Status = index == 0 ? LibrarySyncJobStatus.Processing : LibrarySyncJobStatus.Queued,
                        CreatedAt = startedAt.AddMinutes(-1),
                        StartedAt = index == 0 ? startedAt : null,
                    }
            )
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var before = await dbContext
            .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        before.ShouldBe([
            new
            {
                PlexLibraryId = libraries[0].Id,
                Status = LibrarySyncJobStatus.Processing,
                StartedAt = (DateTime?)startedAt,
            },
            new
            {
                PlexLibraryId = libraries[1].Id,
                Status = LibrarySyncJobStatus.Queued,
                StartedAt = (DateTime?)null,
            },
        ]);

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (
            await dbContext
                .LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId)
                .Select(x => new
                {
                    x.PlexLibraryId,
                    x.Status,
                    x.StartedAt,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(before);
        Mock.Mock<IScheduler>().Verify(x => x.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments("shutdown")]
    [Arguments("shutdown-after-lookup")]
    [Arguments("unavailable")]
    [Arguments("transient")]
    [Arguments("cancelled")]
    public async Task ShouldPreserveUnclaimedWorkAndRespectCancellation_WhenInitialQuartzLookupFails(string failure)
    {
        // Arrange
        await SetupDatabase(55215, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Select(x => x.PlexServerId).Distinct().Count().ShouldBe(2);
        var createdAt = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        db.LibrarySyncJobQueues.AddRange(
            libraries.Select(x => new LibrarySyncJobQueue
            {
                PlexServerId = x.PlexServerId,
                PlexLibraryId = x.Id,
                CreatedAt = createdAt,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                ForceMediaRefresh = true,
            })
        );
        await db.SaveChangesAsync(CancellationToken);
        await db.PlexServerStatuses.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var before = await db
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        before
            .Select(x => (x.PlexServerId, x.PlexLibraryId, x.Status, x.StartedAt))
            .ShouldBe(libraries.Select(x => (x.PlexServerId, x.Id, LibrarySyncJobStatus.Queued, (DateTime?)null)));
        var keys = libraries.Select(x => LibrarySyncJob.GetJobKey(x.PlexServerId, x.Id, createdAt)).ToList();
        var lookups = new List<JobKey>();
        var scheduled = new List<(JobKey Job, JobKey Trigger, LibrarySyncJobPayload Payload)>();
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .SetupGet(x => x.Status)
            .Returns(() =>
                failure switch
                {
                    "shutdown" => SchedulerStatus.Shutdown,
                    "shutdown-after-lookup" when lookups.Count > 0 => SchedulerStatus.ShuttingDown,
                    _ => SchedulerStatus.Running,
                }
            );
        scheduler
            .Setup(x => x.Exists(It.IsAny<JobKey>(), CancellationToken))
            .Returns(
                (JobKey key, CancellationToken _) =>
                {
                    lookups.Add(key);
                    if (lookups.Count == 1 || (key.Equals(lookups[0]) && failure == "unavailable"))
                        return ValueTask.FromException<bool>(
                            failure == "cancelled"
                                ? new OperationCanceledException("Lookup cancelled")
                                : new InvalidOperationException("Scheduler unavailable")
                        );
                    return ValueTask.FromResult(false);
                }
            );
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Callback<IJobDetail, ITrigger, ScheduleJobOptions, CancellationToken>(
                (job, trigger, _, _) =>
                    scheduled.Add((job.Key, trigger.JobKey, job.JobDataMap.GetPayload<LibrarySyncJobPayload>()!))
            )
            .ReturnsAsync(DateTimeOffset.UnixEpoch);

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        var cancelled = failure is "cancelled" or "shutdown" or "shutdown-after-lookup";
        (result.IsSuccess, result.IsCancelled, result.Errors.Count).ShouldBe(
            (!cancelled, cancelled, cancelled ? 1 : 0)
        );
        var firstKey = lookups.FirstOrDefault() ?? keys[0];
        keys.ShouldContain(firstKey);
        var otherKey = keys.Single(x => !x.Equals(firstKey));
        lookups.ShouldBe(
            failure switch
            {
                "shutdown" => [],
                "cancelled" or "shutdown-after-lookup" => [firstKey],
                "transient" => [firstKey, firstKey, firstKey, otherKey, otherKey],
                _ => [firstKey, firstKey, otherKey, otherKey],
            }
        );
        var after = await db
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        after
            .Select(x => (x.PlexServerId, x.PlexLibraryId, x.CreatedAt, x.Priority, x.ForceMediaRefresh))
            .ShouldBe(
                before.Select(x => (x.PlexServerId, x.PlexLibraryId, x.CreatedAt, x.Priority, x.ForceMediaRefresh))
            );
        var expected = new List<(JobKey Job, JobKey Trigger, LibrarySyncJobPayload Payload)>();
        foreach (var row in after)
        {
            var key = LibrarySyncJob.GetJobKey(row.PlexServerId, row.PlexLibraryId, row.CreatedAt);
            var admitted = !cancelled && (failure == "transient" || key.Equals(otherKey));
            row.Status.ShouldBe(admitted ? LibrarySyncJobStatus.Processing : LibrarySyncJobStatus.Queued);
            row.StartedAt.HasValue.ShouldBe(admitted);
            row.CompletedAt.ShouldBeNull();
            if (admitted)
                expected.Add((key, key, new LibrarySyncJobPayload(row.PlexServerId, row.PlexLibraryId)));
        }
        scheduled.OrderBy(x => x.Job.Name).ShouldBe(expected.OrderBy(x => x.Job.Name));
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, false, true)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    public async Task ShouldRetrySchedulingFailureAndReleaseUnsuccessfulClaims(
        bool failsDuringLookup,
        bool cancelled,
        bool recovers
    )
    {
        // Arrange
        await SetupDatabase(55204, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var createdAt = new DateTime(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
                ForceMediaRefresh = true,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var before = await dbContext
            .LibrarySyncJobQueues.Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.StartedAt,
            })
            .SingleAsync(CancellationToken);
        before.ShouldBe(
            new
            {
                PlexLibraryId = library.Id,
                Status = LibrarySyncJobStatus.Queued,
                StartedAt = (DateTime?)null,
            }
        );
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
        var lookupCount = 0;
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .Returns(() =>
            {
                if (++lookupCount % 2 == 0 && failsDuringLookup)
                    return ValueTask.FromException<bool>(
                        cancelled
                            ? new OperationCanceledException()
                            : new InvalidOperationException("Scheduler unavailable")
                    );
                return new ValueTask<bool>(false);
            })
            .Verifiable(Times.Exactly(cancelled ? 2 : 4));
        var scheduleCount = 0;
        if (!failsDuringLookup)
            Mock.Mock<IScheduler>()
                .Setup(x =>
                    x.ScheduleJob(
                        It.Is<IJobDetail>(job =>
                            job.Key.Equals(jobKey)
                            && job.JobDataMap.GetPayload<LibrarySyncJobPayload>()
                                == new LibrarySyncJobPayload(library.PlexServerId, library.Id)
                        ),
                        It.Is<ITrigger>(trigger => trigger.JobKey.Equals(jobKey)),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    )
                )
                .Returns(() =>
                    ++scheduleCount == 2 && recovers
                        ? ValueTask.FromResult(DateTimeOffset.UtcNow)
                        : ValueTask.FromException<DateTimeOffset>(
                            cancelled
                                ? new OperationCanceledException()
                                : new InvalidOperationException("Scheduler unavailable")
                        )
                )
                .Verifiable(Times.Exactly(cancelled ? 1 : 2));

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        after.PlexLibraryId.ShouldBe(library.Id);
        after.PlexServerId.ShouldBe(library.PlexServerId);
        after.CreatedAt.ShouldBe(createdAt);
        after.Priority.ShouldBe(1);
        after.ForceMediaRefresh.ShouldBeTrue();
        after.CompletedAt.ShouldBeNull();
        after.ErrorMessage.ShouldBeNull();
        after.IsServerOffline.ShouldBeFalse();
        after.Status.ShouldBe(recovers ? LibrarySyncJobStatus.Processing : before.Status);
        if (recovers)
            after.StartedAt.ShouldNotBeNull();
        else
            after.StartedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        if (failsDuringLookup)
            Mock.Mock<IScheduler>()
                .Verify(
                    x =>
                        x.ScheduleJob(
                            It.IsAny<IJobDetail>(),
                            It.IsAny<ITrigger>(),
                            It.IsAny<ScheduleJobOptions>(),
                            It.IsAny<CancellationToken>()
                        ),
                    Times.Never()
                );
    }

    [Test]
    [Arguments("access-revoked-before-claim")]
    [Arguments("replaced-before-claim")]
    [Arguments("replaced-after-claim")]
    [Arguments("worker-started")]
    [Arguments("cancelled")]
    public async Task ShouldLeaveNewerStateUntouched_WhenQueueChangesDuringQuartzLookup(string change)
    {
        // Arrange
        await SetupDatabase(55211, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var createdAt = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var queue = dbContext.LibrarySyncJobQueues.AsNoTracking();
        var before = await queue.SingleAsync(CancellationToken);
        before.PlexServerId.ShouldBe(library.PlexServerId);
        before.PlexLibraryId.ShouldBe(library.Id);
        before.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        before.CreatedAt.ShouldBe(createdAt);
        before.StartedAt.ShouldBeNull();
        var beforeClaim = change is "replaced-before-claim" or "access-revoked-before-claim";
        var expectedLookups = beforeClaim ? 1 : 2;
        var lookupCount = 0;
        var reachedLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .Returns(async () =>
            {
                if (++lookupCount != expectedLookups)
                    return false;

                reachedLookup.TrySetResult();
                await resumeLookup.Task.WaitAsync(CancellationToken);
                if (!beforeClaim)
                    throw new InvalidOperationException("Scheduler unavailable");
                return false;
            })
            .Verifiable(Times.Exactly(expectedLookups));

        // Act
        var dispatch = TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());
        var replacement = change is "replaced-before-claim" or "replaced-after-claim";
        var expectedCreatedAt = replacement ? createdAt.AddMinutes(1) : createdAt;
        var expectedStatus = change switch
        {
            "replaced-before-claim" or "access-revoked-before-claim" => LibrarySyncJobStatus.Queued,
            "cancelled" => LibrarySyncJobStatus.Cancelled,
            _ => LibrarySyncJobStatus.Processing,
        };
        DateTime? expectedStartedAt;
        DateTime? completedAt = null;
        try
        {
            await Task.WhenAny(reachedLookup.Task, dispatch).WaitAsync(CancellationToken);
            reachedLookup.Task.IsCompletedSuccessfully.ShouldBeTrue();
            var current = await queue.SingleAsync(CancellationToken);
            current.Status.ShouldBe(beforeClaim ? LibrarySyncJobStatus.Queued : LibrarySyncJobStatus.Processing);
            current.StartedAt.HasValue.ShouldBe(!beforeClaim);
            expectedStartedAt = change == "worker-started" ? current.StartedAt?.AddSeconds(1) : current.StartedAt;
            if (change == "cancelled")
                completedAt = current.StartedAt?.AddSeconds(1);
            if (change == "access-revoked-before-claim")
                (
                    await dbContext
                        .PlexAccountLibraries.Where(x => x.PlexLibraryId == library.Id)
                        .ExecuteDeleteAsync(CancellationToken)
                ).ShouldBe(1);
            else
                await queue.ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.CreatedAt, expectedCreatedAt)
                            .SetProperty(x => x.Status, expectedStatus)
                            .SetProperty(x => x.StartedAt, expectedStartedAt)
                            .SetProperty(x => x.CompletedAt, completedAt)
                            .SetProperty(x => x.ForceMediaRefresh, replacement),
                    CancellationToken
                );
        }
        finally
        {
            resumeLookup.TrySetResult();
        }
        var result = await dispatch;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await queue.SingleAsync(CancellationToken);
        after.PlexServerId.ShouldBe(library.PlexServerId);
        after.PlexLibraryId.ShouldBe(library.Id);
        after.Priority.ShouldBe(1);
        after.CreatedAt.ShouldBe(expectedCreatedAt);
        after.Status.ShouldBe(expectedStatus);
        after.StartedAt.ShouldBe(expectedStartedAt);
        after.CompletedAt.ShouldBe(completedAt);
        after.ForceMediaRefresh.ShouldBe(replacement);
        after.IsServerOffline.ShouldBeFalse();
        after.ErrorMessage.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldLeaveQueueUnclaimed_WhenQuartzAlreadyHasARunnableJob()
    {
        // Arrange
        await SetupDatabase(55205, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var createdAt = DateTime.UtcNow;
        dbContext.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var before = await dbContext
            .LibrarySyncJobQueues.Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.StartedAt,
            })
            .SingleAsync(CancellationToken);
        before.ShouldBe(
            new
            {
                PlexLibraryId = library.Id,
                Status = LibrarySyncJobStatus.Queued,
                StartedAt = (DateTime?)null,
            }
        );
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
        var triggerKey = new TriggerKey(jobKey.Name, jobKey.Group);
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.IsAny<TriggerQuery>(), CancellationToken))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [
                            new TriggerHeader(
                                triggerKey,
                                jobKey,
                                null,
                                "SIMPLE",
                                TriggerState.Normal,
                                DateTimeOffset.UtcNow,
                                null,
                                DateTimeOffset.UtcNow,
                                null,
                                null,
                                5,
                                null,
                                null,
                                0
                            ),
                        ],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (
            await dbContext
                .LibrarySyncJobQueues.Select(x => new
                {
                    x.PlexLibraryId,
                    x.Status,
                    x.StartedAt,
                })
                .SingleAsync(CancellationToken)
        ).ShouldBe(before);
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldAvoidScheduling_WhenThereAreNoQueuedLibraries()
    {
        // Arrange
        await SetupDatabase(55206);
        var dbContext = IDbContext;
        (await dbContext.LibrarySyncJobQueues.ToListAsync(CancellationToken)).ShouldBeEmpty();

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await dbContext.LibrarySyncJobQueues.ToListAsync(CancellationToken)).ShouldBeEmpty();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReleaseClaim_WhenExistingJobPreventsScheduling()
    {
        // Arrange
        await SetupDatabase(55207, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var createdAt = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = createdAt,
                ForceMediaRefresh = true,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var jobKey = LibrarySyncJob.GetJobKey(library.PlexServerId, library.Id, createdAt);
        var lookupCount = 0;
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(() => ++lookupCount == 2)
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        after.PlexLibraryId.ShouldBe(library.Id);
        after.PlexServerId.ShouldBe(library.PlexServerId);
        after.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        after.StartedAt.ShouldBeNull();
        after.CompletedAt.ShouldBeNull();
        after.CreatedAt.ShouldBe(createdAt);
        after.ForceMediaRefresh.ShouldBeTrue();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldSkipHigherPriorityLibrary_WhenDisabledOrInaccessible(bool disabled)
    {
        // Arrange
        await SetupDatabase(55208, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        if (disabled)
            await dbContext
                .PlexLibraries.Where(x => x.Id == libraries[1].Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        else
            await dbContext
                .PlexAccountLibraries.Where(x => x.PlexLibraryId == libraries[1].Id)
                .ExecuteDeleteAsync(CancellationToken);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(
                (library, index) =>
                    new LibrarySyncJobQueue
                    {
                        PlexServerId = library.PlexServerId,
                        PlexLibraryId = library.Id,
                        Priority = index == 1 ? 1 : 2,
                        Status = LibrarySyncJobStatus.Queued,
                        CreatedAt = DateTime.UtcNow,
                    }
            )
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var admissions = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        var enabledAdmission = admissions.Single(x => x.PlexLibraryId == libraries[0].Id);
        var skippedAdmission = admissions.Single(x => x.PlexLibraryId == libraries[1].Id);
        var enabledKey = LibrarySyncJob.GetJobKey(
            enabledAdmission.PlexServerId,
            enabledAdmission.PlexLibraryId,
            enabledAdmission.CreatedAt
        );
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(enabledKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => job.Key.Equals(enabledKey)),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(enabledKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        after
            .Select(x => new { x.PlexLibraryId, x.Status })
            .ShouldBe([
                new { PlexLibraryId = libraries[0].Id, Status = LibrarySyncJobStatus.Processing },
                new { PlexLibraryId = libraries[1].Id, Status = LibrarySyncJobStatus.Queued },
            ]);
        after[0].StartedAt.ShouldNotBeNull();
        after[1].StartedAt.ShouldBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.Exists(
                        LibrarySyncJob.GetJobKey(
                            skippedAdmission.PlexServerId,
                            skippedAdmission.PlexLibraryId,
                            skippedAdmission.CreatedAt
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldNotLetDisabledProcessingLibraryBlockEnabledQueueWork()
    {
        // Arrange
        await SetupDatabase(55209, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await dbContext
            .PlexLibraries.Where(x => x.Id == libraries[1].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        var startedAt = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);
        dbContext.LibrarySyncJobQueues.AddRange(
            new LibrarySyncJobQueue
            {
                PlexServerId = libraries[0].PlexServerId,
                PlexLibraryId = libraries[0].Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = startedAt,
            },
            new LibrarySyncJobQueue
            {
                PlexServerId = libraries[1].PlexServerId,
                PlexLibraryId = libraries[1].Id,
                Priority = 2,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = startedAt,
                StartedAt = startedAt,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var enabledKey = LibrarySyncJob.GetJobKey(libraries[0].PlexServerId, libraries[0].Id, startedAt);
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(enabledKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => job.Key.Equals(enabledKey)),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(enabledKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        after
            .Select(x => new { x.PlexLibraryId, x.Status })
            .ShouldBe([
                new { PlexLibraryId = libraries[0].Id, Status = LibrarySyncJobStatus.Processing },
                new { PlexLibraryId = libraries[1].Id, Status = LibrarySyncJobStatus.Processing },
            ]);
        after[0].StartedAt.ShouldNotBeNull();
        after[1].StartedAt.ShouldBe(startedAt);
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldNotAdmitDisabledParentServer_WhenEnabledServerIsQueued()
    {
        // Arrange
        await SetupDatabase(55210, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var servers = await dbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        await dbContext
            .PlexServers.Where(x => x.Id == servers[0].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(library => new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = DateTime.UtcNow,
            })
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        var admissions = await dbContext
            .LibrarySyncJobQueues.AsNoTracking()
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        var enabledLibrary = libraries.Single(x => x.PlexServerId == servers[1].Id);
        var enabledAdmission = admissions.Single(x => x.PlexLibraryId == enabledLibrary.Id);
        var disabledAdmission = admissions.Single(x => x.PlexServerId == libraries[0].PlexServerId);
        var enabledKey = LibrarySyncJob.GetJobKey(
            enabledAdmission.PlexServerId,
            enabledAdmission.PlexLibraryId,
            enabledAdmission.CreatedAt
        );
        Mock.Mock<IScheduler>().SetupGet(x => x.Status).Returns(SchedulerStatus.Running);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(enabledKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => job.Key.Equals(enabledKey)),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(enabledKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new CheckQueuedPlexLibraryToSyncCommand());
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexServerId,
                x.Status,
                x.StartedAt,
            })
            .ToListAsync(CancellationToken);
        after
            .Select(x => new { x.PlexServerId, x.Status })
            .ShouldBe([
                new { PlexServerId = libraries[0].PlexServerId, Status = LibrarySyncJobStatus.Queued },
                new { PlexServerId = libraries[1].PlexServerId, Status = LibrarySyncJobStatus.Processing },
            ]);
        after[0].StartedAt.ShouldBeNull();
        after[1].StartedAt.ShouldNotBeNull();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.Exists(
                        LibrarySyncJob.GetJobKey(
                            disabledAdmission.PlexServerId,
                            disabledAdmission.PlexLibraryId,
                            disabledAdmission.CreatedAt
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }
}
