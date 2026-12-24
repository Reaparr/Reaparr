using Microsoft.Data.Sqlite;

namespace Reaparr.Data.UnitTests;

public class ReaparrDbContextConcurrencyUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldApplyDefaultCommandTimeoutToEveryOpenedConnection()
    {
        // Arrange
        await SetupDatabase(91233);

        // Act
        var commandTimeouts = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            await using var dbContext = (ReaparrDbContext)IDbContext;
            await dbContext.Database.OpenConnectionAsync(CancellationToken);
            commandTimeouts.Add(
                ((Microsoft.Data.Sqlite.SqliteConnection)dbContext.Database.GetDbConnection()).DefaultTimeout
            );
        }

        // Assert
        commandTimeouts.ShouldAllBe(x => x == 120);
    }

    [Test]
    public async Task ShouldCompleteBulkAndBatchWrites_WhenContendingThroughSqlite()
    {
        // Arrange
        await SetupDatabase(91234, cfg =>
        {
            cfg.PlexServerCount = 1;
            cfg.PlexMovieLibraryCount = 1;
        });

        using var setupContext = IDbContext;
        var libraryId = await setupContext.PlexLibraries.Select(x => x.Id).FirstAsync(CancellationToken);

        var actors = Enumerable
            .Range(1, 50)
            .Select(x => new PlexActor { Name = $"Concurrent actor {x}", Key = $"concurrent-actor-{x}" })
            .ToList();
        var notifications = Enumerable
            .Range(1, 25)
            .Select(x => new Notification
            {
                Level = NotificationLevel.Information,
                Message = $"Concurrent notification {x}",
                CreatedAt = DateTime.UtcNow,
            })
            .ToList();

        // Act
        var startBarrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        async Task WaitForConcurrentStart()
        {
            if (Interlocked.Increment(ref readyCount) == 3)
                startBarrier.TrySetResult();

            await startBarrier.Task.WaitAsync(CancellationToken);
        }

        await Task.WhenAll(
            Task.Run(
                async () =>
                {
                    using var dbContext = IDbContext;
                    await WaitForConcurrentStart();
                    await dbContext.BulkInsertAsync(actors, cancellationToken: CancellationToken);
                },
                CancellationToken
            ),
            Task.Run(
                async () =>
                {
                    using var dbContext = IDbContext;
                    dbContext.Notifications.AddRange(notifications);
                    await WaitForConcurrentStart();
                    await dbContext.SaveChangesAsync(CancellationToken);
                },
                CancellationToken
            ),
            Task.Run(
                async () =>
                {
                    using var dbContext = IDbContext;
                    await WaitForConcurrentStart();
                    await dbContext
                        .PlexLibraries.Where(x => x.Id == libraryId)
                        .ExecuteUpdateAsync(x => x.SetProperty(y => y.MovieCount, 42), CancellationToken);
                },
                CancellationToken
            )
        );

        // Assert
        using var assertContext = IDbContext;
        var actorCount = await assertContext.PlexActors.CountAsync(
            x => x.Key.StartsWith("concurrent-actor-"),
            CancellationToken
        );
        var notificationCount = await assertContext.Notifications.CountAsync(
            x => x.Message.StartsWith("Concurrent notification"),
            CancellationToken
        );
        var movieCount = await assertContext
            .PlexLibraries.Where(x => x.Id == libraryId)
            .Select(x => x.MovieCount)
            .SingleAsync(CancellationToken);

        actorCount.ShouldBe(actors.Count);
        notificationCount.ShouldBe(notifications.Count);
        movieCount.ShouldBe(42);
    }

    [Test]
    public async Task ShouldRollbackBulkInsertAndEarlierWrites_WhenLaterInsertViolatesUniqueConstraint()
    {
        // Arrange
        await SetupDatabase(91235);
        using (var arrangeContext = IDbContext)
        {
            arrangeContext.PlexActors.Add(new PlexActor { Name = "Pre-existing actor", Key = "pre-existing-actor" });
            await arrangeContext.SaveChangesAsync(CancellationToken);
        }

        var actors = Enumerable
            .Range(1, 10)
            .Select(x => new PlexActor { Name = $"Rollback actor {x}", Key = $"rollback-actor-{x}" })
            .ToList();

        using var beforeContext = IDbContext;
        var beforeKeys = await beforeContext
            .PlexActors.OrderBy(x => x.Key)
            .Select(x => x.Key)
            .ToListAsync(CancellationToken);
        beforeKeys.ShouldBe(["pre-existing-actor"]);

        // Act
        using var dbContext = IDbContext;
        var result = await dbContext.ExecuteTransactionAsync(
            async (context, ct) =>
            {
                await context.BulkInsertAsync(actors, cancellationToken: ct);
                context.PlexActors.Add(new PlexActor { Name = "Duplicate actor", Key = "rollback-actor-1" });
                await context.SaveChangesAsync(ct);
            },
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        var exception = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception;
        const int sqliteConstraintUnique = 2067;
        exception
            .GetBaseException()
            .ShouldBeOfType<SqliteException>()
            .SqliteExtendedErrorCode.ShouldBe(sqliteConstraintUnique);

        using var assertContext = IDbContext;
        var afterKeys = await assertContext
            .PlexActors.OrderBy(x => x.Key)
            .Select(x => x.Key)
            .ToListAsync(CancellationToken);
        afterKeys.ShouldBe(beforeKeys);
    }

    [Test]
    public async Task ShouldReturnCancelledResult_WhenTransactionIsCancelled()
    {
        // Arrange
        await SetupDatabase(91236);
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        // Act
        using var dbContext = IDbContext;
        var result = await dbContext.ExecuteTransactionAsync(
            (_, _) => throw new InvalidOperationException("Pre-cancelled transactions must not start writes."),
            cancellationTokenSource.Token
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
    }

    [Test]
    public async Task ShouldRollbackWrites_WhenTransactionIsCancelledMidWrite()
    {
        // Arrange
        await SetupDatabase(91237);
        using var cancellationTokenSource = new CancellationTokenSource();
        var actors = Enumerable
            .Range(1, 10)
            .Select(x => new PlexActor { Name = $"Cancelled actor {x}", Key = $"cancelled-actor-{x}" })
            .ToList();

        using var beforeContext = IDbContext;
        (await beforeContext.PlexActors.AnyAsync(CancellationToken)).ShouldBeFalse();
        string[] insertedKeys = [];

        // Act
        using var dbContext = IDbContext;
        var result = await dbContext.ExecuteTransactionAsync(
            async (context, ct) =>
            {
                await context.BulkInsertAsync(actors, cancellationToken: ct);
                insertedKeys = await context.PlexActors.OrderBy(x => x.Key).Select(x => x.Key).ToArrayAsync(ct);
                await cancellationTokenSource.CancelAsync();
                ct.ThrowIfCancellationRequested();
            },
            cancellationTokenSource.Token
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);

        using var assertContext = IDbContext;
        insertedKeys.ShouldBe(actors.Select(x => x.Key).Order(StringComparer.Ordinal));
        (await assertContext.PlexActors.AnyAsync(CancellationToken)).ShouldBeFalse();
    }
}
