using System.Data;
using System.Diagnostics;
using System.Reflection;
using EFCore.BulkExtensions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace Reaparr.Data;

// TODO Sort and move tables to separate partial classes for better organization and maintainability
public sealed class ReaparrDbContext : DbContext, IReaparrDbContext, IReaparrDbContextDatabase
{
    private const int MAX_TRANSACTION_ATTEMPTS = 2;
    private const int SLOW_TRANSACTION_MS = 1000;
    private readonly ILogger _log;
    private readonly IPathProvider _pathProvider;
    private readonly IAppRuntimeInfo _appRuntimeInfo;
    public DbSet<PlexAccount> PlexAccounts { get; set; }

    public DbSet<FolderPath> FolderPaths { get; set; }

    public DbSet<Notification> Notifications { get; set; }

    public DbSet<WebhookIntegration> WebhookNotificationIntegrations { get; set; }

    public DbSet<AppriseIntegration> AppriseNotificationIntegrations { get; set; }

    public DbSet<PlexLibrary> PlexLibraries { get; set; }
    public DbSet<StreamLanguage> StreamLanguages { get; set; }

    public DbSet<PlexMusicArtist> PlexMusicArtists { get; set; }
    public DbSet<MediaOverviewMusicArtistSnapshot> MediaOverviewMusicArtistSnapshots { get; set; }
    public DbSet<PlexMusicAlbum> PlexMusicAlbums { get; set; }
    public DbSet<PlexMusicTrack> PlexMusicTracks { get; set; }
    public DbSet<PlexMusicTrackMediaData> PlexMusicTrackData { get; set; }
    public DbSet<PlexMusicTrackDataStream> PlexMusicTrackDataStreams { get; set; }
    public DbSet<PlexMusicArtistMediaQuality> PlexMusicArtistMediaQualities { get; set; }
    public DbSet<PlexMusicAlbumMediaQuality> PlexMusicAlbumMediaQualities { get; set; }

    public DbSet<PlexPhotoAlbum> PlexPhotoAlbums { get; set; }
    public DbSet<PlexPhotoMediaData> PlexPhotoMediaData { get; set; }
    public DbSet<PlexPhotoFolder> PlexPhotoFolders { get; set; }
    public DbSet<PlexPhotoAlbumMembership> PlexPhotoAlbumMemberships { get; set; }

    public DbSet<MediaOverviewPhotoAlbumSnapshot> MediaOverviewPhotoAlbumSnapshots { get; set; }

    public DbSet<PlexOtherVideo> PlexOtherVideos { get; set; }
    public DbSet<PlexOtherVideoMediaData> PlexOtherVideoData { get; set; }
    public DbSet<PlexOtherVideoDataStream> PlexOtherVideoDataStreams { get; set; }
    public DbSet<MediaOverviewOtherVideoSnapshot> MediaOverviewOtherVideoSnapshots { get; set; }

    public DbSet<DownloadTaskMusicArtist> DownloadTaskMusicArtists { get; set; }
    public DbSet<DownloadTaskMusicAlbum> DownloadTaskMusicAlbums { get; set; }
    public DbSet<DownloadTaskMusicTrack> DownloadTaskMusicTracks { get; set; }
    public DbSet<DownloadTaskMusicTrackFile> DownloadTaskMusicTrackFiles { get; set; }
    public DbSet<DownloadTaskTrackFileLog> DownloadTaskTrackFileLogs { get; set; }
    public DbSet<DownloadTaskPhotoFolder> DownloadTaskPhotoFolders { get; set; }
    public DbSet<DownloadTaskPhotoImageFile> DownloadTaskPhotoImageFiles { get; set; }
    public DbSet<DownloadTaskPhotoImageFileLog> DownloadTaskPhotoImageFileLogs { get; set; }
    public DbSet<DownloadTaskOtherVideo> DownloadTaskOtherVideos { get; set; }
    public DbSet<DownloadTaskOtherVideoFile> DownloadTaskOtherVideoFiles { get; set; }
    public DbSet<DownloadTaskOtherVideoFileLog> DownloadTaskOtherVideoFileLogs { get; set; }

    public DbSet<PlexLibraryAccessHistoryEvent> PlexLibraryAccessHistoryEvents { get; set; }

    public DbSet<PlexActor> PlexActors { get; set; }

    public DbSet<PlexGenreVideo> PlexGenresVideo { get; set; }

    public DbSet<PlexGenreAudio> PlexGenresAudio { get; set; }

    public DbSet<PlexCountry> PlexCountries { get; set; }

    public DbSet<PlexMovie> PlexMovies { get; set; }

    public DbSet<PlexMovieMediaData> PlexMovieData { get; set; }
    public DbSet<PlexMovieDataStream> PlexMovieDataStreams { get; set; }

    public DbSet<MediaOverviewMovieSnapshot> MediaOverviewMovieSnapshots { get; set; }

    public DbSet<MediaOverviewTvShowSnapshot> MediaOverviewTvShowSnapshots { get; set; }

    public DbSet<PlexTvShow> PlexTvShows { get; set; }

    public DbSet<PlexTvShowMediaQuality> PlexTvShowMediaQualities { get; set; }

    public DbSet<PlexTvShowSeason> PlexTvShowSeason { get; set; }

    public DbSet<PlexTvShowSeasonMediaQuality> PlexTvShowSeasonMediaQualities { get; set; }

    public DbSet<PlexTvShowEpisode> PlexTvShowEpisodes { get; set; }

    public DbSet<PlexTvShowEpisodeMediaData> PlexTvShowEpisodeData { get; set; }
    public DbSet<PlexTvShowEpisodeDataStream> PlexTvShowEpisodeDataStreams { get; set; }

    public DbSet<PlexServer> PlexServers { get; set; }

    public DbSet<PlexServerConnection> PlexServerConnections { get; set; }

    public DbSet<PlexServerStatus> PlexServerStatuses { get; set; }

    public DbSet<LibrarySyncJobQueue> LibrarySyncJobQueues { get; set; }

    public DbSet<SonarrIntegration> SonarrIntegrations { get; set; }

    public DbSet<RadarrIntegration> RadarrIntegrations { get; set; }

    public DbSet<DownloadTaskMovie> DownloadTaskMovie { get; set; }

    public DbSet<DownloadTaskMovieFile> DownloadTaskMovieFile { get; set; }

    public DbSet<DownloadTaskMovieFileLog> DownloadTaskMovieFileLogs { get; set; }

    public DbSet<DownloadTaskTvShow> DownloadTaskTvShow { get; set; }

    public DbSet<DownloadTaskTvShowSeason> DownloadTaskTvShowSeason { get; set; }

    public DbSet<DownloadTaskTvShowEpisode> DownloadTaskTvShowEpisode { get; set; }

    public DbSet<DownloadTaskTvShowEpisodeFile> DownloadTaskTvShowEpisodeFile { get; set; }

    public DbSet<DownloadTaskTvShowEpisodeFileLog> DownloadTaskTvShowEpisodeFileLogs { get; set; }

    public DbSet<PlexAccountServer> PlexAccountServers { get; set; }

    public DbSet<PlexAccountLibrary> PlexAccountLibraries { get; set; }

    public DbSet<PlexLibraryActors> PlexLibraryActors { get; set; }

    public DbSet<PlexLibraryCountries> PlexLibraryCountries { get; set; }

    public DbSet<PlexLibraryGenresVideo> PlexLibraryGenresVideo { get; set; }

    public DbSet<PlexLibraryGenresAudio> PlexLibraryGenresAudio { get; set; }

    public DbSet<PlexMovieActors> PlexMovieActors { get; set; }

    public DbSet<PlexMovieCountries> PlexMovieCountries { get; set; }

    public DbSet<PlexMovieGenres> PlexMovieGenres { get; set; }

    public DbSet<PlexTvShowActors> PlexTvShowActors { get; set; }

    public DbSet<PlexTvShowGenres> PlexTvShowGenres { get; set; }

    public DbSet<PlexTvShowCountries> PlexTvShowCountries { get; set; }

    public DbSet<PlexMusicArtistActors> PlexMusicArtistActors { get; set; }

    public DbSet<PlexMusicArtistGenres> PlexMusicArtistGenres { get; set; }

    public DbSet<PlexMusicArtistCountries> PlexMusicArtistCountries { get; set; }

    public DbSet<PlexMusicAlbumCountries> PlexMusicAlbumCountries { get; set; }

    public DbSet<PlexOtherVideoActors> PlexOtherVideoActors { get; set; }

    public DbSet<PlexOtherVideoGenres> PlexOtherVideoGenres { get; set; }

    public DbSet<PlexOtherVideoCountries> PlexOtherVideoCountries { get; set; }

    #region Comparison

    public DbSet<PlexComparisonState> PlexComparisonScopes { get; set; }

    public DbSet<PlexMovieComparison> PlexMovieComparisons { get; set; }

    public DbSet<PlexTvShowComparison> PlexTvShowComparisons { get; set; }

    public DbSet<PlexSeasonComparison> PlexSeasonComparisons { get; set; }

    public DbSet<PlexEpisodeComparison> PlexEpisodeComparisons { get; set; }

    public DbSet<PlexMusicArtistComparison> PlexMusicArtistComparisons { get; set; }

    public DbSet<PlexMusicAlbumComparison> PlexMusicAlbumComparisons { get; set; }

    public DbSet<PlexMusicTrackComparison> PlexMusicTrackComparisons { get; set; }

    #endregion

    public string DatabaseName { get; }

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

    /// <inheritdoc/>
    public Task<int> ExecuteSqlInterpolatedAsync(
        FormattableString sql,
        CancellationToken cancellationToken = default
    ) => Database.ExecuteSqlAsync(sql, cancellationToken);

    /// <inheritdoc/>
    public IQueryable<T> SqlQuery<T>(FormattableString sql) => Database.SqlQuery<T>(sql);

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

    /// <inheritdoc/>
    public void ClearChangeTracker() => ChangeTracker.Clear();

    public ReaparrDbContext(ILogger log, IPathProvider pathProvider, IAppRuntimeInfo appRuntimeInfo)
    {
        _log = log.ForContext<ReaparrDbContext>();
        _pathProvider = pathProvider;
        _appRuntimeInfo = appRuntimeInfo;
        DatabaseName = pathProvider.DatabaseName;
    }

    /// <summary>
    /// Constructor for DbContextFactory - accepts pre-configured options.
    /// This is required for AddDbContextFactory to work properly.
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public ReaparrDbContext(
        DbContextOptions<ReaparrDbContext> options,
        ILogger log,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo
    )
        : base(options)
    {
        _log = log.ForContext<ReaparrDbContext>();
        _pathProvider = pathProvider;
        _appRuntimeInfo = appRuntimeInfo;
        DatabaseName = pathProvider.DatabaseName;
    }

    /// <summary>
    /// Constructor for DbContextFactory with explicit database name - accepts pre-configured options used in unit and integration testing.
    /// </summary>
    public ReaparrDbContext(
        DbContextOptions<ReaparrDbContext> options,
        ILogger log,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        string databaseName
    )
        : base(options)
    {
        _log = log.ForContext<ReaparrDbContext>();
        _pathProvider = pathProvider;
        _appRuntimeInfo = appRuntimeInfo;
        DatabaseName = databaseName;

        Database.OpenConnection();
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.DefaultConfiguration(_pathProvider, _appRuntimeInfo, typeof(ReaparrDbContext));
        }

        optionsBuilder.UseSeeding(ReaparrDBContextSeed.Seed(_pathProvider));

        optionsBuilder.UseAsyncSeeding(ReaparrDBContextSeed.SeedAsync(_pathProvider));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.UseCollation(OrderByNaturalExtensions.CollationName);

        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        builder.AddQuartzTables(Database.ProviderName);

        base.OnModelCreating(builder);
    }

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
