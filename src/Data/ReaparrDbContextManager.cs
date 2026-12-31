using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO.Abstractions;
using System.Reactive.Linq;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Reaparr.Data;

public class ReaparrDbContextManager : IReaparrDbContextManager
{
    private const int UNIX_EROFS_ERROR_CODE = 30;
    private const int WINDOWS_WRITE_PROTECT_ERROR = unchecked((int)0x80070013);

    private readonly ILogger _log;

    private readonly IAppRuntimeInfo _appRuntimeInfo;
    private readonly IReaparrDbContextDatabase _reaparrDbContextDatabase;
    private readonly IAuthDbContextDatabase _authDbContextDatabase;
    private readonly IGeneralSettings _generalSettings;

    private readonly IPathProvider _pathProvider;

    private readonly IDirectory _directory;
    private readonly IFile _file;
    private string DatabasePath => _pathProvider.DatabasePath;

    public ReaparrDbContextManager(
        ILogger log,
        IAppRuntimeInfo appRuntimeInfo,
        IReaparrDbContextDatabase reaparrDbContextDatabase,
        IAuthDbContextDatabase authDbContextDatabase,
        IGeneralSettings generalSettings,
        IPathProvider pathProvider,
        IDirectory directory,
        IFile file
    )
    {
        _log = log.ForContext<ReaparrDbContextManager>();
        _appRuntimeInfo = appRuntimeInfo;
        _reaparrDbContextDatabase = reaparrDbContextDatabase;
        _authDbContextDatabase = authDbContextDatabase;
        _generalSettings = generalSettings;
        _pathProvider = pathProvider;
        _directory = directory;
        _file = file;
    }

    public async Task<Result> SetupAsync(CancellationToken cancellationToken = default)
    {
        if (_appRuntimeInfo.IsIntegrationTestMode)
        {
            _log.Here().Information("Integration test mode detected, skipping database setup");
            return Result.Ok();
        }

        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(SetupAsync));

        // The OS releases this handle on process exit, unlike EF's persisted SQLite lock row.
        var lockResult = Result.Try(() =>
            _file.Open(DatabasePath + ".migration.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
        );
        if (lockResult.IsCancelledOrFailed)
            return lockResult
                .WithError($"Could not acquire the database setup lock for {DatabasePath}.")
                .LogIfFailed()
                .ToResult();

        await using var setupLock = lockResult.Value;
        if (_file.Exists(DatabasePath))
        {
            // Check if the database can be connected to.
            if (_reaparrDbContextDatabase.CanConnect())
            {
                _log.Here().Information("Database was successfully connected!");
                _log.Here().Information("Database connected at: {DatabasePath}", DatabasePath);

                var migrateResult = await MigrateDatabase(cancellationToken);
                if (migrateResult.IsFailed)
                    return migrateResult;

                return Result.Ok();
            }

            _log.Here()
                .Error(
                    "Database exists at {DatabasePath} but could not be connected to, resetting database now",
                    DatabasePath
                );
            return await ResetDatabase();
        }

        _log.Here().Warning("Database does not exist, creating a new one now");

        var createResult = await CreateDatabase(cancellationToken);
        if (createResult.IsFailed)
            return createResult;

        return Result.Ok();
    }

    public async Task<Result> ResetDatabase()
    {
        try
        {
            _log.Here().Information("Resetting Reaparr database now");
            _reaparrDbContextDatabase.CloseConnection();

            var backUpResult = Result.Try(BackUpDatabase);
            if (backUpResult.IsFailed)
            {
                if (IsBackupAccessOrReadOnlyFailure(backUpResult))
                {
                    return backUpResult.WithError(BuildBackupAccessErrorMessage()).LogIfFailed();
                }

                _log.Here().Error("Failed to back up database at {DatabasePath}", DatabasePath);
                return backUpResult.LogIfFailed();
            }

            var deletedResult = _reaparrDbContextDatabase.EnsureDeleted();
            if (deletedResult.IsFailed)
            {
                _log.Here().Error("Database could not be deleted at {DatabasePath}", DatabasePath);
                return deletedResult.ToResult().LogIfFailed();
            }

            if (deletedResult.Value)
                _log.Here().Warning("Database was successfully deleted at: {DatabasePath}", DatabasePath);

            var createdResult = await CreateDatabase();
            if (createdResult.IsFailed)
            {
                _log.Here().Error("Database could not be created at {DatabasePath}", DatabasePath);
                return createdResult.LogIfFailed();
            }

            _generalSettings.FirstTimeSetup = true;
            _log.Here().Information("First time setup has been set to true because the database has been reset");

            return Result.Ok();
        }
        catch (Exception e)
        {
            _log.Here().Fatal("Failed to reset database at {DatabasePath}", DatabasePath);
            return Result.Fail(new ExceptionalError($"Database reset failed: {e.Message}", e)).LogFatal();
        }
    }

    private async Task<Result> CreateDatabase(CancellationToken cancellationToken = default)
    {
        try
        {
            // Create the database while applying any pending migrations.
            var reaparrMigrateResult = ApplyMigrations(_reaparrDbContextDatabase, out _);
            var authMigrateResult = ApplyMigrations(_authDbContextDatabase, out _);

            if (reaparrMigrateResult.IsFailed || authMigrateResult.IsFailed)
            {
                _log.Here().Error("Failed to create the database because one or more migrations failed");
                return Result.Merge(reaparrMigrateResult, authMigrateResult).LogIfFailed();
            }

            _log.Here().Information("Optimizing database...");
            var optimize = await _reaparrDbContextDatabase.Optimize(cancellationToken);
            optimize.LogIfFailed();
            _log.Here().Information("Database optimization finished");

            _log.Here().Information("The new database was successfully created at: {DatabasePath}", DatabasePath);
            return Result.Ok();
        }
        catch (Exception e)
        {
            return Result.Fail(new ExceptionalError($"Database creation failed: {e.Message}", e)).LogIfFailed();
        }
    }

    private async Task<Result> MigrateDatabase(CancellationToken cancellationToken)
    {
        try
        {
            // Don't migrate when running in memory, this causes an error:
            // "Relational-specific methods can only be used when the context is using a relational database provider."
            if (!_reaparrDbContextDatabase.IsInMemory())
            {
                _log.Here().Information("Attempting to migrate database, this might take a while");
                // Both contexts share the same SQLite lock. Only the setup lock owner may clear it.
                var cleared = _reaparrDbContextDatabase.ClearAbandonedMigrationLock();
                if (cleared.IsCancelledOrFailed)
                {
                    const int sqliteCorrupt = 11;
                    const int sqliteNotADatabase = 26;
                    cleared.LogIfFailed();
                    if (
                        cleared.HasException<SqliteException>(ex =>
                            ex.SqliteErrorCode is sqliteCorrupt or sqliteNotADatabase
                        )
                    )
                        return await ResetDatabase();

                    return cleared.ToResult();
                }
                if (cleared.Value > 0)
                    _log.Here().Warning("Cleared an abandoned SQLite migration lock at {DatabasePath}", DatabasePath);

                var migrateResult = ApplyMigrations(_reaparrDbContextDatabase, out var pendingReaparrMigrations);
                if (migrateResult.IsFailed)
                {
                    _log.Here().Error("Database migration failed; attempting recovery");
                    migrateResult.LogIfFailed();
                    var resetResult = await ResetDatabase();
                    if (resetResult.IsFailed)
                        return resetResult;
                }
                else
                {
                    if (pendingReaparrMigrations > 0)
                    {
                        _log.Here().Information("Database migrations applied; optimizing database...");
                        var optimize = await _reaparrDbContextDatabase.Optimize(cancellationToken);
                        optimize.LogIfFailed();
                        _log.Here().Information("Database optimization finished");
                    }
                    _log.Here().Information("Database migration successful!");
                }
            }

            if (!_authDbContextDatabase.IsInMemory())
            {
                _log.Here().Information("Attempting to migrate Authentication tables database");
                var migrateResult = ApplyMigrations(_authDbContextDatabase, out _);
                if (migrateResult.IsFailed)
                {
                    _log.Here().Error("Authentication migration failed; attempting recovery");
                    migrateResult.LogIfFailed();
                    var resetResult = await ResetDatabase();
                    if (resetResult.IsFailed)
                        return resetResult;
                }
                else
                {
                    _log.Here().Information("Authentication tables migration successful!");
                }
            }

            return Result.Ok();
        }
        catch (Exception e)
        {
            _log.Here().Error(e, "Database migration failed; attempting recovery");

            return await ResetDatabase();
        }
    }

    private Result ApplyMigrations(IDbContextDatabaseHelpers database, out int pendingMigrationCount)
    {
        var step = 0;
        var stepStarted = 0L;
        var started = Stopwatch.GetTimestamp();
        var migrationThread = System.Environment.CurrentManagedThreadId;
        var pendingMigrations = database.GetPendingMigrations().ToImmutableList();
        pendingMigrationCount = pendingMigrations.Count;
        _log.Here().Information("Applying {MigrationCount} pending database migrations", pendingMigrationCount);
        if (pendingMigrationCount == 0)
            return Result.Ok();

        // Migrate is synchronous. Scope the global EF diagnostics to this migration call's thread.
        using var subscription = DiagnosticListener
            .AllListeners.Where(listener => listener.Name == DbLoggerCategory.Name)
            .SelectMany(listener =>
                Observable.Create<KeyValuePair<string, object?>>(observer =>
                    listener.Subscribe(observer, name => name == RelationalEventId.MigrationApplying.Name)
                )
            )
            .Where(data =>
                data.Key == RelationalEventId.MigrationApplying.Name
                && System.Environment.CurrentManagedThreadId == migrationThread
            )
            .Subscribe(_ =>
            {
                LogCompletedStep();
                step++;
                stepStarted = Stopwatch.GetTimestamp();
                _log.Here()
                    .Information(
                        "[{MigrationStep}/{MigrationCount}] Starting migration {MigrationName}",
                        step,
                        pendingMigrations.Count,
                        pendingMigrations[step - 1]
                    );
            });

        var result = database.Migrate();
        if (result.IsSuccess)
        {
            LogCompletedStep();
            _log.Here()
                .Information(
                    "All {MigrationCount} database migrations applied successfully in {ElapsedSeconds:F1}s",
                    pendingMigrations.Count,
                    Stopwatch.GetElapsedTime(started).TotalSeconds
                );
        }

        return result;

        void LogCompletedStep()
        {
            if (step == 0)
                return;

            // A step can execute before its transaction commits; only Migrate returning confirms success.
            _log.Here()
                .Information(
                    "[{MigrationStep}/{MigrationCount}] Executed migration {MigrationName} in {ElapsedSeconds:F1}s (transaction completion pending)",
                    step,
                    pendingMigrations.Count,
                    pendingMigrations[step - 1],
                    Stopwatch.GetElapsedTime(stepStarted).TotalSeconds
                );
        }
    }

    private Result BackUpDatabase()
    {
        _log.Here().Information("Attempting to back-up the Reaparr database");
        if (!_file.Exists(_pathProvider.DatabasePath))
        {
            _log.Here().Information("Database does not exist, cannot continue to back-up");
            return Result.Ok();
        }

        var dateString = DateTime.UtcNow.ToString("yy-MM-dd_hh-mm", CultureInfo.InvariantCulture);
        var dbBackUpPath = Path.Combine(_pathProvider.DatabaseBackupDirectory, dateString);

        var createDirectoryResult = Result.Try(() => _directory.CreateDirectory(dbBackUpPath));
        if (createDirectoryResult.IsFailed)
        {
            _log.Here().Error("Failed to create backup directory at {DbBackUpPath}", dbBackUpPath);
            return createDirectoryResult.ToResult();
        }

        // Wait until the database is available.
        StreamExtensions
            .WaitForFile(_pathProvider.DatabasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            ?.Dispose();

        foreach (var databaseFilePath in _pathProvider.DatabaseFiles)
        {
            if (_file.Exists(databaseFilePath))
            {
                var combineResult = Result.Try(() => Path.Combine(dbBackUpPath, databaseFilePath.GetFileName()));
                if (combineResult.IsFailed)
                    return combineResult.ToResult();

                var destinationPath = combineResult.Value;

                var copyResult = Result.Try(() => _file.Copy(databaseFilePath, destinationPath));
                if (copyResult.IsFailed)
                {
                    _log.Here()
                        .Error(
                            "Failed to copy {DatabaseFilePath} to backup location {DestinationPath}",
                            databaseFilePath,
                            destinationPath
                        );
                    return copyResult;
                }

                _log.Here()
                    .Information(
                        "Successfully copied \"{DatabaseFilePath}\" to back-up location\"{DestinationPath}\"",
                        databaseFilePath,
                        destinationPath
                    );

                continue;
            }

            _log.Here().Warning("Could not find: {DatabaseFilePath} to backup", databaseFilePath);
        }

        return Result.Ok();
    }

    private static bool IsBackupAccessOrReadOnlyFailure(Result backUpResult)
    {
        if (backUpResult.HasException<UnauthorizedAccessException>())
            return true;

        return backUpResult.HasException<IOException>(ex =>
            (!OperatingSystem.IsWindows() && ex.HResult == UNIX_EROFS_ERROR_CODE)
            || (OperatingSystem.IsWindows() && ex.HResult == WINDOWS_WRITE_PROTECT_ERROR)
        );
    }

    private string BuildBackupAccessErrorMessage()
    {
        var dbPermissions = FormatPathPermissions(DatabasePath);
        var backupPermissions = FormatPathPermissions(_pathProvider.DatabaseBackupDirectory);
        var runtimeIdentity = FormatRuntimeIdentity();

        return $"Access denied while backing up {DatabasePath} ({dbPermissions}) to {_pathProvider.DatabaseBackupDirectory} ({backupPermissions}) as {runtimeIdentity}. "
            + "Check file ownership, permissions and mount mode. The original database was preserved.";
    }

    private string FormatPathPermissions(string path)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            var modeResult = Result.Try(() =>
                OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? _file.GetUnixFileMode(path) : UnixFileMode.None
            );
            if (modeResult.IsSuccess)
                return $"mode {Convert.ToString((int)modeResult.Value, 8).PadLeft(3, '0')}";

            return "permissions unavailable";
        }

        var attributesResult = Result.Try(() => _file.GetAttributes(path));
        if (attributesResult.IsSuccess && attributesResult.Value != FileAttributes.None)
            return $"attributes {attributesResult.Value}";

        return "permissions unavailable";
    }

    private static string FormatRuntimeIdentity()
    {
        var userName = System.Environment.UserName;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            var idResult = Result.Try(() => (Uid: getuid(), Gid: getgid()));
            if (idResult.IsSuccess)
                return $"user {userName} (UID {idResult.Value.Uid} GID {idResult.Value.Gid})";
        }

        return $"user {userName}";
    }

    [DllImport("libc")]
    private static extern uint getuid();

    [DllImport("libc")]
    private static extern uint getgid();
}
