using System.Data;
using EFCore.BulkExtensions;
using Microsoft.Data.Sqlite;

namespace Reaparr.Data;

public sealed partial class ReaparrDbContext
{
    /// <inheritdoc/>
    public async Task BulkInsertAsync<T>(
        IList<T> entities,
        BulkConfig? bulkConfig = null,
        CancellationToken cancellationToken = default
    )
        where T : class =>
        await ExecuteBulkAsync(
            () =>
                DbContextBulkExtensions.BulkInsertAsync(
                    this,
                    entities,
                    bulkConfig,
                    cancellationToken: cancellationToken
                ),
            cancellationToken
        );

    /// <inheritdoc/>
    public Task<Result> ReplaceOverviewSnapshotAsync<T>(IList<T> rows, CancellationToken cancellationToken)
        where T : class =>
        Result.Try(async Task<Result> () =>
        {
            if (rows.Count == 0)
            {
                await Set<T>().ExecuteDeleteAsync(cancellationToken);
                return Result.Ok();
            }

            var table = Model.FindEntityType(typeof(T))!.GetTableName()!;
            var quoted = Database
                .GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>()
                .DelimitIdentifier(table);
            var create = $"CREATE TEMP TABLE OverviewStage AS SELECT * FROM {quoted} WHERE 0";
            var publish = $"INSERT INTO {quoted} SELECT * FROM temp.OverviewStage";
            await Database.OpenConnectionAsync(cancellationToken);
            try
            {
                await Database.ExecuteSqlRawAsync(create, cancellationToken);
                // BulkExtensions otherwise starts an immediate transaction, locking the main DB even for temp writes.
                var connection = (SqliteConnection)Database.GetDbConnection();
                await using (var stage = connection.BeginTransaction(deferred: true))
                {
                    await using var enlistment = await Database.UseTransactionAsync(stage, cancellationToken);
                    await BulkInsertAsync(
                        rows,
                        new BulkConfig { CustomDestinationTableName = "OverviewStage", PreserveInsertOrder = false },
                        cancellationToken
                    );
                    await stage.CommitAsync(cancellationToken);
                }

                return await ExecuteTransactionOnceAsync(
                    async (_, ct) =>
                    {
                        await Set<T>().ExecuteDeleteAsync(ct);
                        await Database.ExecuteSqlRawAsync(publish, ct);
                    },
                    cancellationToken
                );
            }
            finally
            {
                try
                {
                    await Database.ExecuteSqlRawAsync(
                        "DROP TABLE IF EXISTS temp.OverviewStage",
                        CancellationToken.None
                    );
                }
                finally
                {
                    await Database.CloseConnectionAsync();
                }
            }
        });

    /// <inheritdoc/>
    public async Task BulkUpdateAsync<T>(
        IList<T> entities,
        BulkConfig? bulkConfig = null,
        CancellationToken cancellationToken = default
    )
        where T : class =>
        await ExecuteBulkAsync(
            () =>
                DbContextBulkExtensions.BulkUpdateAsync(
                    this,
                    entities,
                    bulkConfig,
                    cancellationToken: cancellationToken
                ),
            cancellationToken
        );

    /// <summary>
    /// Executes a bulk operation with an open database connection.
    /// EFCore.BulkExtensions requires this for SQLite to avoid "Prepare can only be called when the connection is open."
    /// </summary>
    private async Task ExecuteBulkAsync(Func<Task> operation, CancellationToken cancellationToken = default)
    {
        var conn = Database.GetDbConnection();
        var openedHere = conn.State != ConnectionState.Open;
        if (openedHere)
            await Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await operation();
        }
        finally
        {
            if (openedHere)
                await Database.CloseConnectionAsync();
        }
    }

    /// <inheritdoc/>
    public Task<int> ExecuteSqlInterpolatedAsync(
        FormattableString sql,
        CancellationToken cancellationToken = default
    ) => Database.ExecuteSqlAsync(sql, cancellationToken);

    /// <inheritdoc/>
    public IQueryable<T> SqlQuery<T>(FormattableString sql) => Database.SqlQuery<T>(sql);

    /// <inheritdoc/>
    public void ClearChangeTracker() => ChangeTracker.Clear();

    /// <inheritdoc/>
    public bool CanConnect()
    {
        if (!Database.CanConnect())
        {
            _log.Error("Database {DatabaseName} is not connectable", DatabaseName);
            return false;
        }

        var result = Result.Try(() =>
        {
            DbContextConnections.InitializeDatabase(Database.GetDbConnection());
            DbContextConnections.EnableWriteAheadLogging(Database.GetDbConnection());
        });
        result.LogIfFailed();

        return result.IsSuccess;
    }

    /// <inheritdoc/>
    public bool IsInMemory() => Database.IsInMemory();

    /// <inheritdoc/>
    public void CloseConnection() => Database.CloseConnection();

    /// <inheritdoc/>
    public Result<bool> EnsureDeleted()
    {
        try
        {
            return Result.Ok(Database.EnsureDeleted());
        }
        catch (Exception e)
        {
            return Result.Fail(new ExceptionalError(e));
        }
    }

    /// <inheritdoc/>
    public Result Migrate() =>
        Result.Try(() =>
        {
            DbContextConnections.InitializeDatabase(Database.GetDbConnection());
            DbContextConnections.EnableWriteAheadLogging(Database.GetDbConnection());
            Database.Migrate();
        });

    /// <inheritdoc/>
    public Task<Result<int>> Optimize(CancellationToken cancellationToken = default) =>
        Result.Try(async Task<int> () => await Database.ExecuteSqlRawAsync("PRAGMA optimize;", cancellationToken));

    /// <inheritdoc/>
    public IEnumerable<string> GetPendingMigrations() => Database.GetPendingMigrations();

    /// <inheritdoc/>
    public new Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        base.SaveChangesAsync(cancellationToken);
}
