using System.Diagnostics;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class CheckPlexLibrariesForUpdatesJobUnitTests : BaseUnitTest<CheckPlexLibrariesForUpdatesJob>
{
    private static IJobExecutionContext SetupJobContext(CancellationToken cancellationToken = default)
    {
        var context = new Mock<IJobExecutionContext>();
        context
            .SetupGet(x => x.JobDetail)
            .Returns(
                JobBuilder
                    .Create<CheckPlexLibrariesForUpdatesJob>()
                    .WithIdentity(nameof(CheckPlexLibrariesForUpdatesJob))
                    .Build()
            );
        context.SetupGet(x => x.FireInstanceId).Returns("test-fire-instance");
        context.SetupGet(x => x.CancellationToken).Returns(cancellationToken);
        context.SetupGet(x => x.MergedJobDataMap).Returns(new JobDataMap());
        context.SetupProperty(x => x.Result);
        return context.Object;
    }

    private void SetupBeginJob(int executions = 1)
    {
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.BeginJob(
                    TelemetryActivity.LibraryUpdateCheck,
                    It.IsAny<(ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId)>()
                )
            )
            .Returns((IDisposable?)null)
            .Verifiable(Times.Exactly(executions));
    }

    [Test]
    public async Task ShouldRefreshLibraryAccessForEnabledServers_WhenAutoSyncIsEnabled()
    {
        // Arrange
        await SetupDatabase(4501, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
        });
        var dbContext = IDbContext;

        await dbContext
            .PlexServers.IgnoreQueryFilters()
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, true), CancellationToken);

        var serverIds = await dbContext.PlexServers.Select(x => x.Id).ToListAsync(CancellationToken);
        var accountId = await dbContext
            .PlexAccounts.IgnoreQueryFilters()
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);

        await dbContext.PlexAccountServers.IgnoreQueryFilters().ExecuteDeleteAsync(CancellationToken);
        dbContext.PlexAccountServers.AddRange(
            serverIds.Select(serverId => new PlexAccountServer
            {
                PlexAccountId = accountId,
                PlexServerId = serverId,
                AuthToken = $"token-{serverId}",
                AuthTokenCreationDate = DateTime.UtcNow,
                IsServerOwned = true,
            })
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(cmd =>
                        cmd.PlexAccountId == accountId && serverIds.Contains(cmd.PlexServerId)
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(Times.Exactly(2));
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        var context = SetupJobContext();

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldSkipServerWithoutTokenMapping_WhenRefreshingLibraryAccess()
    {
        // Arrange
        await SetupDatabase(4503, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
        });
        var dbContext = IDbContext;

        await dbContext
            .PlexServers.IgnoreQueryFilters()
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, true), CancellationToken);

        var serverIds = await dbContext.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var accountId = await dbContext
            .PlexAccounts.IgnoreQueryFilters()
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);

        await dbContext.PlexAccountServers.IgnoreQueryFilters().ExecuteDeleteAsync(CancellationToken);
        dbContext.PlexAccountServers.Add(
            new PlexAccountServer
            {
                PlexAccountId = accountId,
                PlexServerId = serverIds[0],
                AuthToken = "token-mapped",
                AuthTokenCreationDate = DateTime.UtcNow,
                IsServerOwned = true,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(cmd =>
                        cmd.PlexAccountId == accountId && cmd.PlexServerId == serverIds[0]
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        var context = SetupJobContext();

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldQueueOnlyOutdatedLibraries_WhenMarkedByRefresh()
    {
        // Arrange
        var now = DateTime.UtcNow;
        await SetupDatabase(4502, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 4;
            config.PlexTvShowLibraryCount = 0;
        });
        var dbContext = IDbContext;

        await dbContext
            .PlexServers.IgnoreQueryFilters()
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, true), CancellationToken);

        var serverId = await dbContext.PlexServers.Select(x => x.Id).FirstAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries[0].PlexServerId = serverId;
        libraries[0].UpdatedAt = now;
        libraries[0].ContentChangedAt = 10;
        libraries[0].SyncedAt = now.AddHours(-2);
        libraries[0].Outdated = true;
        libraries[1].PlexServerId = serverId;
        libraries[1].UpdatedAt = now;
        libraries[1].ContentChangedAt = 20;
        libraries[1].SyncedAt = now.AddHours(-2);
        libraries[1].Outdated = true;
        libraries[2].PlexServerId = serverId;
        libraries[2].UpdatedAt = now;
        libraries[2].ContentChangedAt = 20;
        libraries[2].SyncedAt = now.AddHours(1);
        libraries[2].Outdated = false;
        libraries[3].PlexServerId = serverId;
        libraries[3].UpdatedAt = now;
        libraries[3].ContentChangedAt = 0;
        libraries[3].SyncedAt = now.AddHours(1);
        libraries[3].Outdated = false;
        var expectedLibraryIds = libraries.Take(2).Select(x => x.Id).ToList();

        var accountId = await dbContext
            .PlexAccounts.IgnoreQueryFilters()
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);
        await dbContext.PlexAccountServers.IgnoreQueryFilters().ExecuteDeleteAsync(CancellationToken);
        dbContext.PlexAccountServers.Add(
            new PlexAccountServer
            {
                PlexAccountId = accountId,
                PlexServerId = serverId,
                AuthToken = "token-outdated",
                AuthTokenCreationDate = DateTime.UtcNow,
                IsServerOwned = true,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();

        var report = new PlexLibraryAccessRapport("account", serverId, "server");
        foreach (var library in libraries)
            report.AddUpdated(library.Id, library.Title);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(cmd =>
                        cmd.PlexAccountId == accountId && cmd.PlexServerId == serverId
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [report], OfflineServers = [] }))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<QueueLibrarySyncJobCommand>(cmd =>
                        cmd.PlexLibraryIds.OrderBy(id => id).SequenceEqual(expectedLibraryIds.OrderBy(id => id))
                        && cmd.Trigger == TelemetryTrigger.Scheduled
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var context = SetupJobContext();

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldQueueChangedSectionsOnceAcrossEligibleAccounts_WhenVisibilityDiffers(
        bool firstFails,
        bool revokeA
    )
    {
        // The second account sees B and C, and may have just lost A. Only B and C changed on Plex.
        await SetupDatabase(4506, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 5;
            config.PlexMovieLibraryCount = 3;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == accounts[2])
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == accounts[3])
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsValidated, false), CancellationToken);
        await db
            .PlexAccountServers.Where(x => x.PlexAccountId == accounts[4])
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AuthToken, "  "), CancellationToken);
        var lastSync = DateTime.UtcNow.AddDays(-1);
        await db.PlexLibraries.ExecuteUpdateAsync(
            s =>
                s.SetProperty(x => x.SyncedAt, lastSync)
                    .SetProperty(x => x.ContentChangedAt, 10L)
                    .SetProperty(x => x.SyncedContentChangedAt, 10L)
                    .SetProperty(x => x.Outdated, false),
            CancellationToken
        );
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var a = libraries[0];
        var b = libraries[1];
        var shared = libraries[2];
        await db
            .PlexAccountLibraries.Where(x =>
                (x.PlexAccountId == accounts[0] && x.PlexLibraryId == b.Id)
                || (!revokeA && x.PlexAccountId == accounts[1] && x.PlexLibraryId == a.Id)
            )
            .ExecuteDeleteAsync(CancellationToken);
        if (firstFails)
            await db
                .PlexLibraries.Where(x => x.Id == a.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Outdated, true), CancellationToken);

        var firstSections = new List<PlexLibrary> { a, shared }.ToApiLibraries(lastSync.AddHours(1));
        firstSections[1].ContentChangedAt = 11;
        var secondSections = new List<PlexLibrary> { b, shared }.ToApiLibraries(lastSync.AddHours(1), 11);
        var executor = Mock.Mock<ICommandExecutor>();
        if (revokeA)
        {
            Mock.SetupCommand(It.IsAny<InvalidateLibraryComparisonJobsCommand>)
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
            Mock.SetupCommand(() => new ScheduleAffectedLibraryComparisonJobsCommand(a.Id))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        var refresh = Mock.Create<RefreshLibraryAccessHandler>();
        var reconcile = Mock.Create<AddOrUpdatePlexLibrariesCommandHandler>();
        var queue = Mock.Create<QueueLibrarySyncJobCommandHandler>();
        executor
            .Setup(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result<PlexLibraryAccessRefreshResponse>> request, CancellationToken ct) =>
                    refresh.ExecuteAsync((RefreshLibraryAccessCommand)request, ct)
            )
            .Verifiable(Times.Exactly(2));
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(serverId, accounts[0]), CancellationToken))
            .ReturnsAsync(
                firstFails ? Result.Fail<List<PlexLibrary>>("First account unavailable") : Result.Ok(firstSections)
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(serverId, accounts[1]), CancellationToken))
            .ReturnsAsync(Result.Ok(secondSections))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<AddOrUpdatePlexLibrariesCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result<List<PlexLibraryAccessRapport>>> request, CancellationToken ct) =>
                    reconcile.ExecuteAsync((AddOrUpdatePlexLibrariesCommand)request, ct)
            );
        executor
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result> request, CancellationToken ct) =>
                    queue.ExecuteAsync((QueueLibrarySyncJobCommand)request, ct)
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupBeginJob();
        var context = SetupJobContext(CancellationToken);

        // Act
        await Sut.Execute(context, CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Completed);
        var jobs = await db.LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        jobs.Select(x => (x.PlexLibraryId, x.Status))
            .ShouldBe([(b.Id, LibrarySyncJobStatus.Queued), (shared.Id, LibrarySyncJobStatus.Queued)]);
        (
            await db.PlexLibraries.OrderBy(x => x.Id).Select(x => x.ContentChangedAt).ToArrayAsync(CancellationToken)
        ).ShouldBe([10L, 11L, 11L]);
        if (revokeA)
        {
            (
                await db
                    .PlexAccountLibraries.Where(x =>
                        x.PlexLibraryId == a.Id && (x.PlexAccountId == accounts[0] || x.PlexAccountId == accounts[1])
                    )
                    .Select(x => x.PlexAccountId)
                    .ToListAsync(CancellationToken)
            ).ShouldBe([accounts[0]]);
            var revoked = await db.PlexLibraryAccessHistoryEvents.SingleAsync(
                x => x.State == PlexAccessState.Revoked,
                CancellationToken
            );
            (revoked.PlexAccountId, revoked.PlexLibraryId).ShouldBe((accounts[1], (int?)a.Id));
        }
        executor.Verify(
            x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        executor.Verify(
            x =>
                x.Send(
                    It.Is<QueueLibrarySyncJobCommand>(command =>
                        command.PlexLibraryIds.Order().SequenceEqual(new[] { b.Id, shared.Id })
                    ),
                    CancellationToken
                ),
            Times.Once()
        );
        executor.Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.LibraryUpdateCheck),
                firstFails ? Times.Once() : Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRespectRepeatCancellation_WhenCheckingRestoredLibraries(bool grantStillInReport)
    {
        // Arrange
        await SetupDatabase(4510, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var cancelled = libraries[0];
        var restored = libraries[1];
        await db.PlexLibraries.ExecuteUpdateAsync(
            s =>
                s.SetProperty(x => x.Outdated, x => x.Id == cancelled.Id)
                    .SetProperty(x => x.SyncedAt, DateTime.UnixEpoch),
            CancellationToken
        );
        var report = new PlexLibraryAccessRapport("account", cancelled.PlexServerId, "server");
        foreach (var library in libraries)
        {
            db.LibrarySyncJobQueues.Add(
                new LibrarySyncJobQueue
                {
                    PlexServerId = library.PlexServerId,
                    PlexLibraryId = library.Id,
                    Priority = 1,
                    Status = LibrarySyncJobStatus.Cancelled,
                    CreatedAt = DateTime.UnixEpoch,
                    ResumePending = true,
                }
            );
            if (grantStillInReport)
                report.AddGranted(library.Id, library.Title);
            else
                report.AddUpdated(library.Id, library.Title);
        }
        await db.SaveChangesAsync(CancellationToken);
        var jobs = db.LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId);
        (await jobs.ToListAsync(CancellationToken))
            .Select(x => (x.PlexLibraryId, x.Status, x.ResumePending))
            .ShouldBe([
                (cancelled.Id, LibrarySyncJobStatus.Cancelled, true),
                (restored.Id, LibrarySyncJobStatus.Cancelled, true),
            ]);
        var cancel = Mock.Create<CancelLibrarySyncJobCommandHandler>();
        var queue = Mock.Create<QueueLibrarySyncJobCommandHandler>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(c =>
                        c.PlexAccountId == accountId && c.PlexServerId == cancelled.PlexServerId && c.DeferLibrarySync
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [report], OfflineServers = [] }))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result> request, CancellationToken ct) =>
                    queue.ExecuteAsync((QueueLibrarySyncJobCommand)request, ct)
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupBeginJob();
        var context = SetupJobContext(CancellationToken);

        // Act: cancel after the grant commits, before this check or the next one admits the jobs.
        var result = await cancel.ExecuteAsync(new CancelLibrarySyncJobCommand(cancelled.Id), CancellationToken);
        await Sut.Execute(context, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Completed);
        (await jobs.ToListAsync(CancellationToken))
            .Select(x => (x.PlexLibraryId, x.Status, x.ResumePending))
            .ShouldBe([
                (cancelled.Id, LibrarySyncJobStatus.Cancelled, false),
                (restored.Id, LibrarySyncJobStatus.Queued, false),
            ]);
        executor.Verify();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldResumePendingAndRestoredLibrariesWithoutReactivatingUserCancellations()
    {
        // Arrange
        await SetupDatabase(4507, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 5;
        });
        using var db = IDbContext;
        await db.PlexLibraries.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.Outdated, false).SetProperty(x => x.SyncedAt, (DateTime?)null),
            CancellationToken
        );
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var report = new PlexLibraryAccessRapport("account", libraries[0].PlexServerId, "server");
        LibrarySyncJobStatus[] statuses =
        [
            LibrarySyncJobStatus.Queued,
            LibrarySyncJobStatus.Failed,
            LibrarySyncJobStatus.Cancelled,
            LibrarySyncJobStatus.Cancelled,
        ];
        for (var i = 0; i < statuses.Length; i++)
        {
            var library = libraries[i];
            db.LibrarySyncJobQueues.Add(
                new LibrarySyncJobQueue
                {
                    PlexServerId = library.PlexServerId,
                    PlexLibraryId = library.Id,
                    CreatedAt = DateTime.UtcNow,
                    Priority = 1,
                    Status = statuses[i],
                    ResumePending = i == 2,
                }
            );
            if (i == 2)
                report.AddGranted(library.Id, library.Title);
            else
                report.AddUpdated(library.Id, library.Title);
        }
        report.AddGranted(libraries[4].Id, libraries[4].Title);
        await db.SaveChangesAsync(CancellationToken);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [report], OfflineServers = [] }));
        QueueLibrarySyncJobCommand? submitted = null;
        executor
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), CancellationToken))
            .Callback<ICommand<Result>, CancellationToken>(
                (request, _) => submitted = (QueueLibrarySyncJobCommand)request
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupBeginJob();
        var context = SetupJobContext(CancellationToken);

        // Act
        await Sut.Execute(context, CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Completed);
        submitted
            .ShouldNotBeNull()
            .PlexLibraryIds.Order()
            .ShouldBe([libraries[0].Id, libraries[1].Id, libraries[2].Id, libraries[4].Id]);
        submitted.CancelledLibraryIdsToResume.ShouldNotBeNull().ShouldBeEmpty();
        executor.Verify();
    }

    [Test]
    public async Task ShouldResumeOnlyRestoredJobOnNextCheck_WhenLaterServerRefreshIsCancelled()
    {
        // Arrange
        await SetupDatabase(4509, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var servers = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        await db.PlexLibraries.ExecuteUpdateAsync(
            s =>
                s.SetProperty(x => x.SyncedAt, DateTime.UnixEpoch)
                    .SetProperty(x => x.SyncedContentChangedAt, x => x.ContentChangedAt)
                    .SetProperty(x => x.Outdated, false),
            CancellationToken
        );
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var first = libraries.Where(x => x.PlexServerId == servers[0]).ToList();
        var second = libraries.Where(x => x.PlexServerId == servers[1]).ToList();
        var restored = first[0];
        var userCancelled = first[1];
        (
            await db
                .PlexAccountLibraries.Where(x => x.PlexLibraryId == restored.Id)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);
        await db
            .PlexLibraries.Where(x => x.Id == userCancelled.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Outdated, true), CancellationToken);
        db.LibrarySyncJobQueues.AddRange(
            first.Select(library => new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Cancelled,
                CreatedAt = DateTime.UnixEpoch,
            })
        );
        await db.SaveChangesAsync(CancellationToken);

        var executor = Mock.Mock<ICommandExecutor>();
        var refresh = Mock.Create<RefreshLibraryAccessHandler>();
        var reconcile = Mock.Create<AddOrUpdatePlexLibrariesCommandHandler>();
        var queue = Mock.Create<QueueLibrarySyncJobCommandHandler>();
        executor
            .Setup(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result<PlexLibraryAccessRefreshResponse>> request, CancellationToken ct) =>
                    refresh.ExecuteAsync((RefreshLibraryAccessCommand)request, ct)
            );
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(servers[0], accountId), CancellationToken))
            .ReturnsAsync(() => Result.Ok(first.ToApiLibraries(DateTime.UnixEpoch)))
            .Verifiable(Times.Exactly(2));
        executor
            .SetupSequence(x => x.Send(new GetLibrarySectionsCommand(servers[1], accountId), CancellationToken))
            .ReturnsAsync(ResultExtensions.TaskIsCancelled("Refresh").ToResult<List<PlexLibrary>>())
            .ReturnsAsync(Result.Ok(second.ToApiLibraries(DateTime.UnixEpoch)));
        executor
            .Setup(x => x.Send(It.IsAny<AddOrUpdatePlexLibrariesCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result<List<PlexLibraryAccessRapport>>> request, CancellationToken ct) =>
                    reconcile.ExecuteAsync((AddOrUpdatePlexLibrariesCommand)request, ct)
            );
        Mock.SetupCommand(It.IsAny<InvalidateLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());
        Mock.SetupCommand(() => new ScheduleAffectedLibraryComparisonJobsCommand(restored.Id))
            .ReturnsAsync(Result.Ok());
        executor
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result> request, CancellationToken ct) =>
                    queue.ExecuteAsync((QueueLibrarySyncJobCommand)request, ct)
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupBeginJob(executions: 2);
        var interrupted = SetupJobContext(CancellationToken);
        var retry = SetupJobContext(CancellationToken);

        // Act: the first grant commits, but the second server cancels before the shared admission.
        await Sut.Execute(interrupted, CancellationToken);

        // Assert
        interrupted.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        executor.Verify(
            x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        using var persisted = IDbContext;
        (
            await persisted.PlexAccountLibraries.AnyAsync(
                x => x.PlexAccountId == accountId && x.PlexLibraryId == restored.Id,
                CancellationToken
            )
        ).ShouldBeTrue();
        var jobs = persisted.LibrarySyncJobQueues.OrderBy(x => x.PlexLibraryId);
        (await jobs.ToListAsync(CancellationToken))
            .Select(x => (x.PlexLibraryId, x.Status, x.ResumePending))
            .ShouldBe([
                (restored.Id, LibrarySyncJobStatus.Cancelled, true),
                (userCancelled.Id, LibrarySyncJobStatus.Cancelled, false),
            ]);

        // Act: both servers succeed, but the restored access now reports Updated rather than Granted.
        await Sut.Execute(retry, CancellationToken);

        // Assert
        retry.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Completed);
        (await jobs.ToListAsync(CancellationToken))
            .Select(x => (x.PlexLibraryId, x.Status, x.ResumePending))
            .ShouldBe([
                (restored.Id, LibrarySyncJobStatus.Queued, false),
                (userCancelled.Id, LibrarySyncJobStatus.Cancelled, false),
            ]);
        executor.Verify();
    }

    [Test]
    public async Task ShouldStopBeforeNextAccountAndQueue_WhenAccessRefreshIsCancelled()
    {
        // Arrange
        await SetupDatabase(4508, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
        });
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), CancellationToken))
            .ReturnsAsync(ResultExtensions.TaskIsCancelled("Refresh").ToResult<PlexLibraryAccessRefreshResponse>())
            .Verifiable(Times.Once());
        SetupBeginJob();
        var context = SetupJobContext(CancellationToken);

        // Act
        await Sut.Execute(context, CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        executor.Verify();
        executor.Verify(
            x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    public async Task ShouldContainUnexpectedRefreshExceptionAndMarkJobFailed()
    {
        // Arrange
        await SetupDatabase(4504, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var dbContext = IDbContext;
        await dbContext
            .PlexServers.IgnoreQueryFilters()
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, true), CancellationToken);
        var serverId = await dbContext.PlexServers.Select(x => x.Id).FirstAsync(CancellationToken);
        var accountId = await dbContext
            .PlexAccounts.IgnoreQueryFilters()
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);
        await dbContext.PlexAccountServers.IgnoreQueryFilters().ExecuteDeleteAsync(CancellationToken);
        dbContext.PlexAccountServers.Add(
            new PlexAccountServer
            {
                PlexAccountId = accountId,
                PlexServerId = serverId,
                AuthToken = "token-refresh-error",
                AuthTokenCreationDate = DateTime.UtcNow,
                IsServerOwned = true,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        var exception = new InvalidOperationException("refresh access failed");
        ResultBase? capturedResult = null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(command =>
                        command.PlexAccountId == accountId && command.PlexServerId == serverId
                    ),
                    CancellationToken.None
                )
            )
            .ThrowsAsync(exception)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.LibraryUpdateCheck))
            .Callback<ResultBase, TelemetryActivity>((captured, _) => capturedResult = captured)
            .Verifiable(Times.Once());
        var context = SetupJobContext();

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        var terminalResult = context.Result.ShouldBeOfType<BackgroundJobResult>();
        terminalResult.Status.ShouldBe(JobStatus.Failed);
        terminalResult.ErrorSummary.ShouldBe(exception.Message);
        capturedResult.ShouldNotBeNull();
        capturedResult!.HasException<InvalidOperationException>(out var capturedErrors).ShouldBeTrue();
        capturedErrors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(exception);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureException(It.IsAny<Exception>(), It.IsAny<TelemetryActivity>()), Times.Never());
    }

    [Test]
    public async Task ShouldCancel_WhenCallerCancellationIsObservedDuringDatabaseRead()
    {
        // Arrange
        await SetupDatabase(4505, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        using var cancellationSource = new CancellationTokenSource();
        await cancellationSource.CancelAsync();
        var context = SetupJobContext(cancellationSource.Token);

        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.LibraryUpdateCheck))
            .Verifiable(Times.Once());
        SetupBeginJob();
        // Act
        await Sut.Execute(context, cancellationSource.Token);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.LibraryUpdateCheck), Times.Once());
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureException(It.IsAny<Exception>(), It.IsAny<TelemetryActivity>()), Times.Never());
    }
}
