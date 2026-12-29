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
                if (await Set<T>().AnyAsync(cancellationToken))
                    await Set<T>().ExecuteDeleteAsync(cancellationToken);
                return Result.Ok();
            }

            var entity = Model.FindEntityType(typeof(T))!;
            var sql = Database.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>();
            var quoted = sql.DelimitIdentifier(entity.GetTableName()!);
            var create = $"CREATE TEMP TABLE OverviewStage AS SELECT * FROM {quoted} WHERE 0";

            // Each root projects one row per canonical media ID. Probe its unique index, not the
            // generated snapshot ID. Compare in one read snapshot under the existing rebuild lease.
            var foreignKey = entity.GetForeignKeys().Single(key => key.IsUnique);
            var mediaKey = foreignKey.Properties.Single();
            var keyColumn = sql.DelimitIdentifier(mediaKey.GetColumnName());
            var sourceQuoted = sql.DelimitIdentifier(foreignKey.PrincipalEntityType.GetTableName()!);
            var sourceKeyColumn = sql.DelimitIdentifier(foreignKey.PrincipalKey.Properties.Single().GetColumnName());
            // Publish only rows whose parent media entity still exists, so a delete that commits
            // between staging and publication cannot resurrect vanished parents or violate the FK.
            var publish =
                $"INSERT INTO {quoted} SELECT s.* FROM temp.OverviewStage AS s "
                + $"INNER JOIN {sourceQuoted} AS m ON m.{sourceKeyColumn} = s.{keyColumn}";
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

                var differences = entity
                    .GetProperties()
                    .Where(property => !property.IsPrimaryKey() && property != mediaKey)
                    .Select(property => sql.DelimitIdentifier(property.GetColumnName()))
                    .Select(column => $"s.{column} COLLATE BINARY IS NOT p.{column}");
                using var compare = connection.CreateCommand();
                compare.CommandText = $"""
                    SELECT (SELECT COUNT(*) FROM {quoted}) = $count AND NOT EXISTS (
                        SELECT 1 FROM temp.OverviewStage AS s
                        LEFT JOIN {quoted} AS p ON p.{keyColumn} = s.{keyColumn}
                        WHERE p.{keyColumn} IS NULL OR {string.Join(" OR ", differences)}
                    )
                    """;
                compare.Parameters.AddWithValue("$count", rows.Count);
                if (await compare.ExecuteScalarAsync(cancellationToken) is 1L)
                    return Result.Ok();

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
    public Result<int> ClearAbandonedMigrationLock() =>
        Result.Try(() =>
        {
            // EF owns this table outside the model and creates it only on the first migration.
            if (
                !Database
                    .SqlQuery<int>(
                        $"SELECT 1 AS Value FROM sqlite_schema WHERE type = 'table' AND name = '__EFMigrationsLock'"
                    )
                    .Any()
            )
                return 0;

            if (!Database.SqlQuery<int>($"SELECT Id AS Value FROM \"__EFMigrationsLock\" WHERE Id = 1").Any())
                return 0;

            return Database.ExecuteSqlRaw("DELETE FROM \"__EFMigrationsLock\" WHERE Id = 1");
        });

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
