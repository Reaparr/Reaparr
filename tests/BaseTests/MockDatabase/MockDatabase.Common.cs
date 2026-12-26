using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;

namespace Reaparr.BaseTests;

public static partial class MockDatabase
{
    private static readonly Serilog.ILogger _log = LogFactory.Create(typeof(MockDatabase));

    private static readonly string _databaseTemplateName = GetMemoryDatabaseName();
    private static SqliteConnection? _databaseTemplateConnection;

    // SQLite migrations and EFCore.BulkExtensions seeding are not reliable when multiple test databases initialize concurrently.
    private static readonly SemaphoreSlim _setupLock = new(1, 1);

    #region Methods

    #region Private

    private static async Task<ReaparrDbContext> AddPlexServers(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        if (!config.ShouldHavePlexServer)
            return context;

        // Generate fake servers
        for (var i = 0; i < config.PlexServerCount; i++)
        {
            var plexServer = FakeData.GetPlexServer(seed).Generate();
            context.PlexServers.Add(plexServer);
        }

        await context.SaveChangesAsync();
        var plexServers = await context.PlexServers.ToListAsync();

        // Add Connection to each server
        foreach (var plexServer in plexServers)
        {
            var connections = FakeData
                .GetPlexServerConnections(seed, plexServerId: plexServer.Id)
                .Generate(config.PlexServerConnectionPerServerCount);
            context.PlexServerConnections.AddRange(connections);
        }

        await context.SaveChangesAsync();
        var plexConnections = await context.PlexServerConnections.ToListAsync();

        // Add status to each connection
        foreach (var connection in plexConnections)
        {
            var status = FakeData
                .GetPlexServerStatus(seed, plexServerId: connection.PlexServerId, plexServerConnectionId: connection.Id)
                .Generate();
            context.PlexServerStatuses.Add(status);
        }

        await context.SaveChangesAsync();

        _log.Here()
            .Debug(
                "Added {PlexServerCount} {NameOfPlexServer}s to {NameOfReaparrDbContext}: {DatabaseName}",
                config.PlexServerCount,
                nameof(PlexServer),
                nameof(ReaparrDbContext),
                context.DatabaseName
            );
        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexLibraries(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        if (!config.ShouldHavePlexLibrary)
            return context;

        var plexServers = await context.PlexServers.ToListAsync();
        plexServers.ShouldNotBeEmpty();

        var plexLibrariesToDb = new List<PlexLibrary>();

        foreach (var plexServer in plexServers)
        {
            var plexLibraries = new List<PlexLibrary>();
            if (config.ShouldHaveMoviePlexLibrary)
                plexLibraries.AddRange(
                    FakeData
                        .GetPlexLibrary(seed, PlexMediaType.Movie)
                        .Generate(Math.Max(1, config.PlexMovieLibraryCount))
                );

            if (config.ShouldHaveTvShowPlexLibrary)
                plexLibraries.AddRange(
                    FakeData
                        .GetPlexLibrary(seed, PlexMediaType.TvShow)
                        .Generate(Math.Max(1, config.PlexTvShowLibraryCount))
                );

            if (config.ShouldHaveMusicPlexLibrary)
                plexLibraries.AddRange(
                    FakeData
                        .GetPlexLibrary(seed, PlexMediaType.MusicArtist)
                        .Generate(Math.Max(1, config.PlexMusicLibraryCount))
                );

            if (config.ShouldHavePhotoPlexLibrary)
                plexLibraries.AddRange(
                    FakeData
                        .GetPlexLibrary(seed, PlexMediaType.PhotoAlbum)
                        .Generate(Math.Max(1, config.PlexPhotoLibraryCount))
                );

            if (config.ShouldHaveOtherVideoPlexLibrary)
                plexLibraries.AddRange(
                    FakeData
                        .GetPlexLibrary(seed, PlexMediaType.OtherVideos)
                        .Generate(Math.Max(1, config.PlexOtherVideoLibraryCount))
                );

            foreach (var plexLibrary in plexLibraries)
                plexLibrary.PlexServerId = plexServer.Id;

            plexLibrariesToDb.AddRange(plexLibraries);
        }

        context.PlexLibraries.AddRange(plexLibrariesToDb);
        await context.SaveChangesAsync();
        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexAccount(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        var plexServers = context.PlexServers.Include(x => x.PlexLibraries).ToList();

        for (var i = 0; i < config.PlexAccountCount; i++)
        {
            var plexAccount = FakeData.GetPlexAccount(seed).Generate();

            await context.PlexAccounts.AddAsync(plexAccount);
            await context.SaveChangesAsync();

            _log.Here()
                .Debug(
                    "Added 1 {NameOfPlexAccount}: {PlexAccountTitle} to ReaparrDbContext: {DatabaseName}",
                    nameof(PlexAccount),
                    plexAccount.Title,
                    context.DatabaseName
                );

            var plexAccountServer = plexServers.Select(x => new PlexAccountServer
            {
                AuthTokenCreationDate = DateTime.UtcNow,
                PlexServerId = x.Id,
                PlexAccountId = plexAccount.Id,
                AuthToken = "FAKE_AUTH_TOKEN",
                IsServerOwned = true,
            });

            // Add account -> server relation
            context.PlexAccountServers.AddRange(plexAccountServer);
            await context.SaveChangesAsync();

            // Add account -> library relation
            var plexAccountLibraries = plexServers
                .SelectMany(x => x.PlexLibraries)
                .Select(x => new PlexAccountLibrary
                {
                    PlexAccountId = plexAccount.Id,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.Id,
                    IsLibraryOwned = true,
                });
            context.PlexAccountLibraries.AddRange(plexAccountLibraries);
        }

        await context.SaveChangesAsync();

        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexAccountLibraries(this ReaparrDbContext context)
    {
        var plexLibraries = await context.PlexLibraries.ToListAsync();
        var plexAccounts = await context.PlexAccounts.ToListAsync();
        plexAccounts.ShouldNotBeEmpty();
        plexLibraries.ShouldNotBeEmpty();

        var plexAccountLibraries = new List<PlexAccountLibrary>();
        foreach (var plexAccount in plexAccounts)
        foreach (var plexLibrary in plexLibraries)
            plexAccountLibraries.Add(
                new PlexAccountLibrary
                {
                    PlexAccountId = plexAccount.Id,
                    PlexServerId = plexLibrary.PlexServerId,
                    PlexLibraryId = plexLibrary.Id,
                    IsLibraryOwned = true,
                }
            );

        context.PlexAccountLibraries.AddRange(plexAccountLibraries);
        await context.SaveChangesAsync();
        return context;
    }

    #endregion

    #region Public

    public static string GetMemoryDatabaseName() => $"memory_database_{Guid.NewGuid():N}";

    private static async Task<ReaparrDbContext> AddRadarrIntegrations(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        if (config.AssignUnownedDownloadTasksToRadarrIntegration && config.RadarrIntegrationCount > 1)
            throw new InvalidOperationException(
                "AssignUnownedDownloadTasksToRadarrIntegration allows at most one Radarr integration."
            );

        for (var i = 0; i < config.RadarrIntegrationCount; i++)
        {
            var integrationId = new Guid(seed.Next(), 0, 0, new byte[8]);
            var id = integrationId.ToString("N");
            context.RadarrIntegrations.Add(
                new RadarrIntegration
                {
                    Id = integrationId,
                    DisplayName = $"Radarr {id[..8]}",
                    BaseUrl = $"https://radarr-{id[..8]}.example.com",
                    RadarrApiKey = id,
                    QBittorrentApiKey = IntegrationApiKeyGenerator.GenerateQBittorrentApiKey(integrationId),
                    TorznabApiKey = IntegrationApiKeyGenerator.GenerateTorznabApiKey(integrationId),
                    Category = $"radarr-{id[..8]}",
                    DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
                    ProvisioningState = IntegrationProvisioningState.Configured,
                }
            );
        }
        await context.SaveChangesAsync();
        if (config.AssignUnownedDownloadTasksToRadarrIntegration)
        {
            var integrationId = await context.RadarrIntegrations.Select(x => x.Id).SingleAsync();
            var movieTasks = await context
                .DownloadTaskMovie.AsTracking()
                .Where(x => x.SonarrIntegrationId == null && x.RadarrIntegrationId == null)
                .ToListAsync();
            var tvShowTasks = await context
                .DownloadTaskTvShow.AsTracking()
                .Where(x => x.SonarrIntegrationId == null && x.RadarrIntegrationId == null)
                .ToListAsync();
            foreach (var task in movieTasks.Cast<DownloadTaskBase>().Concat(tvShowTasks))
                task.RadarrIntegrationId = integrationId;
            await context.SaveChangesAsync();

            await context
                .DownloadTaskMovieFile.Where(x => x.RadarrIntegrationId == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.RadarrIntegrationId, integrationId));
            await context
                .DownloadTaskTvShowSeason.Where(x => x.RadarrIntegrationId == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.RadarrIntegrationId, integrationId));
            await context
                .DownloadTaskTvShowEpisode.Where(x => x.RadarrIntegrationId == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.RadarrIntegrationId, integrationId));
            await context
                .DownloadTaskTvShowEpisodeFile.Where(x => x.RadarrIntegrationId == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.RadarrIntegrationId, integrationId));
        }
        return context;
    }

    private static async Task<ReaparrDbContext> AddSonarrIntegrations(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        for (var i = 0; i < config.SonarrIntegrationCount; i++)
        {
            var integrationId = new Guid(seed.Next(), 0, 0, new byte[8]);
            var id = integrationId.ToString("N");
            context.SonarrIntegrations.Add(
                new SonarrIntegration
                {
                    Id = integrationId,
                    DisplayName = $"Sonarr {id[..8]}",
                    BaseUrl = $"https://sonarr-{id[..8]}.example.com",
                    SonarrApiKey = id,
                    QBittorrentApiKey = IntegrationApiKeyGenerator.GenerateQBittorrentApiKey(integrationId),
                    TorznabApiKey = IntegrationApiKeyGenerator.GenerateTorznabApiKey(integrationId),
                    Category = $"sonarr-{id[..8]}",
                    DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
                    ProvisioningState = IntegrationProvisioningState.Configured,
                }
            );
        }
        await context.SaveChangesAsync();
        return context;
    }

    /// <summary>
    /// Creates an in-memory database only to be used for unit and integration testing.
    /// Passing in the same dbName will create a new context for the same database
    /// </summary>
    /// <param name="logger">The ILogger implementation</param>
    /// <param name="pathProvider">The path provider to use for the DbContext, can be shared between contexts that should have the same sandboxed file paths. Use CreatePathProvider(dbName) to create a new one with unique paths based on the dbName.</param>
    /// <param name="appRuntimeInfo">The app runtime info to use for the DbContext, can be shared between contexts that should have the same app runtime info. Use CreateAppRuntimeInfo(dbName) to create a new one with unique values based on the dbName.</param>
    /// <param name="dbName">leave empty to generate a random one</param>
    /// <returns>A <see cref="ReaparrDbContext" /> in memory instance.</returns>
    public static (ReaparrDbContext, AuthDbContext) GetMemoryDbContext(
        Serilog.ILogger logger,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        string dbName = ""
    )
    {
        dbName = string.IsNullOrEmpty(dbName) ? GetMemoryDatabaseName() : dbName;

        return (
            GetMemoryReaparrDbContext(logger, pathProvider, appRuntimeInfo, dbName),
            GetMemoryAuthDbContext(logger, pathProvider, appRuntimeInfo, dbName)
        );
    }

    public static ReaparrDbContext GetMemoryReaparrDbContext(
        Serilog.ILogger logger,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        string dbName = ""
    )
    {
        var optionsBuilder = GetDbContextOptionsBuilder<ReaparrDbContext>(
            appRuntimeInfo.IsIntegrationTestMode ? pathProvider.DatabasePath : dbName,
            appRuntimeInfo.IsIntegrationTestMode ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.Memory
        );

        return new ReaparrDbContext(optionsBuilder.Options, logger, pathProvider, appRuntimeInfo, dbName);
    }

    public static AuthDbContext GetMemoryAuthDbContext(
        Serilog.ILogger logger,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        string dbName = ""
    )
    {
        var optionsBuilder = GetDbContextOptionsBuilder<AuthDbContext>(
            appRuntimeInfo.IsIntegrationTestMode ? pathProvider.DatabasePath : dbName,
            appRuntimeInfo.IsIntegrationTestMode ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.Memory
        );

        return new AuthDbContext(optionsBuilder.Options, logger, pathProvider, appRuntimeInfo, dbName);
    }

    public static async Task Setup(
        this (ReaparrDbContext, AuthDbContext) context,
        Seed seed,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        Action<FakeDataConfig>? options = null,
        string? targetMigration = null
    )
    {
        var config = FakeDataConfig.FromOptions(options);
        var (reaparrContext, authContext) = context;

        await _setupLock.WaitAsync();
        try
        {
            if (targetMigration is null)
                await PrepareDatabaseSchemaAsync(reaparrContext, authContext, pathProvider, appRuntimeInfo);
            else
            {
                await reaparrContext.GetService<IMigrator>().MigrateAsync(targetMigration);
                reaparrContext.ChangeTracker.Clear();
                authContext.Migrate().IsSuccess.ShouldBeTrue();
                await reaparrContext.FolderPaths.ExecuteDeleteAsync();
                ReaparrDBContextSeed.Seed(pathProvider)(reaparrContext, true);
            }
            // Seed with the current entity model, then return the historical schema to the migration tests.
            var seedLegacyServers =
                targetMigration is not null
                && config.ShouldHavePlexServer
                && !await reaparrContext
                    .Database.SqlQuery<int>(
                        $"SELECT 1 AS Value FROM pragma_table_info('PlexServers') WHERE name = 'DeletionState'"
                    )
                    .AnyAsync();
            if (seedLegacyServers)
                await reaparrContext.Database.ExecuteSqlAsync(
                    $"ALTER TABLE PlexServers ADD COLUMN DeletionState TEXT NOT NULL DEFAULT 'Active'"
                );

            var seedBeforeSnapshots =
                targetMigration is not null
                && config.ShouldHavePlexServer
                && !await reaparrContext
                    .Database.SqlQuery<int>(
                        $"SELECT 1 AS Value FROM pragma_table_info('PlexServers') WHERE name = 'CapabilitiesJson'"
                    )
                    .AnyAsync();
            if (seedBeforeSnapshots)
                await reaparrContext.Database.ExecuteSqlAsync(
                    $"""
                    ALTER TABLE PlexServers ADD COLUMN CapabilitiesJson TEXT;
                    ALTER TABLE PlexServers ADD COLUMN CapabilitiesUpdatedAt TEXT;
                    ALTER TABLE PlexServers ADD COLUMN LocationPublicAddress TEXT;
                    ALTER TABLE PlexServers ADD COLUMN LocationCountryCode TEXT;
                    ALTER TABLE PlexServers ADD COLUMN LocationCity TEXT;
                    ALTER TABLE PlexServers ADD COLUMN LocationTimeZone TEXT;
                    """
                );

            reaparrContext = await SeedDatabaseAsync(reaparrContext, seed, pathProvider, appRuntimeInfo, config);

            if (seedBeforeSnapshots)
                await reaparrContext.Database.ExecuteSqlAsync(
                    $"""
                    ALTER TABLE PlexServers DROP COLUMN CapabilitiesJson;
                    ALTER TABLE PlexServers DROP COLUMN CapabilitiesUpdatedAt;
                    ALTER TABLE PlexServers DROP COLUMN LocationPublicAddress;
                    ALTER TABLE PlexServers DROP COLUMN LocationCountryCode;
                    ALTER TABLE PlexServers DROP COLUMN LocationCity;
                    ALTER TABLE PlexServers DROP COLUMN LocationTimeZone;
                    """
                );
            if (seedLegacyServers)
                await reaparrContext.Database.ExecuteSqlAsync($"ALTER TABLE PlexServers DROP COLUMN DeletionState");
        }
        finally
        {
            _setupLock.Release();
        }

        reaparrContext.ShouldNotBeNull();
    }

    private static async Task PrepareDatabaseSchemaAsync(
        ReaparrDbContext reaparrContext,
        AuthDbContext authContext,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo
    )
    {
        if (appRuntimeInfo.IsIntegrationTestMode)
        {
            var migrationResult = Result.Merge(reaparrContext.Migrate(), authContext.Migrate());
            migrationResult.IsSuccess.ShouldBeTrue(migrationResult.ToString());
            return;
        }

        // This runs under _setupLock. Only tests that clone the schema need a template.
        await InitializeDatabaseTemplateAsync();

        await CloneDatabaseTemplateAsync(reaparrContext, pathProvider);
    }

    private static async Task InitializeDatabaseTemplateAsync()
    {
        if (_databaseTemplateConnection is not null)
            return;

        var pathProvider = new MockPathProvider(_databaseTemplateName);
        var appRuntimeInfo = new MockAppRuntimeInfo { IsUnmasked = true };
        var templateConnection = new SqliteConnection(
            DbContextConnections.GetConnectionString(_databaseTemplateName, SqliteOpenMode.Memory)
        );

        await using var templateReaparrContext = GetMemoryReaparrDbContext(
            _log,
            pathProvider,
            appRuntimeInfo,
            _databaseTemplateName
        );
        await using var templateAuthContext = GetMemoryAuthDbContext(
            _log,
            pathProvider,
            appRuntimeInfo,
            _databaseTemplateName
        );

        try
        {
            await templateConnection.OpenAsync();
            var migrationResult = Result.Merge(templateReaparrContext.Migrate(), templateAuthContext.Migrate());
            migrationResult.IsSuccess.ShouldBeTrue(migrationResult.ToString());
            _databaseTemplateConnection = templateConnection;
        }
        catch
        {
            await templateConnection.DisposeAsync();
            throw;
        }
    }

    public static async Task DisposeDatabaseTemplateAsync()
    {
        if (_databaseTemplateConnection is not null)
        {
            await _databaseTemplateConnection.DisposeAsync();
            _databaseTemplateConnection = null;
        }

        SqliteConnection.ClearAllPools();
    }

    private static async Task CloneDatabaseTemplateAsync(ReaparrDbContext reaparrContext, IPathProvider pathProvider)
    {
        await reaparrContext.Database.OpenConnectionAsync();
        var destinationConnection = (SqliteConnection)reaparrContext.Database.GetDbConnection();
        DbContextConnections.InitializeDatabase(destinationConnection);

        await using var sourceConnection = new SqliteConnection(
            DbContextConnections.GetConnectionString(_databaseTemplateName, SqliteOpenMode.Memory)
        );
        await sourceConnection.OpenAsync();
        sourceConnection.BackupDatabase(destinationConnection);

        await reaparrContext.FolderPaths.ExecuteDeleteAsync();
        ReaparrDBContextSeed.Seed(pathProvider)(reaparrContext, true);
    }

    private static async Task<ReaparrDbContext> SeedDatabaseAsync(
        ReaparrDbContext reaparrContext,
        Seed seed,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        FakeDataConfig config
    )
    {
        _log.Here()
            .Debug(
                "Setting up {NameOfReaparrDbContext} for {DatabaseName}",
                nameof(ReaparrDbContext),
                reaparrContext.DatabaseName
            );

        if (config.ShouldHavePlexServer)
            reaparrContext = await reaparrContext.AddPlexServers(seed, config);

        if (config.ShouldHavePlexLibrary)
            reaparrContext = await reaparrContext.AddPlexLibraries(seed, config);

        if (config.PlexAccountCount > 0)
            reaparrContext = await reaparrContext.AddPlexAccount(seed, config);

        if (config.MovieCount > 0)
            reaparrContext = await reaparrContext.AddPlexMovies(seed, config);

        if (config.TvShowCount > 0)
            reaparrContext = await reaparrContext.AddPlexTvShows(seed, config);

        if (config.MusicArtistCount > 0)
            reaparrContext = await reaparrContext.AddPlexMusic(seed, config);

        if (config.PhotoAlbumCount > 0 || config.PhotoCount > 0 || config.PhotoClipCount > 0)
            reaparrContext = await reaparrContext.AddPlexPhotos(seed, config);

        if (config.OtherVideoCount > 0)
            reaparrContext = await reaparrContext.AddPlexOtherVideos(seed, config);

        if (config.MovieDownloadTasksCount > 0)
            reaparrContext = await reaparrContext.AddDownloadTaskMovies(seed, pathProvider, appRuntimeInfo, config);

        if (config.TvShowDownloadTasksCount > 0)
            reaparrContext = await reaparrContext.AddDownloadTaskTvShows(seed, pathProvider, appRuntimeInfo, config);

        if (config.MusicArtistDownloadTasksCount > 0)
            reaparrContext = await reaparrContext.AddDownloadTaskMusicArtists(
                seed,
                pathProvider,
                appRuntimeInfo,
                config
            );

        if (config.PhotoFolderDownloadTasksCount > 0)
            reaparrContext = await reaparrContext.AddDownloadTaskPhotoFolders(
                seed,
                pathProvider,
                appRuntimeInfo,
                config
            );

        if (config.OtherVideoDownloadTasksCount > 0)
            reaparrContext = await reaparrContext.AddDownloadTaskOtherVideos(
                seed,
                pathProvider,
                appRuntimeInfo,
                config
            );

        if (config.RadarrIntegrationCount > 0)
            reaparrContext = await reaparrContext.AddRadarrIntegrations(seed, config);

        if (config.SonarrIntegrationCount > 0)
            reaparrContext = await reaparrContext.AddSonarrIntegrations(seed, config);

        if (config.AccountHasAccessToAllLibraries)
            reaparrContext = await reaparrContext.AddPlexAccountLibraries();

        return reaparrContext;
    }

    #endregion

    #endregion

    private static DbContextOptionsBuilder<TContext> GetDbContextOptionsBuilder<TContext>(
        string dataSource,
        SqliteOpenMode mode
    )
        where TContext : DbContext
    {
        var optionsBuilder = new DbContextOptionsBuilder<TContext>();
        optionsBuilder.ConfigureSqlite(dataSource, mode);

        optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        optionsBuilder.EnableSensitiveDataLogging();
        optionsBuilder.EnableDetailedErrors();
        // ReSharper disable once TemplateIsNotCompileTimeConstantProblem
        optionsBuilder.LogTo(text => LogFactory.DbContextLogger(text), LogLevel.Warning);
        return optionsBuilder;
    }

    #region Add Media

    private static async Task<ReaparrDbContext> AddPlexMovies(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        var plexLibraries = context.PlexLibraries.Where(x => x.Type == PlexMediaType.Movie).ToList();
        plexLibraries.ShouldNotBeNull().ShouldNotBeEmpty();

        // Add movies for each library
        foreach (var plexLibrary in plexLibraries)
        {
            var movies = FakeData.GetPlexMovies(seed, config).Generate(config.MovieCount);
            await context.BulkInsertPlexMoviesAsync(movies, plexLibrary.PlexServerId, plexLibrary.Id);

            var mediaSize = movies.Sum(x => x.MediaSize);
            var mediaDataCount = movies.Sum(x => x.MediaDataList.Count);
            await context.SetMovieMediaMetrics(plexLibrary.Id, movies.Count, mediaDataCount, mediaSize);
        }

        _log.Here()
            .Debug(
                "Added {MovieCount} {NameOfPlexMovie}s to ReaparrDbContext: {DatabaseName}",
                config.MovieCount,
                nameof(PlexMovie),
                context.DatabaseName
            );

        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexTvShows(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        var plexLibraries = context.PlexLibraries.Where(x => x.Type == PlexMediaType.TvShow).ToList();
        plexLibraries.ShouldNotBeNull().ShouldNotBeEmpty();

        foreach (var plexLibrary in plexLibraries)
        {
            var tvShows = FakeData.GetPlexTvShows(seed, config).Generate(config.TvShowCount);
            await context.BulkInsertPlexTvShowsAsync(tvShows, plexLibrary.PlexServerId, plexLibrary.Id);

            var seasons = tvShows.SelectMany(x => x.Seasons).ToList();
            var episodes = seasons.SelectMany(x => x.Episodes).ToList();
            await context.SetTvShowMediaMetrics(
                plexLibrary.Id,
                tvShows.Count,
                seasons.Count,
                episodes.Count,
                episodes.Sum(x => x.MediaDataList.Count),
                episodes.Sum(x => x.MediaSize)
            );
        }

        _log.Here()
            .Debug(
                "Added {TvShowCount} {NameOfPlexTvShow}s to ReaparrDbContext: {DatabaseName}",
                config.TvShowCount,
                nameof(PlexTvShow),
                context.DatabaseName
            );

        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexMusic(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        var libraries = await context.PlexLibraries.Where(x => x.Type == PlexMediaType.MusicArtist).ToListAsync();
        foreach (var library in libraries)
        {
            var artists = FakeData.GetPlexMusicArtists(seed, config).Generate(config.MusicArtistCount);
            var albumCount = 0;
            var trackCount = 0;
            long mediaSize = 0;
            foreach (var artist in artists)
            {
                artist.PlexServerId = library.PlexServerId;
                artist.PlexLibraryId = library.Id;
                foreach (var album in artist.Albums)
                {
                    album.PlexServerId = library.PlexServerId;
                    album.PlexLibraryId = library.Id;
                    albumCount++;
                    foreach (var track in album.Tracks)
                    {
                        track.PlexServerId = library.PlexServerId;
                        track.PlexLibraryId = library.Id;
                        trackCount++;
                        foreach (var original in track.MediaDataList)
                        {
                            original.PlexServerId = library.PlexServerId;
                            original.PlexLibraryId = library.Id;
                            mediaSize += original.Size;
                        }
                    }
                }
            }

            context.PlexMusicArtists.AddRange(artists);
            await context.SaveChangesAsync();
            await context.SetMusicMediaMetrics(library.Id, artists.Count, albumCount, trackCount, mediaSize);
        }

        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexPhotos(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        var libraries = await context.PlexLibraries.Where(x => x.Type == PlexMediaType.PhotoAlbum).ToListAsync();
        foreach (var library in libraries)
        {
            var rootFolder = new PlexPhotoFolder
            {
                PlexLibraryId = library.Id,
                PlexServerId = library.PlexServerId,
                ParentId = null,
                RelativePath = string.Empty,
                Title = "photos",
                RootIdentityKey = "id:1",
                SourceRootPath = "/fixture/photos",
                PlexApiLocationId = 1,
                IsActive = true,
            };
            context.PlexPhotoFolders.Add(rootFolder);
            await context.SaveChangesAsync();

            var albums = FakeData.GetPlexPhotoAlbums(seed).Generate(config.PhotoAlbumCount);
            List<PlexPhotoMediaData> files = [];
            Dictionary<PlexPhotoAlbum, List<PlexPhotoMediaData>> albumFiles = [];
            foreach (var album in albums)
            {
                album.PlexServerId = library.PlexServerId;
                album.PlexLibraryId = library.Id;
                var albumImages =
                    config.PhotoCount > 0
                        ? FakeData.GetPlexPhotoMediaData(seed, config).Generate(config.PhotoCount)
                        : [];
                var albumClips =
                    config.PhotoClipCount > 0
                        ? FakeData.GetPlexPhotoMediaData(seed, config, isClip: true).Generate(config.PhotoClipCount)
                        : [];
                var albumAssets = albumImages.Concat(albumClips).ToList();
                foreach (var file in albumAssets)
                {
                    file.PlexServerId = library.PlexServerId;
                    file.PlexLibraryId = library.Id;
                    file.PlexPhotoFolderId = rootFolder.Id;
                }

                albumFiles[album] = albumAssets;
                files.AddRange(albumAssets);
            }

            if (albums.Count == 0)
            {
                var images =
                    config.PhotoCount > 0
                        ? FakeData.GetPlexPhotoMediaData(seed, config).Generate(config.PhotoCount)
                        : [];
                var clips =
                    config.PhotoClipCount > 0
                        ? FakeData.GetPlexPhotoMediaData(seed, config, isClip: true).Generate(config.PhotoClipCount)
                        : [];
                foreach (var file in images.Concat(clips))
                {
                    file.PlexServerId = library.PlexServerId;
                    file.PlexLibraryId = library.Id;
                    file.PlexPhotoFolderId = rootFolder.Id;
                    files.Add(file);
                }
            }

            context.PlexPhotoAlbums.AddRange(albums);
            context.PlexPhotoMediaData.AddRange(files);
            await context.SaveChangesAsync();

            context.PlexPhotoAlbumMemberships.AddRange(
                albumFiles.SelectMany(pair =>
                    pair.Value.Select(file => new PlexPhotoAlbumMembership
                    {
                        PlexPhotoAlbumId = pair.Key.Id,
                        PlexPhotoMediaDataId = file.Id,
                    })
                )
            );
            await context.SaveChangesAsync();

            var imageCount = files.Count(x => x.AssetKind == PhotoAssetKind.Image);
            var clipCount = files.Count(x => x.AssetKind == PhotoAssetKind.VideoClip);
            await context.SetPhotoMediaMetrics(library.Id, albums.Count, imageCount, clipCount, files.Sum(x => x.Size));
        }

        return context;
    }

    private static async Task<ReaparrDbContext> AddPlexOtherVideos(
        this ReaparrDbContext context,
        Seed seed,
        FakeDataConfig config
    )
    {
        var libraries = await context.PlexLibraries.Where(x => x.Type == PlexMediaType.OtherVideos).ToListAsync();
        foreach (var library in libraries)
        {
            var videos = FakeData.GetPlexOtherVideos(seed, config).Generate(config.OtherVideoCount);
            long mediaSize = 0;
            foreach (var video in videos)
            {
                video.PlexServerId = library.PlexServerId;
                video.PlexLibraryId = library.Id;
                foreach (var original in video.MediaDataList)
                {
                    original.PlexServerId = library.PlexServerId;
                    original.PlexLibraryId = library.Id;
                    mediaSize += original.Size;
                }
            }

            context.PlexOtherVideos.AddRange(videos);
            await context.SaveChangesAsync();
            await context.SetOtherVideoMediaMetrics(library.Id, videos.Count, mediaSize);
        }

        return context;
    }
    #endregion
}
