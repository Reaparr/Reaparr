using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class AddOrUpdatePlexLibrariesBatchingUnitTests : BaseUnitTest<AddOrUpdatePlexLibrariesCommandHandler>
{
    [Test]
    [Arguments(1, 1)]
    [Arguments(3, 4)]
    public async Task ShouldReadLibrariesAndOwnershipOnceAndPreserveScopedUpdates_WhenBatchSizeGrows(
        int serverCount,
        int librariesPerServer
    )
    {
        // Arrange
        var scenario = await CreateScenario(serverCount, librariesPerServer);
        using var dbContext = IDbContext;
        scenario.Libraries.Count.ShouldBe((serverCount + 1) * (librariesPerServer + 1));
        scenario
            .Libraries.Where(x => !x.IsEnabled)
            .Select(x => x.PlexServerId)
            .Order()
            .ShouldBe(scenario.Libraries.Select(x => x.PlexServerId).Distinct().Order());
        var beforeAccess = await dbContext
            .PlexAccountLibraries.Select(x => new AccessRow(
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
                x.IsLibraryOwned
            ))
            .ToListAsync(CancellationToken);
        beforeAccess
            .Where(x => x.AccountId == scenario.AccountId && scenario.ServerIds.Contains(x.ServerId))
            .ShouldBeEmpty();
        beforeAccess.Count.ShouldBe((serverCount + 2) * (librariesPerServer + 1));
        var targetLibraries = scenario.TargetLibraries;
        var targetIds = targetLibraries.Select(x => x.Id).Order().ToArray();
        var expectedAccess = beforeAccess
            .Concat(
                targetLibraries.Select(x => new AccessRow(
                    scenario.AccountId,
                    x.PlexServerId,
                    x.Id,
                    x.PlexServerId == scenario.ServerIds[0]
                ))
            )
            .OrderBy(x => x.AccountId)
            .ThenBy(x => x.ServerId)
            .ThenBy(x => x.LibraryId)
            .ToArray();
        var reads = new LibraryReadCounter();
        var databaseName = dbContext.DatabaseName;
        SetupDependencies(builder =>
            builder.Register(_ => CreateMeasuredContext(databaseName, reads)).As<IReaparrDbContext>().SingleInstance()
        );
        // Observe the full read scope before the grant transaction clears the tracker.
        var measuredContext = Mock.Container.Resolve<IReaparrDbContext>().ShouldBeOfType<ReaparrDbContext>();
        var trackedIds = new List<int>();
        measuredContext.ChangeTracker.Tracked += (_, args) =>
        {
            if (args.Entry.Entity is PlexLibrary library)
                trackedIds.Add(library.Id);
        };
        var pipeline = new ValidationPipeline<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>([
            new AddOrUpdatePlexLibrariesValidator(),
        ]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.Order().SequenceEqual(targetIds)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        foreach (var libraryId in targetIds)
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<ScheduleAffectedLibraryComparisonJobsCommand>(c => c.PlexLibraryId == libraryId),
                        CancellationToken
                    )
                )
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());

        // Act
        var result = await pipeline.ExecuteAsync(
            scenario.Command,
            () => Sut.ExecuteAsync(scenario.Command, CancellationToken),
            CancellationToken
        );

        // Assert: count only the handler's physical reads, not fixture or post-state queries.
        reads.LibraryReads.ShouldBe(1);
        reads.OwnershipReads.ShouldBe(1);
        trackedIds.Order().ShouldBe(targetIds);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.PlexServerId).Order().ShouldBe(scenario.ServerIds.Order());
        result
            .Value.SelectMany(x => x.Data)
            .OrderBy(x => x.PlexLibraryId)
            .ShouldBe(
                targetLibraries
                    .OrderBy(x => x.Id)
                    .Select(x => new PlexLibraryAccessRow(
                        PlexAccessState.Granted,
                        x.PlexServerId,
                        x.Id,
                        $"Refreshed {x.Id}"
                    ))
            );
        var libraries = await dbContext
            .PlexLibraries.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new LibraryRow(x.Id, x.PlexServerId, x.Uuid, x.Title, x.IsEnabled, x.UpdatedAt))
            .ToListAsync(CancellationToken);
        libraries
            .Select(x => (x.Id, x.ServerId, x.Uuid, x.Title, x.IsEnabled, x.UpdatedAt))
            .ShouldBe(
                scenario.ExpectedLibraries.Select(x => (x.Id, x.ServerId, x.Uuid, x.Title, x.IsEnabled, x.UpdatedAt))
            );
        var access = await dbContext
            .PlexAccountLibraries.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexServerId)
            .ThenBy(x => x.PlexLibraryId)
            .Select(x => new AccessRow(x.PlexAccountId, x.PlexServerId, x.PlexLibraryId, x.IsLibraryOwned))
            .ToListAsync(CancellationToken);
        access
            .Select(x => (x.AccountId, x.ServerId, x.LibraryId, x.IsOwned))
            .ShouldBe(expectedAccess.Select(x => (x.AccountId, x.ServerId, x.LibraryId, x.IsOwned)));
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldFinishRevocationCleanup_WhenPendingSyncReadIsCancelledAfterInterruptionFails()
    {
        // Arrange
        await SetupDatabase(5004, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var retained = libraries[0];
        var revoked = libraries[1];
        var links = db.PlexAccountLibraries.Where(x => x.PlexAccountId == accountId).OrderBy(x => x.PlexLibraryId);
        (await links.Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)).ShouldBe([retained.Id, revoked.Id]);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = accountId,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [retained.PlexServerId] = new List<PlexLibrary> { retained }.ToApiLibraries(DateTime.UnixEpoch),
            },
        };
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var callerToken = caller.Token;
        var reads = new LibraryReadCounter { CancelOnPendingSyncRead = caller };
        var name = db.DatabaseName;
        SetupDependencies(builder =>
            builder.Register(_ => CreateMeasuredContext(name, reads)).As<IReaparrDbContext>().SingleInstance()
        );
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(revoked.Id))
            .ReturnsAsync(Result.Fail("Sync interruption failed"))
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { revoked.Id })
                    ),
                    It.Is<CancellationToken>(t => t.CanBeCanceled && t != callerToken && !t.IsCancellationRequested)
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new ScheduleAffectedLibraryComparisonJobsCommand(revoked.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var pipeline = new ValidationPipeline<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>([
            new AddOrUpdatePlexLibrariesValidator(),
        ]);

        // Act
        var result = await pipeline.ExecuteAsync(request, () => Sut.ExecuteAsync(request, callerToken), callerToken);

        // Assert
        caller.IsCancellationRequested.ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeAssignableTo<OperationCanceledException>();
        (await links.Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)).ShouldBe([retained.Id]);
        var history = await db.PlexLibraryAccessHistoryEvents.SingleAsync(
            x => x.State == PlexAccessState.Revoked,
            CancellationToken
        );
        (history.PlexAccountId, history.PlexLibraryId).ShouldBe((accountId, (int?)revoked.Id));
        executor.Verify();
        executor.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(1)]
    [Arguments(5)]
    public async Task ShouldReadRevokedTitlesOncePerServerIncludingDisabledLibraries(int revokedCount)
    {
        // Arrange
        await SetupDatabase(5002, o =>
        {
            o.PlexServerCount = 1;
            o.PlexMovieLibraryCount = revokedCount + 1;
            o.PlexAccountCount = 2;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var all = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var revoked = all.Skip(1).ToList();
        var disabledId = revoked[0].Id;
        await db
            .PlexLibraries.Where(x => x.Id == disabledId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = accounts[0],
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [all[0].PlexServerId] = all.Take(1).ToList().ToApiLibraries(DateTime.UtcNow),
            },
        };
        var reads = new LibraryReadCounter();
        var name = db.DatabaseName;
        SetupDependencies(builder =>
            builder.Register(_ => CreateMeasuredContext(name, reads)).As<IReaparrDbContext>().SingleInstance()
        );
        Mock.SetupCommand(It.IsAny<InvalidateLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());
        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(disabledId))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        reads.LibraryReads.ShouldBe(2); // Existing libraries, then revoked titles and remaining sync eligibility.
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        var expected = revoked.Select(x => (x.Id, x.Title)).ToList();
        result
            .Value.Single()
            .GetRevoked.Select(x => (x.PlexLibraryId, x.PlexLibraryName))
            .OrderBy(x => x.PlexLibraryId)
            .ShouldBe(expected);
        var events = await db
            .PlexLibraryAccessHistoryEvents.Where(x => x.State == PlexAccessState.Revoked)
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        events
            .Select(x => (x.PlexAccountId, x.PlexLibraryId, x.PlexLibraryNameSnapshot))
            .ShouldBe(revoked.Select(x => (accounts[0], (int?)x.Id, (string?)x.Title)));
        var remaining = await db
            .PlexAccountLibraries.Where(x => x.PlexAccountId == accounts[1])
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        remaining.ShouldBe(all.Select(x => x.Id));
    }

    [Test]
    public async Task ShouldBackfillOnlyMissingAccountLibraryHistory_WhenPriorTransitionsRepeat()
    {
        // Arrange
        await SetupDatabase(5003, o =>
        {
            o.PlexServerCount = 1;
            o.PlexAccountCount = 2;
            o.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var originalRun = Guid.Parse("00000000-0000-0000-0000-000000005503");
        var prior = new[]
        {
            (accounts[0], libraries[0], PlexAccessState.Granted),
            (accounts[0], libraries[0], PlexAccessState.Revoked),
            (accounts[0], libraries[0], PlexAccessState.Granted),
            (accounts[1], libraries[1], PlexAccessState.Granted),
        };
        db.PlexLibraryAccessHistoryEvents.AddRange(
            prior.Select(
                (e, i) =>
                    new PlexLibraryAccessHistoryEvent
                    {
                        Id = i + 1,
                        PlexAccountId = e.Item1,
                        PlexLibraryId = e.Item2.Id,
                        PlexServerId = e.Item2.PlexServerId,
                        State = e.Item3,
                        RefreshRunId = originalRun,
                        CreatedAt = DateTime.UnixEpoch.AddHours(i),
                    }
            )
        );
        await db.SaveChangesAsync(CancellationToken);
        var reads = new LibraryReadCounter();
        var name = db.DatabaseName;
        SetupDependencies(builder =>
            builder.Register(_ => CreateMeasuredContext(name, reads)).As<IReaparrDbContext>().SingleInstance()
        );
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = accounts[0],
            SuccessfulServerLibraries = libraries
                .GroupBy(x => x.PlexServerId)
                .ToDictionary(group => group.Key, group => group.ToList().ToApiLibraries(DateTime.UtcNow)),
        };

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        reads.DistinctHistoryReads.ShouldBe(1);
        var history = await db.PlexLibraryAccessHistoryEvents.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        history
            .Where(x => x.RefreshRunId == originalRun)
            .Select(x => (x.PlexAccountId, x.PlexLibraryId, x.State))
            .ShouldBe(prior.Select(x => (x.Item1, (int?)x.Item2.Id, x.Item3)));
        var added = history.Single(x => x.RefreshRunId != originalRun);
        (added.PlexAccountId, added.PlexServerId, added.PlexLibraryId, added.State).ShouldBe(
            (accounts[0], libraries[1].PlexServerId, libraries[1].Id, PlexAccessState.Granted)
        );
    }

    private async Task<Scenario> CreateScenario(int serverCount, int librariesPerServer)
    {
        await SetupDatabase(5001, config =>
        {
            config.PlexServerCount = serverCount + 1;
            config.PlexMovieLibraryCount = librariesPerServer + 1;
            config.PlexAccountCount = 2;
        });
        using var dbContext = IDbContext;
        var accountId = await dbContext.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
        var serverIds = await dbContext
            .PlexServers.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .Take(serverCount)
            .ToArrayAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        PrepareLibraries(libraries);
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == accountId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.IsServerOwned, x => x.PlexServerId == serverIds[0]),
                CancellationToken
            );
        await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == accountId && serverIds.Contains(x.PlexServerId))
            .ExecuteDeleteAsync(CancellationToken);
        var updatedAt = new DateTime(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
        var targetLibraries = libraries
            .Where(x => serverIds.Contains(x.PlexServerId))
            .GroupBy(x => x.PlexServerId)
            .SelectMany(x => x.Take(librariesPerServer))
            .ToList();
        var targetIds = targetLibraries.Select(x => x.Id).ToHashSet();
        var incoming = targetLibraries.ToApiLibraries(updatedAt);
        for (var index = 0; index < incoming.Count; index++)
            incoming[index].Title = $"Refreshed {targetLibraries[index].Id}";
        var expectedLibraries = libraries
            .Select(x => new LibraryRow(
                x.Id,
                x.PlexServerId,
                x.Uuid,
                targetIds.Contains(x.Id) ? $"Refreshed {x.Id}" : x.Title,
                x.IsEnabled,
                targetIds.Contains(x.Id) ? updatedAt : x.UpdatedAt
            ))
            .ToArray();
        return new Scenario(
            accountId,
            serverIds,
            libraries,
            targetLibraries,
            expectedLibraries,
            new AddOrUpdatePlexLibrariesCommand
            {
                PlexAccountId = accountId,
                SuccessfulServerLibraries = incoming
                    .GroupBy(x => x.PlexServerId)
                    .ToDictionary(group => group.Key, group => group.ToList()),
            }
        );
    }

    private static void PrepareLibraries(List<PlexLibrary> libraries)
    {
        foreach (var group in libraries.GroupBy(x => x.PlexServerId))
        {
            var index = 0;
            foreach (var library in group)
            {
                library.Uuid = index switch
                {
                    2 => "CASE-SENSITIVE",
                    3 => "case-sensitive",
                    _ => $"shared-{index}",
                };
                library.IsEnabled = index++ != 0;
                library.SyncedContentChangedAt = library.ContentChangedAt;
                library.Outdated = false;
            }
        }
    }

    private ReaparrDbContext CreateMeasuredContext(string databaseName, LibraryReadCounter reads)
    {
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(databaseName, SqliteOpenMode.Memory);
        options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).AddInterceptors(reads);
        return new ReaparrDbContext(
            options.Options,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            databaseName
        );
    }

    private sealed record Scenario(
        int AccountId,
        int[] ServerIds,
        List<PlexLibrary> Libraries,
        List<PlexLibrary> TargetLibraries,
        LibraryRow[] ExpectedLibraries,
        AddOrUpdatePlexLibrariesCommand Command
    );

    private sealed record LibraryRow(
        int Id,
        int ServerId,
        string Uuid,
        string Title,
        bool IsEnabled,
        DateTime? UpdatedAt
    );

    private sealed record AccessRow(int AccountId, int ServerId, int LibraryId, bool IsOwned);

    private sealed class LibraryReadCounter : DbCommandInterceptor
    {
        public int LibraryReads { get; private set; }
        public int OwnershipReads { get; private set; }
        public int DistinctHistoryReads { get; private set; }
        public CancellationTokenSource? CancelOnPendingSyncRead { get; init; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        )
        {
            CountRead(command);
            return result;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            CountRead(command);
            if (
                CancelOnPendingSyncRead is not null
                && command.CommandText.Contains("FROM \"BackgroundJobLibrarySyncJobQueues\"", StringComparison.Ordinal)
            )
            {
                await CancelOnPendingSyncRead.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }
            return result;
        }

        private void CountRead(DbCommand command)
        {
            if (!command.CommandText.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                return;
            if (command.CommandText.Contains("FROM \"PlexLibraries\"", StringComparison.Ordinal))
                LibraryReads++;
            if (command.CommandText.Contains("FROM \"PlexAccountServers\"", StringComparison.Ordinal))
                OwnershipReads++;
            if (
                command.CommandText.StartsWith("SELECT DISTINCT", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("FROM \"PlexLibraryAccessHistoryEvents\"", StringComparison.Ordinal)
            )
                DistinctHistoryReads++;
        }
    }
}
