using System.Data;
using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Reaparr.Data;

public sealed partial class ReaparrDbContext
{
    private const int MAX_TRANSACTION_ATTEMPTS = 2;
    private const int SLOW_TRANSACTION_MS = 1000;

    /// <inheritdoc/>
    public Task<Result<T>> ExecuteTransactionAsync<T>(
        Func<IReaparrDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default
    ) => Result.Try(() => ExecuteTransactionWithRetryAsync(operation, cancellationToken));

    /// <inheritdoc/>
    public Task<Result> ExecuteTransactionAsync(
        Func<IReaparrDbContext, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default
    ) => Result.Try(() => ExecuteTransactionWithRetryAsync(operation, cancellationToken));

    /// <inheritdoc/>
    public Task<Result> ExecuteTransactionOnceAsync(
        Func<IReaparrDbContext, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default
    ) => Result.Try(() => ExecuteTransactionWithRetryAsync(operation, cancellationToken, maxAttempts: 1));

    private async Task<T> ExecuteTransactionWithRetryAsync<T>(
        Func<IReaparrDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken,
        int maxAttempts = MAX_TRANSACTION_ATTEMPTS,
        string? operationName = null
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        var stopwatch = Stopwatch.StartNew();
        var logTiming = _log.IsEnabled(Serilog.Events.LogEventLevel.Verbose);
        operationName ??= $"{operation.Method.DeclaringType?.FullName}.{operation.Method.Name}";
        var connection = Database.GetDbConnection();
        var databaseId = logTiming ? GetDatabaseLogId(connection.DataSource) : null;

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var openedHere = connection.State != ConnectionState.Open;
            var waitStarted = Stopwatch.GetTimestamp();

            try
            {
                if (openedHere)
                    await Database.OpenConnectionAsync(cancellationToken);

                await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
                var acquired = Stopwatch.GetTimestamp();
                var outcome = "release_failed";
                var wait = Stopwatch.GetElapsedTime(waitStarted, acquired).TotalMilliseconds;
                if (logTiming || wait >= SLOW_TRANSACTION_MS)
                    _log.Here()
                        .Write(
                            wait >= SLOW_TRANSACTION_MS
                                ? Serilog.Events.LogEventLevel.Warning
                                : Serilog.Events.LogEventLevel.Verbose,
                            "SQLite transaction {TransactionId} acquired for {TransactionOperation} on {DatabaseId}, attempt {AttemptCount}, after {WaitMilliseconds} ms",
                            transaction.TransactionId,
                            operationName,
                            databaseId ??= GetDatabaseLogId(connection.DataSource),
                            attempt,
                            wait
                        );

                try
                {
                    var result = await operation(this, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    outcome = "committed";
                    return result;
                }
                catch
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    outcome = "rolled_back";
                    throw;
                }
                finally
                {
                    var held = Stopwatch.GetElapsedTime(acquired).TotalMilliseconds;
                    var abnormal = outcome != "committed" || held >= SLOW_TRANSACTION_MS;
                    if (logTiming || abnormal)
                        _log.Here()
                            .Write(
                                abnormal ? Serilog.Events.LogEventLevel.Warning : Serilog.Events.LogEventLevel.Verbose,
                                "SQLite transaction {TransactionId} ended for {TransactionOperation} on {DatabaseId}, attempt {AttemptCount}, outcome {TransactionOutcome}, held for {HoldMilliseconds} ms",
                                transaction.TransactionId,
                                operationName,
                                databaseId ??= GetDatabaseLogId(connection.DataSource),
                                attempt,
                                outcome,
                                held
                            );
                    ChangeTracker.Clear();
                }
            }
            catch (SqliteException ex) when (IsRetryableLockFailure(ex) && attempt < maxAttempts)
            {
                _log.Here()
                    .Warning(
                        "SQLite transaction {TransactionOperation} on {DatabaseId} was busy on attempt {AttemptCount} after {AttemptMilliseconds} ms; retrying",
                        operationName,
                        databaseId ??= GetDatabaseLogId(connection.DataSource),
                        attempt,
                        Stopwatch.GetElapsedTime(waitStarted).TotalMilliseconds
                    );
                await Task.Delay(Random.Shared.Next(75, 151), cancellationToken);
            }
            catch (SqliteException ex) when (IsRetryableLockFailure(ex))
            {
                _log.Here()
                    .Error(
                        ex,
                        "SQLite {OperationCategory} failed after {AttemptCount} transaction attempts and {ElapsedMilliseconds} ms for {TransactionOperation} on {DatabaseId}",
                        "write transaction",
                        attempt,
                        stopwatch.ElapsedMilliseconds,
                        operationName,
                        databaseId ?? GetDatabaseLogId(connection.DataSource)
                    );
                throw;
            }
            finally
            {
                if (openedHere)
                    await Database.CloseConnectionAsync();
            }
        }
    }

    private Task ExecuteTransactionWithRetryAsync(
        Func<IReaparrDbContext, CancellationToken, Task> operation,
        CancellationToken cancellationToken,
        int maxAttempts = MAX_TRANSACTION_ATTEMPTS
    ) =>
        ExecuteTransactionWithRetryAsync(
            async (context, ct) =>
            {
                await operation(context, ct);
                return 0;
            },
            cancellationToken,
            maxAttempts,
            $"{operation.Method.DeclaringType?.FullName}.{operation.Method.Name}"
        );

    private static string GetDatabaseLogId(string dataSource) =>
        Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dataSource))
        );

    private static bool IsRetryableLockFailure(SqliteException exception)
    {
        const int sqliteBusy = 5;
        const int sqliteLocked = 6;
        return exception.SqliteErrorCode is sqliteBusy or sqliteLocked;
    }
}
