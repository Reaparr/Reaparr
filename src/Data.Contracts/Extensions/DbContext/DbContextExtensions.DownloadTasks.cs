namespace Reaparr.Data.Contracts;

// TODO Look for performance improvements in these extensions and or to clean it up. There are a lot of queries that could be optimized and reduced in number, especially when retrieving download tasks by server or getting download task keys.
public static partial class DbContextExtensions
{
    public static Task<bool> HasUnfinishedDownloadsAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        int plexLibraryId = 0,
        CancellationToken cancellationToken = default
    ) =>
        dbContext
            .DownloadTaskMovieFile.Select(x => new
            {
                x.PlexServerId,
                x.PlexLibraryId,
                x.DownloadStatus,
            })
            .Concat(
                dbContext.DownloadTaskTvShowEpisodeFile.Select(x => new
                {
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.DownloadStatus,
                })
            )
            .Concat(
                dbContext.DownloadTaskMusicTrackFiles.Select(x => new
                {
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.DownloadStatus,
                })
            )
            .Concat(
                dbContext.DownloadTaskPhotoImageFiles.Select(x => new
                {
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.DownloadStatus,
                })
            )
            .Concat(
                dbContext.DownloadTaskOtherVideoFiles.Select(x => new
                {
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.DownloadStatus,
                })
            )
            .AnyAsync(
                x =>
                    x.PlexServerId == plexServerId
                    && (plexLibraryId == 0 || x.PlexLibraryId == plexLibraryId)
                    && x.DownloadStatus != DownloadStatus.Completed,
                cancellationToken
            );

    public static async Task<Result<(string DownloadUrl, PlexServerToken plexServerToken)>> GetDownloadUrl(
        this IReaparrDbContext dbContext,
        int plexServerId,
        string fileLocationUrl,
        CancellationToken cancellationToken = default
    )
    {
        var plexServerConnectionResult = await dbContext.ChoosePlexServerConnection(plexServerId, cancellationToken);
        if (plexServerConnectionResult.IsFailed)
            return plexServerConnectionResult.ToResult().LogError();

        var plexServerConnection = plexServerConnectionResult.Value;
        var plexServer = plexServerConnection.PlexServer;

        var tokenResult = await dbContext.GetPlexServerTokenAsync(plexServerId, cancellationToken);
        if (tokenResult.IsFailed)
        {
            _log.Here().Error("Could not find a valid token for server {ServerName}", plexServer?.Name ?? "Unknown");
            return tokenResult.ToResult();
        }

        var token = tokenResult.Value;
        var downloadUrl = plexServerConnection.GetDownloadUrl(fileLocationUrl, token.AuthToken);
        return Result.Ok((downloadUrl, tokenResult.Value));
    }

    public static async Task<DownloadTaskKey?> GetDownloadTaskKeyAsync(
        this IReaparrDbContext dbContext,
        Guid guid,
        CancellationToken cancellationToken = default
    )
    {
        if (guid == Guid.Empty)
            return null;

        var queries = new List<IQueryable<DownloadTaskKey>>
        {
            dbContext.DownloadTaskTvShow.ProjectToKey(),
            dbContext.DownloadTaskTvShowSeason.ProjectToKey(),
            dbContext.DownloadTaskTvShowEpisode.ProjectToKey(),
            dbContext.DownloadTaskTvShowEpisodeFile.ProjectToKey(),
            dbContext.DownloadTaskMovie.ProjectToKey(),
            dbContext.DownloadTaskMovieFile.ProjectToKey(),
            dbContext.DownloadTaskPhotoFolders.ProjectToKey(),
            dbContext.DownloadTaskPhotoImageFiles.ProjectToKey(),
            dbContext.DownloadTaskMusicArtists.ProjectToKey(),
            dbContext.DownloadTaskMusicAlbums.ProjectToKey(),
            dbContext.DownloadTaskMusicTracks.ProjectToKey(),
            dbContext.DownloadTaskMusicTrackFiles.ProjectToKey(),
            dbContext.DownloadTaskOtherVideos.ProjectToKey(),
            dbContext.DownloadTaskOtherVideoFiles.ProjectToKey(),
        };

        foreach (var query in queries)
        {
            var downloadTaskKey = await query.FirstOrDefaultAsync(x => x.Id == guid, cancellationToken);
            if (downloadTaskKey is not null)
                return downloadTaskKey;
        }

        return null;
    }

    public static async Task<List<DownloadTaskKey>> GetDownloadTaskKeysAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyList<Guid> guids,
        CancellationToken cancellationToken = default
    )
    {
        if (guids.Count == 0)
            return [];

        var filtered = guids.Where(g => g != Guid.Empty).ToList();
        if (filtered.Count == 0)
            return [];

        // Filter BEFORE projecting so EF Core can translate the UNION across different entity
        // types. Applying .Where() after .ProjectToKey() (which uses Select) would place the
        // predicate after a client projection and cause a translation exception.
        var queries = new[]
        {
            dbContext.DownloadTaskTvShow.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskTvShowSeason.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskTvShowEpisode.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskTvShowEpisodeFile.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskMovie.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskMovieFile.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskPhotoFolders.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskPhotoImageFiles.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskMusicArtists.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskMusicAlbums.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskMusicTracks.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskMusicTrackFiles.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskOtherVideos.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
            dbContext.DownloadTaskOtherVideoFiles.Where(x => filtered.Contains(x.Id)).ProjectToKey(),
        };

        var keys = new List<DownloadTaskKey>();

        foreach (var query in queries)
            keys.AddRange(await query.ToListAsync(cancellationToken));

        return keys;
    }

    public static async Task<List<DownloadTaskKey>> GetDownloadTaskKeysByStatusAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyCollection<DownloadTaskKey> keys,
        IReadOnlyCollection<DownloadStatus> statuses,
        CancellationToken cancellationToken = default
    )
    {
        if (keys.Count == 0 || statuses.Count == 0)
            return [];

        var byType = keys.ToLookup(x => x.Type);
        var queries = new List<IQueryable<DownloadTaskKey>>();

        if (byType[DownloadTaskType.Movie].Any())
            queries.Add(
                dbContext
                    .DownloadTaskMovie.Where(x =>
                        byType[DownloadTaskType.Movie].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.MovieData].Any())
            queries.Add(
                dbContext
                    .DownloadTaskMovieFile.Where(x =>
                        byType[DownloadTaskType.MovieData].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.TvShow].Any())
            queries.Add(
                dbContext
                    .DownloadTaskTvShow.Where(x =>
                        byType[DownloadTaskType.TvShow].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.Season].Any())
            queries.Add(
                dbContext
                    .DownloadTaskTvShowSeason.Where(x =>
                        byType[DownloadTaskType.Season].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.Episode].Any())
            queries.Add(
                dbContext
                    .DownloadTaskTvShowEpisode.Where(x =>
                        byType[DownloadTaskType.Episode].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.EpisodeData].Any())
            queries.Add(
                dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x =>
                        byType[DownloadTaskType.EpisodeData].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.PhotoFolder].Any())
            queries.Add(
                dbContext
                    .DownloadTaskPhotoFolders.Where(x =>
                        byType[DownloadTaskType.PhotoFolder].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.PhotoImage].Any())
            queries.Add(
                dbContext
                    .DownloadTaskPhotoImageFiles.Where(x =>
                        byType[DownloadTaskType.PhotoImage].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.MusicArtist].Any())
            queries.Add(
                dbContext
                    .DownloadTaskMusicArtists.Where(x =>
                        byType[DownloadTaskType.MusicArtist].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.MusicAlbum].Any())
            queries.Add(
                dbContext
                    .DownloadTaskMusicAlbums.Where(x =>
                        byType[DownloadTaskType.MusicAlbum].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.MusicTrack].Any())
            queries.Add(
                dbContext
                    .DownloadTaskMusicTracks.Where(x =>
                        byType[DownloadTaskType.MusicTrack].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.MusicTrackData].Any())
            queries.Add(
                dbContext
                    .DownloadTaskMusicTrackFiles.Where(x =>
                        byType[DownloadTaskType.MusicTrackData].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.OtherVideo].Any())
            queries.Add(
                dbContext
                    .DownloadTaskOtherVideos.Where(x =>
                        byType[DownloadTaskType.OtherVideo].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (byType[DownloadTaskType.OtherVideoData].Any())
            queries.Add(
                dbContext
                    .DownloadTaskOtherVideoFiles.Where(x =>
                        byType[DownloadTaskType.OtherVideoData].Select(y => y.Id).Contains(x.Id)
                        && statuses.Contains(x.DownloadStatus)
                    )
                    .Select(x => x.ToKey())
            );

        if (queries.Count == 0)
            return [];

        var resultKeys = new List<DownloadTaskKey>();
        foreach (var query in queries)
            resultKeys.AddRange(await query.ToListAsync(cancellationToken));

        return [.. resultKeys.Distinct()];
    }

    public static async Task<HashSet<string>> GetActiveDownloadDirectoriesAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyCollection<DownloadTaskKey> excludedKeys,
        CancellationToken cancellationToken = default
    )
    {
        var directories = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
        );
        await AddActiveDownloadDirectoriesAsync(
            dbContext.DownloadTaskMovieFile,
            DownloadTaskType.MovieData,
            excludedKeys,
            directories,
            cancellationToken
        );
        await AddActiveDownloadDirectoriesAsync(
            dbContext.DownloadTaskTvShowEpisodeFile,
            DownloadTaskType.EpisodeData,
            excludedKeys,
            directories,
            cancellationToken
        );
        await AddActiveDownloadDirectoriesAsync(
            dbContext.DownloadTaskMusicTrackFiles,
            DownloadTaskType.MusicTrackData,
            excludedKeys,
            directories,
            cancellationToken
        );
        await AddActiveDownloadDirectoriesAsync(
            dbContext.DownloadTaskPhotoImageFiles,
            DownloadTaskType.PhotoImage,
            excludedKeys,
            directories,
            cancellationToken
        );
        await AddActiveDownloadDirectoriesAsync(
            dbContext.DownloadTaskOtherVideoFiles,
            DownloadTaskType.OtherVideoData,
            excludedKeys,
            directories,
            cancellationToken
        );
        return directories;
    }

    private static async Task AddActiveDownloadDirectoriesAsync<T>(
        IQueryable<T> query,
        DownloadTaskType type,
        IReadOnlyCollection<DownloadTaskKey> excludedKeys,
        HashSet<string> directories,
        CancellationToken cancellationToken
    )
        where T : DownloadTaskFileBase
    {
        var excludedIds = excludedKeys.Where(x => x.Type == type).Select(x => x.Id).ToList();
        var directoryMetas = await query
            .Where(x =>
                x.DownloadStatus != DownloadStatus.Completed
                && x.DownloadStatus != DownloadStatus.Deleted
                && (excludedIds.Count == 0 || !excludedIds.Contains(x.Id))
            )
            .Select(x => x.DirectoryMeta)
            .ToListAsync(cancellationToken);

        foreach (var directoryMeta in directoryMetas)
        {
            var directory = directoryMeta.GetDownloadDirectory(type);
            if (!string.IsNullOrEmpty(directory))
                directories.Add(directory);
        }
    }

    public static async Task<DownloadTaskType> GetDownloadTaskTypeAsync(
        this IReaparrDbContext dbContext,
        Guid guid,
        CancellationToken cancellationToken = default
    )
    {
        if (guid == Guid.Empty)
            return DownloadTaskType.None;

        if (await dbContext.DownloadTaskTvShow.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.TvShow;

        if (await dbContext.DownloadTaskMovie.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.Movie;

        if (await dbContext.DownloadTaskTvShowSeason.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.Season;

        if (await dbContext.DownloadTaskTvShowEpisode.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.Episode;

        if (await dbContext.DownloadTaskTvShowEpisodeFile.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.EpisodeData;

        if (await dbContext.DownloadTaskMovieFile.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.MovieData;

        if (await dbContext.DownloadTaskPhotoFolders.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.PhotoFolder;

        if (await dbContext.DownloadTaskPhotoImageFiles.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.PhotoImage;

        if (await dbContext.DownloadTaskMusicArtists.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.MusicArtist;

        if (await dbContext.DownloadTaskMusicAlbums.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.MusicAlbum;

        if (await dbContext.DownloadTaskMusicTracks.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.MusicTrack;

        if (await dbContext.DownloadTaskMusicTrackFiles.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.MusicTrackData;

        if (await dbContext.DownloadTaskOtherVideos.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.OtherVideo;

        if (await dbContext.DownloadTaskOtherVideoFiles.AnyAsync(x => x.Id == guid, cancellationToken))
            return DownloadTaskType.OtherVideoData;

        return DownloadTaskType.None;
    }

    /// <summary>
    /// Retrieves a <see cref="DownloadTaskGeneric"/> from the database based on the <paramref name="key"/> with all its children and related entities.
    /// </summary>
    /// <param name="dbContext"> The <see cref="IReaparrDbContext"/> to query. </param>
    /// <param name="key"> The <see cref="DownloadTaskKey"/> to retrieve the <see cref="DownloadTaskGeneric"/> by. </param>
    /// <param name="cancellationToken"> The token to monitor for cancellation requests. </param>
    /// <returns> The <see cref="DownloadTaskGeneric"/> if found, otherwise null. </returns>
    public static Task<DownloadTaskGeneric?> GetDownloadTaskAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken = default
    ) => dbContext.GetDownloadTaskAsync(key.Id, key.Type, cancellationToken);

    /// <summary>
    /// Retrieves a <see cref="DownloadTaskGeneric"/> from the database based on the <paramref name="id"/> and <paramref name="type"/> with all its children and related entities.
    /// </summary>
    /// <param name="dbContext"> The <see cref="IReaparrDbContext"/> to query. </param>
    /// <param name="id"> The id of the <see cref="DownloadTaskGeneric"/> to retrieve. </param>
    /// <param name="type"> The type of the root <see cref="DownloadTaskGeneric"/> to retrieve. </param>
    /// <param name="cancellationToken"> The token to monitor for cancellation requests. </param>
    /// <returns> The <see cref="DownloadTaskGeneric"/> if found, otherwise null. </returns>
    public static async Task<DownloadTaskGeneric?> GetDownloadTaskAsync(
        this IReaparrDbContext dbContext,
        Guid id,
        DownloadTaskType type = DownloadTaskType.None,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            if (id == Guid.Empty)
                return null;

            if (type == DownloadTaskType.None)
                type = await dbContext.GetDownloadTaskTypeAsync(id, cancellationToken);

            switch (type)
            {
                // DownloadTaskType.Movie
                case DownloadTaskType.Movie:
                    return (
                        await dbContext
                            .DownloadTaskMovie.IncludeAll()
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric() ?? null;

                // DownloadTaskType.MovieData
                case DownloadTaskType.MovieData:
                    return (
                        await dbContext
                            .DownloadTaskMovieFile.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric() ?? null;

                // DownloadTaskType.TvShow
                case DownloadTaskType.TvShow:
                    return (
                        await dbContext
                            .DownloadTaskTvShow.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .Include(x => x.Children)
                                .ThenInclude(x => x.Children)
                                    .ThenInclude(x => x.Children)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric() ?? null;

                // DownloadTaskType.TvShowSeason
                case DownloadTaskType.Season:
                    return (
                        await dbContext
                            .DownloadTaskTvShowSeason.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .Include(x => x.Children)
                                .ThenInclude(x => x.Children)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric() ?? null;

                // DownloadTaskType.Episode
                case DownloadTaskType.Episode:
                    return (
                        await dbContext
                            .DownloadTaskTvShowEpisode.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .Include(x => x.Children)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric() ?? null;

                // DownloadTaskType.EpisodeData
                case DownloadTaskType.EpisodeData:
                    return (
                        await dbContext
                            .DownloadTaskTvShowEpisodeFile.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric() ?? null;

                case DownloadTaskType.PhotoFolder:
                    return await GetPhotoFolderTaskAsync(dbContext, id, cancellationToken);

                case DownloadTaskType.PhotoImage:
                    return (
                        await dbContext
                            .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
                            .Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();

                case DownloadTaskType.MusicArtist:
                    return (
                        await dbContext
                            .DownloadTaskMusicArtists.IncludeAll()
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();
                case DownloadTaskType.MusicAlbum:
                    return (
                        await dbContext
                            .DownloadTaskMusicAlbums.IncludeAll()
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();
                case DownloadTaskType.MusicTrack:
                    return (
                        await dbContext
                            .DownloadTaskMusicTracks.IncludeAll()
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();
                case DownloadTaskType.MusicTrackData:
                    return (
                        await dbContext
                            .DownloadTaskMusicTrackFiles.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();
                case DownloadTaskType.OtherVideo:
                    return (
                        await dbContext
                            .DownloadTaskOtherVideos.IncludeAll()
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();
                case DownloadTaskType.OtherVideoData:
                    return (
                        await dbContext
                            .DownloadTaskOtherVideoFiles.Include(x => x.PlexServer)
                            .Include(x => x.PlexLibrary)
                            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                    )?.ToGeneric();

                default:
                    return null;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Here().ErrorResult(ex);
            throw;
        }
    }

    public static async Task<DownloadStatus> GetDownloadTaskStatusAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            if (!key.IsValid)
            {
                _log.Here()
                    .Error(
                        "Invalid {Name} {Key} in {GetDownloadTaskStatus}",
                        nameof(DownloadTaskKey),
                        key.ToString(),
                        nameof(GetDownloadTaskStatusAsync)
                    );
                return DownloadStatus.Unknown;
            }

            switch (key.Type)
            {
                // DownloadTaskType.Movie
                case DownloadTaskType.Movie:
                    return await dbContext
                        .DownloadTaskMovie.Where(x => x.Id == key.Id)
                        .Take(1)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                // DownloadTaskType.MovieData
                case DownloadTaskType.MovieData:
                    return await dbContext
                        .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                        .Take(1)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                // DownloadTaskType.TvShow
                case DownloadTaskType.TvShow:
                    return await dbContext
                        .DownloadTaskTvShow.Where(x => x.Id == key.Id)
                        .Take(1)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                // DownloadTaskType.TvShowSeason
                case DownloadTaskType.Season:
                    return await dbContext
                        .DownloadTaskTvShowSeason.Where(x => x.Id == key.Id)
                        .Take(1)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                // DownloadTaskType.Episode
                case DownloadTaskType.Episode:
                    return await dbContext
                        .DownloadTaskTvShowEpisode.Where(x => x.Id == key.Id)
                        .Take(1)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                // DownloadTaskType.EpisodeData
                case DownloadTaskType.EpisodeData:
                    return await dbContext
                        .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == key.Id)
                        .Take(1)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.PhotoFolder:
                    return await dbContext
                        .DownloadTaskPhotoFolders.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.PhotoImage:
                    return await dbContext
                        .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.MusicArtist:
                    return await dbContext
                        .DownloadTaskMusicArtists.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.MusicAlbum:
                    return await dbContext
                        .DownloadTaskMusicAlbums.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.MusicTrack:
                    return await dbContext
                        .DownloadTaskMusicTracks.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.MusicTrackData:
                    return await dbContext
                        .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.OtherVideo:
                    return await dbContext
                        .DownloadTaskOtherVideos.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                case DownloadTaskType.OtherVideoData:
                    return await dbContext
                        .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                        .Select(x => x.DownloadStatus)
                        .FirstOrDefaultAsync(cancellationToken);

                default:
                    _log.Here()
                        .Error(
                            "Unsupported {Name} {Type} in {GetDownloadTaskStatus}",
                            nameof(DownloadTaskType),
                            key.Type,
                            nameof(GetDownloadTaskStatusAsync)
                        );
                    return DownloadStatus.Unknown;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Here().ErrorResult(ex);
        }

        return DownloadStatus.Unknown;
    }

    public static async Task<DownloadTaskFileBase?> GetDownloadTaskFileAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken = default
    )
    {
        switch (key.Type)
        {
            // DownloadTaskType.MovieData
            case DownloadTaskType.MovieData:
                return await dbContext
                    .DownloadTaskMovieFile.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .FirstOrDefaultAsync(x => x.Id == key.Id, cancellationToken);

            // DownloadTaskType.EpisodeData
            case DownloadTaskType.EpisodeData:
                return await dbContext
                    .DownloadTaskTvShowEpisodeFile.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .FirstOrDefaultAsync(x => x.Id == key.Id, cancellationToken);
            case DownloadTaskType.PhotoImage:
                return await dbContext
                    .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
                    .Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .FirstOrDefaultAsync(x => x.Id == key.Id, cancellationToken);
            case DownloadTaskType.MusicTrackData:
                return await dbContext
                    .DownloadTaskMusicTrackFiles.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .FirstOrDefaultAsync(x => x.Id == key.Id, cancellationToken);
            case DownloadTaskType.OtherVideoData:
                return await dbContext
                    .DownloadTaskOtherVideoFiles.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .FirstOrDefaultAsync(x => x.Id == key.Id, cancellationToken);

            default:
                return null;
        }
    }

    public static async Task<List<DownloadTaskFileBase>> GetDownloadTaskFilesAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyList<DownloadTaskKey> keys,
        CancellationToken cancellationToken = default
    )
    {
        if (keys.Count == 0)
            return [];

        var byType = keys.ToLookup(x => x.Type, x => x.Id);
        var files = new List<DownloadTaskFileBase>(keys.Count);

        await AddFilesAsync(dbContext.DownloadTaskMovieFile, DownloadTaskType.MovieData);
        await AddFilesAsync(dbContext.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData);
        await AddFilesAsync(
            dbContext.DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"]),
            DownloadTaskType.PhotoImage
        );
        await AddFilesAsync(dbContext.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData);
        await AddFilesAsync(dbContext.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData);

        return files;

        async Task AddFilesAsync<T>(IQueryable<T> set, DownloadTaskType dataType)
            where T : DownloadTaskFileBase
        {
            var ids = byType[dataType].Distinct().ToList();
            if (ids.Count == 0)
                return;

            files.AddRange(
                await set.Where(x => ids.Contains(x.Id))
                    .Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .ToListAsync(cancellationToken)
            );
        }
    }

    public static async Task<List<DownloadTaskFileBase>> GetDownloadTaskFilesByStatusAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyCollection<DownloadStatus> statuses,
        CancellationToken cancellationToken = default
    )
    {
        if (statuses.Count == 0)
            return [];

        var files = new List<DownloadTaskFileBase>();
        await AddFilesAsync(dbContext.DownloadTaskMovieFile);
        await AddFilesAsync(dbContext.DownloadTaskTvShowEpisodeFile);
        await AddFilesAsync(dbContext.DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"]));
        await AddFilesAsync(dbContext.DownloadTaskMusicTrackFiles);
        await AddFilesAsync(dbContext.DownloadTaskOtherVideoFiles);

        return files;

        async Task AddFilesAsync<T>(IQueryable<T> set)
            where T : DownloadTaskFileBase
        {
            files.AddRange(
                await set.Where(x => statuses.Contains(x.DownloadStatus))
                    .Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .ToListAsync(cancellationToken)
            );
        }
    }

    /// <summary>Loads only branches relevant to queue selection, in the same order as the full download tree.</summary>
    public static async Task<List<DownloadTaskGeneric>> GetDownloadQueueCandidatesAsync(
        this IReaparrDbContext dbContext,
        int serverId,
        DownloadStatus[] statuses,
        CancellationToken cancellationToken
    )
    {
        var movies = await dbContext
            .DownloadTaskMovie.AsNoTracking()
            .Where(x => x.PlexServerId == serverId && x.Children.Any(file => statuses.Contains(file.DownloadStatus)))
            .Include(x =>
                x.Children.Where(file => statuses.Contains(file.DownloadStatus)).OrderBy(file => file.CreatedAt)
            )
            .ToListAsync(cancellationToken);
        var shows = await dbContext
            .DownloadTaskTvShow.AsNoTracking()
            .Where(x =>
                x.PlexServerId == serverId
                && x.Children.Any(season =>
                    season.Children.Any(episode => episode.Children.Any(file => statuses.Contains(file.DownloadStatus)))
                )
            )
            .Include(x =>
                x.Children.Where(season =>
                        season.Children.Any(episode =>
                            episode.Children.Any(file => statuses.Contains(file.DownloadStatus))
                        )
                    )
                    .OrderBy(season => season.CreatedAt)
            )
                .ThenInclude(season =>
                    season
                        .Children.Where(episode => episode.Children.Any(file => statuses.Contains(file.DownloadStatus)))
                        .OrderBy(episode => episode.CreatedAt)
                )
                    .ThenInclude(episode =>
                        episode
                            .Children.Where(file => statuses.Contains(file.DownloadStatus))
                            .OrderBy(file => file.CreatedAt)
                    )
            .ToListAsync(cancellationToken);
        var artists = await dbContext
            .DownloadTaskMusicArtists.AsNoTracking()
            .Where(x =>
                x.PlexServerId == serverId
                && x.Children.Any(album =>
                    album.Children.Any(track => track.Children.Any(file => statuses.Contains(file.DownloadStatus)))
                )
            )
            .Include(x =>
                x.Children.Where(album =>
                        album.Children.Any(track => track.Children.Any(file => statuses.Contains(file.DownloadStatus)))
                    )
                    .OrderBy(album => album.CreatedAt)
            )
                .ThenInclude(album =>
                    album
                        .Children.Where(track => track.Children.Any(file => statuses.Contains(file.DownloadStatus)))
                        .OrderBy(track => track.CreatedAt)
                )
                    .ThenInclude(track =>
                        track
                            .Children.Where(file => statuses.Contains(file.DownloadStatus))
                            .OrderBy(file => file.CreatedAt)
                    )
            .ToListAsync(cancellationToken);
        var photos = await GetPhotoQueueCandidatesAsync(dbContext, serverId, statuses, cancellationToken);
        var videos = await dbContext
            .DownloadTaskOtherVideos.AsNoTracking()
            .Where(x => x.PlexServerId == serverId && x.Children.Any(file => statuses.Contains(file.DownloadStatus)))
            .Include(x =>
                x.Children.Where(file => statuses.Contains(file.DownloadStatus)).OrderBy(file => file.CreatedAt)
            )
            .ToListAsync(cancellationToken);

        var candidates = new List<DownloadTaskGeneric>(
            movies.Count + shows.Count + artists.Count + photos.Count + videos.Count
        );
        candidates.AddRange(movies.Select(x => x.ToGeneric()));
        candidates.AddRange(shows.Select(x => x.ToGeneric()));
        candidates.AddRange(artists.Select(x => x.ToGeneric()));
        candidates.AddRange(photos.Select(x => x.ToGeneric()));
        candidates.AddRange(videos.Select(x => x.ToGeneric()));
        candidates.Sort((x, y) => DateTime.Compare(x.CreatedAt, y.CreatedAt));
        return candidates;
    }

    private static async Task<List<DownloadTaskPhotoFolder>> GetPhotoQueueCandidatesAsync(
        IReaparrDbContext dbContext,
        int serverId,
        DownloadStatus[] statuses,
        CancellationToken cancellationToken
    )
    {
        var files = await dbContext
            .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
            .AsNoTracking()
            .Where(x => x.PlexServerId == serverId && statuses.Contains(x.DownloadStatus))
            .ToListAsync(cancellationToken);
        if (files.Count == 0)
            return [];

        var folderSet = dbContext
            .DownloadTaskPhotoFolders.IgnoreQueryFilters(["IsEnabled"])
            .AsNoTracking()
            .Where(x => x.PlexServerId == serverId);
        var parents = await folderSet
            .Select(x => new { x.Id, x.ParentId })
            .ToDictionaryAsync(x => x.Id, x => x.ParentId, cancellationToken);
        var candidateFolders = new HashSet<Guid>();
        foreach (var file in files)
        {
            Guid? id = file.ParentId;
            while (
                id is { } folderId && parents.TryGetValue(folderId, out var parentId) && candidateFolders.Add(folderId)
            )
                id = parentId;
        }

        var folders = await folderSet.Where(x => candidateFolders.Contains(x.Id)).ToListAsync(cancellationToken);
        AttachPhotoFolderGraph(folders, files);
        return folders.Where(x => x.ParentId is null).OrderBy(x => x.CreatedAt).ToList();
    }

    public static async Task<List<DownloadTaskGeneric>> GetAllDownloadTasksByServerAsync(
        this IReaparrDbContext dbContext,
        int plexServerId = 0,
        bool asTracking = false,
        CancellationToken cancellationToken = default
    )
    {
        var downloadTasks = new List<DownloadTaskGeneric>();

        var downloadTasksMovies = await dbContext
            .DownloadTaskMovie.AsTracking(
                asTracking ? QueryTrackingBehavior.TrackAll : QueryTrackingBehavior.NoTracking
            )
            .IncludeAll()
            .Where(x => plexServerId <= 0 || x.PlexServerId == plexServerId)
            .ToListAsync(cancellationToken);

        var downloadTasksTvShows = await dbContext
            .DownloadTaskTvShow.AsTracking(
                asTracking ? QueryTrackingBehavior.TrackAll : QueryTrackingBehavior.NoTracking
            )
            .IncludeAll()
            .Where(x => plexServerId <= 0 || x.PlexServerId == plexServerId)
            .ToListAsync(cancellationToken);

        var downloadTasksMusicArtists = await dbContext
            .DownloadTaskMusicArtists.AsTracking(
                asTracking ? QueryTrackingBehavior.TrackAll : QueryTrackingBehavior.NoTracking
            )
            .IncludeAll()
            .Where(x => plexServerId <= 0 || x.PlexServerId == plexServerId)
            .ToListAsync(cancellationToken);

        var downloadTasksPhotoFolders = await GetPhotoFolderRootsAsync(
            dbContext,
            plexServerId,
            asTracking,
            cancellationToken
        );
        var downloadTasksOtherVideos = await dbContext
            .DownloadTaskOtherVideos.AsTracking(
                asTracking ? QueryTrackingBehavior.TrackAll : QueryTrackingBehavior.NoTracking
            )
            .IncludeAll()
            .Where(x => plexServerId <= 0 || x.PlexServerId == plexServerId)
            .ToListAsync(cancellationToken);

        downloadTasks.AddRange(downloadTasksMovies.Select(x => x.ToGeneric()));
        downloadTasks.AddRange(downloadTasksTvShows.Select(x => x.ToGeneric()));
        downloadTasks.AddRange(downloadTasksMusicArtists.Select(x => x.ToGeneric()));
        downloadTasks.AddRange(downloadTasksPhotoFolders.Select(x => x.ToGeneric()));
        downloadTasks.AddRange(downloadTasksOtherVideos.Select(x => x.ToGeneric()));

        // Sort by CreatedAt
        downloadTasks.Sort((x, y) => DateTime.Compare(x.CreatedAt, y.CreatedAt));

        return downloadTasks;
    }

    public static async Task<List<DownloadTaskGeneric>> GetDownloadProgressTasksByServerAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        CancellationToken cancellationToken = default
    )
    {
        var isFilteredByServer = plexServerId > 0;

        var rows = await dbContext
            .DownloadTaskMovie.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
            .Select(x => new DownloadProgressRow
            {
                Id = x.Id,
                ParentId = null,
                PlexApiRatingKey = x.PlexApiRatingKey,
                Title = x.Title,
                FullTitle = x.FullTitle,
                MediaType = PlexMediaType.Movie,
                DownloadTaskType = DownloadTaskType.Movie,
                DownloadStatus = x.DownloadStatus,
                CreatedAt = x.CreatedAt,
                PlexServerId = x.PlexServerId,
                PlexLibraryId = x.PlexLibraryId,
                DataReceived = 0,
                DataTotal = 0,
                Percentage = 0,
                DownloadSpeed = 0,
                TimeRemaining = 0,
                FileTransferSpeed = 0,
                FileDataTransferred = 0,
            })
            .Concat(
                dbContext
                    .DownloadTaskMovieFile.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = x.ParentId,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.Movie,
                        DownloadTaskType = DownloadTaskType.MovieData,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = x.DataReceived,
                        DataTotal = x.DataTotal,
                        Percentage = x.Percentage,
                        DownloadSpeed = x.DownloadSpeed,
                        TimeRemaining = x.TimeRemaining,
                        FileTransferSpeed = x.FileTransferSpeed,
                        FileDataTransferred = x.FileDataTransferred,
                    })
            )
            .Concat(
                dbContext
                    .DownloadTaskTvShow.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = null,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.TvShow,
                        DownloadTaskType = DownloadTaskType.TvShow,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = 0,
                        DataTotal = 0,
                        Percentage = 0,
                        DownloadSpeed = 0,
                        TimeRemaining = 0,
                        FileTransferSpeed = 0,
                        FileDataTransferred = 0,
                    })
            )
            .Concat(
                dbContext
                    .DownloadTaskTvShowSeason.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = x.ParentId,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.Season,
                        DownloadTaskType = DownloadTaskType.Season,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = 0,
                        DataTotal = 0,
                        Percentage = 0,
                        DownloadSpeed = 0,
                        TimeRemaining = 0,
                        FileTransferSpeed = 0,
                        FileDataTransferred = 0,
                    })
            )
            .Concat(
                dbContext
                    .DownloadTaskTvShowEpisode.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = x.ParentId,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.Episode,
                        DownloadTaskType = DownloadTaskType.Episode,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = 0,
                        DataTotal = 0,
                        Percentage = 0,
                        DownloadSpeed = 0,
                        TimeRemaining = 0,
                        FileTransferSpeed = 0,
                        FileDataTransferred = 0,
                    })
            )
            .Concat(
                dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = x.ParentId,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.Episode,
                        DownloadTaskType = DownloadTaskType.EpisodeData,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = x.DataReceived,
                        DataTotal = x.DataTotal,
                        Percentage = x.Percentage,
                        DownloadSpeed = x.DownloadSpeed,
                        TimeRemaining = x.TimeRemaining,
                        FileTransferSpeed = x.FileTransferSpeed,
                        FileDataTransferred = x.FileDataTransferred,
                    })
            )
            .Concat(
                dbContext
                    .DownloadTaskPhotoFolders.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = x.ParentId,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.PhotoAlbum,
                        DownloadTaskType = DownloadTaskType.PhotoFolder,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = 0,
                        DataTotal = 0,
                        Percentage = 0,
                        DownloadSpeed = 0,
                        TimeRemaining = 0,
                        FileTransferSpeed = 0,
                        FileDataTransferred = 0,
                    })
            )
            .Concat(
                dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                    .Select(x => new DownloadProgressRow
                    {
                        Id = x.Id,
                        ParentId = x.ParentId,
                        PlexApiRatingKey = x.PlexApiRatingKey,
                        Title = x.Title,
                        FullTitle = x.FullTitle,
                        MediaType = PlexMediaType.PhotoImage,
                        DownloadTaskType = DownloadTaskType.PhotoImage,
                        DownloadStatus = x.DownloadStatus,
                        CreatedAt = x.CreatedAt,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        DataReceived = x.DataReceived,
                        DataTotal = x.DataTotal,
                        Percentage = x.Percentage,
                        DownloadSpeed = x.DownloadSpeed,
                        TimeRemaining = x.TimeRemaining,
                        FileTransferSpeed = x.FileTransferSpeed,
                        FileDataTransferred = x.FileDataTransferred,
                    })
            )
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

        rows.AddRange(
            await dbContext
                .DownloadTaskMusicArtists.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                .Select(x => new DownloadProgressRow
                {
                    Id = x.Id,
                    ParentId = null,
                    PlexApiRatingKey = x.PlexApiRatingKey,
                    Title = x.Title,
                    FullTitle = x.FullTitle,
                    MediaType = PlexMediaType.MusicArtist,
                    DownloadTaskType = DownloadTaskType.MusicArtist,
                    DownloadStatus = x.DownloadStatus,
                    CreatedAt = x.CreatedAt,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    DataReceived = 0,
                    DataTotal = 0,
                    Percentage = 0,
                    DownloadSpeed = 0,
                    TimeRemaining = 0,
                    FileTransferSpeed = 0,
                    FileDataTransferred = 0,
                })
                .ToListAsync(cancellationToken)
        );
        rows.AddRange(
            await dbContext
                .DownloadTaskMusicAlbums.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                .Select(x => new DownloadProgressRow
                {
                    Id = x.Id,
                    ParentId = x.ParentId,
                    PlexApiRatingKey = x.PlexApiRatingKey,
                    Title = x.Title,
                    FullTitle = x.FullTitle,
                    MediaType = PlexMediaType.MusicAlbum,
                    DownloadTaskType = DownloadTaskType.MusicAlbum,
                    DownloadStatus = x.DownloadStatus,
                    CreatedAt = x.CreatedAt,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    DataReceived = 0,
                    DataTotal = 0,
                    Percentage = 0,
                    DownloadSpeed = 0,
                    TimeRemaining = 0,
                    FileTransferSpeed = 0,
                    FileDataTransferred = 0,
                })
                .ToListAsync(cancellationToken)
        );
        rows.AddRange(
            await dbContext
                .DownloadTaskMusicTracks.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                .Select(x => new DownloadProgressRow
                {
                    Id = x.Id,
                    ParentId = x.ParentId,
                    PlexApiRatingKey = x.PlexApiRatingKey,
                    Title = x.Title,
                    FullTitle = x.FullTitle,
                    MediaType = PlexMediaType.MusicTrack,
                    DownloadTaskType = DownloadTaskType.MusicTrack,
                    DownloadStatus = x.DownloadStatus,
                    CreatedAt = x.CreatedAt,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    DataReceived = 0,
                    DataTotal = 0,
                    Percentage = 0,
                    DownloadSpeed = 0,
                    TimeRemaining = 0,
                    FileTransferSpeed = 0,
                    FileDataTransferred = 0,
                })
                .ToListAsync(cancellationToken)
        );
        rows.AddRange(
            await dbContext
                .DownloadTaskMusicTrackFiles.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                .Select(x => new DownloadProgressRow
                {
                    Id = x.Id,
                    ParentId = x.ParentId,
                    PlexApiRatingKey = x.PlexApiRatingKey,
                    Title = x.Title,
                    FullTitle = x.FullTitle,
                    MediaType = PlexMediaType.MusicTrack,
                    DownloadTaskType = DownloadTaskType.MusicTrackData,
                    DownloadStatus = x.DownloadStatus,
                    CreatedAt = x.CreatedAt,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    DataReceived = x.DataReceived,
                    DataTotal = x.DataTotal,
                    Percentage = x.Percentage,
                    DownloadSpeed = x.DownloadSpeed,
                    TimeRemaining = x.TimeRemaining,
                    FileTransferSpeed = x.FileTransferSpeed,
                    FileDataTransferred = x.FileDataTransferred,
                })
                .ToListAsync(cancellationToken)
        );
        rows.AddRange(
            await dbContext
                .DownloadTaskOtherVideos.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                .Select(x => new DownloadProgressRow
                {
                    Id = x.Id,
                    ParentId = null,
                    PlexApiRatingKey = x.PlexApiRatingKey,
                    Title = x.Title,
                    FullTitle = x.FullTitle,
                    MediaType = PlexMediaType.OtherVideos,
                    DownloadTaskType = DownloadTaskType.OtherVideo,
                    DownloadStatus = x.DownloadStatus,
                    CreatedAt = x.CreatedAt,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    DataReceived = 0,
                    DataTotal = 0,
                    Percentage = 0,
                    DownloadSpeed = 0,
                    TimeRemaining = 0,
                    FileTransferSpeed = 0,
                    FileDataTransferred = 0,
                })
                .ToListAsync(cancellationToken)
        );
        rows.AddRange(
            await dbContext
                .DownloadTaskOtherVideoFiles.Where(x => !isFilteredByServer || x.PlexServerId == plexServerId)
                .Select(x => new DownloadProgressRow
                {
                    Id = x.Id,
                    ParentId = x.ParentId,
                    PlexApiRatingKey = x.PlexApiRatingKey,
                    Title = x.Title,
                    FullTitle = x.FullTitle,
                    MediaType = PlexMediaType.OtherVideos,
                    DownloadTaskType = DownloadTaskType.OtherVideoData,
                    DownloadStatus = x.DownloadStatus,
                    CreatedAt = x.CreatedAt,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    DataReceived = x.DataReceived,
                    DataTotal = x.DataTotal,
                    Percentage = x.Percentage,
                    DownloadSpeed = x.DownloadSpeed,
                    TimeRemaining = x.TimeRemaining,
                    FileTransferSpeed = x.FileTransferSpeed,
                    FileDataTransferred = x.FileDataTransferred,
                })
                .ToListAsync(cancellationToken)
        );

        if (rows.Count == 0)
            return [];

        var byId = rows.ToDictionary(x => x.Id, CreateNode);
        foreach (var row in rows.Where(x => x.ParentId.HasValue))
        {
            if (!byId.TryGetValue(row.ParentId!.Value, out var parent))
                continue;

            parent.Children.Add(byId[row.Id]);
        }

        var roots = rows.Where(x => !x.ParentId.HasValue).Select(x => byId[x.Id]).OrderBy(x => x.CreatedAt).ToList();

        foreach (var root in roots)
            root.Calculate();

        return roots;

        static DownloadTaskGeneric CreateNode(DownloadProgressRow row) =>
            new()
            {
                Id = row.Id,
                RatingKey = row.PlexApiRatingKey,
                Title = row.Title,
                FullTitle = row.FullTitle,
                MediaType = row.MediaType,
                DownloadTaskType = row.DownloadTaskType,
                DownloadStatus = row.DownloadStatus,
                CreatedAt = row.CreatedAt,
                FileName = string.Empty,
                IsDownloadable = row.ParentId.HasValue && row.DownloadTaskType.IsDownloadable(),
                DownloadDirectory = string.Empty,
                AudioQuality = AudioQuality.None,
                VideoQuality = VideoQuality.None,
                DestinationDirectory = string.Empty,
                FileLocationUrl = string.Empty,
                DataReceived = row.DataReceived,
                DataTotal = row.DataTotal,
                Percentage = row.Percentage,
                DownloadSpeed = row.DownloadSpeed,
                TimeRemaining = row.TimeRemaining,
                FileTransferSpeed = row.FileTransferSpeed,
                FileDataTransferred = row.FileDataTransferred,
                CurrentFileTransferBytesOffset = 0,
                Children = [],
                ParentId = row.ParentId ?? Guid.Empty,
                PlexServer = null,
                PlexServerId = row.PlexServerId,
                PlexLibrary = null,
                PlexLibraryId = row.PlexLibraryId,
            };
    }

    public static async Task UpdateDownloadProgress(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        IDownloadTaskProgress progress,
        DirectDownloadSnapshot? snapshot = null,
        CancellationToken cancellationToken = default
    )
    {
        switch (key.Type)
        {
            case DownloadTaskType.MovieData:
                await dbContext
                    .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, progress.DownloadSpeed)
                                .SetProperty(x => x.DataReceived, progress.DataReceived)
                                .SetProperty(x => x.DataTotal, progress.DataTotal)
                                .SetProperty(x => x.Percentage, progress.Percentage)
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.EpisodeData:
                await dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, progress.DownloadSpeed)
                                .SetProperty(x => x.DataReceived, progress.DataReceived)
                                .SetProperty(x => x.DataTotal, progress.DataTotal)
                                .SetProperty(x => x.Percentage, progress.Percentage)
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.PhotoImage:
                await dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, progress.DownloadSpeed)
                                .SetProperty(x => x.DataReceived, progress.DataReceived)
                                .SetProperty(x => x.DataTotal, progress.DataTotal)
                                .SetProperty(x => x.Percentage, progress.Percentage)
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.MusicTrackData:
                await dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, progress.DownloadSpeed)
                                .SetProperty(x => x.DataReceived, progress.DataReceived)
                                .SetProperty(x => x.DataTotal, progress.DataTotal)
                                .SetProperty(x => x.Percentage, progress.Percentage)
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.OtherVideoData:
                await dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, progress.DownloadSpeed)
                                .SetProperty(x => x.DataReceived, progress.DataReceived)
                                .SetProperty(x => x.DataTotal, progress.DataTotal)
                                .SetProperty(x => x.Percentage, progress.Percentage)
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.Movie:
            case DownloadTaskType.TvShow:
            case DownloadTaskType.Season:
            case DownloadTaskType.Episode:
            case DownloadTaskType.PhotoFolder:
                _log.Here()
                    .Error(
                        "{Name} of type {Type} is not supported in {MethodName}",
                        nameof(DownloadTaskType),
                        key.Type,
                        nameof(UpdateDownloadProgress)
                    );
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, "Unsupported download task type.");
        }
    }

    public static async Task<Result> ResetDownloadTaskProgress(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        DownloadStatus downloadStatus,
        CancellationToken cancellationToken = default
    )
    {
        switch (key.Type)
        {
            case DownloadTaskType.MovieData:
                await dbContext
                    .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.DataReceived, 0)
                                .SetProperty(x => x.Percentage, 0)
                                .SetProperty(x => x.TimeRemaining, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.FileDataTransferred, 0)
                                .SetProperty(x => x.CurrentFileTransferBytesOffset, 0)
                                .SetProperty(x => x.DirectDownloadSnapshot, (DirectDownloadSnapshot?)null)
                                .SetProperty(x => x.DownloadStatus, downloadStatus),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.EpisodeData:
                await dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.DataReceived, 0)
                                .SetProperty(x => x.Percentage, 0)
                                .SetProperty(x => x.TimeRemaining, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.FileDataTransferred, 0)
                                .SetProperty(x => x.CurrentFileTransferBytesOffset, 0)
                                .SetProperty(x => x.DirectDownloadSnapshot, (DirectDownloadSnapshot?)null)
                                .SetProperty(x => x.DownloadStatus, downloadStatus),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.PhotoImage:
                await dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.DataReceived, 0)
                                .SetProperty(x => x.Percentage, 0)
                                .SetProperty(x => x.TimeRemaining, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.FileDataTransferred, 0)
                                .SetProperty(x => x.CurrentFileTransferBytesOffset, 0)
                                .SetProperty(x => x.DirectDownloadSnapshot, (DirectDownloadSnapshot?)null)
                                .SetProperty(x => x.DownloadStatus, downloadStatus),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.MusicTrackData:
                await dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.DataReceived, 0)
                                .SetProperty(x => x.Percentage, 0)
                                .SetProperty(x => x.TimeRemaining, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.FileDataTransferred, 0)
                                .SetProperty(x => x.CurrentFileTransferBytesOffset, 0)
                                .SetProperty(x => x.DirectDownloadSnapshot, (DirectDownloadSnapshot?)null)
                                .SetProperty(x => x.DownloadStatus, downloadStatus),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.OtherVideoData:
                await dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.DataReceived, 0)
                                .SetProperty(x => x.Percentage, 0)
                                .SetProperty(x => x.TimeRemaining, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.FileDataTransferred, 0)
                                .SetProperty(x => x.CurrentFileTransferBytesOffset, 0)
                                .SetProperty(x => x.DirectDownloadSnapshot, (DirectDownloadSnapshot?)null)
                                .SetProperty(x => x.DownloadStatus, downloadStatus),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.Movie:
            case DownloadTaskType.TvShow:
            case DownloadTaskType.Season:
            case DownloadTaskType.Episode:
            case DownloadTaskType.PhotoFolder:
                return _log.Here()
                    .ErrorResult(
                        "{Name} of type {Type} is not supported in {MethodName}",
                        nameof(DownloadTaskType),
                        key.Type,
                        nameof(ResetDownloadTaskProgress)
                    );
            case DownloadTaskType.None:
            default:
                return Result.Fail("Unsupported DownloadTaskType {DownloadTaskType}", key.Type).LogError();
        }

        return Result.Ok();
    }

    public static async Task ClearDownloadSpeed(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken = default
    )
    {
        switch (key.Type)
        {
            case DownloadTaskType.MovieData:
                await dbContext
                    .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.TimeRemaining, 0),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.EpisodeData:
                await dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.TimeRemaining, 0),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.PhotoImage:
                await dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.TimeRemaining, 0),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.MusicTrackData:
                await dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.TimeRemaining, 0),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.OtherVideoData:
                await dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadSpeed, 0)
                                .SetProperty(x => x.FileTransferSpeed, 0)
                                .SetProperty(x => x.TimeRemaining, 0),
                        cancellationToken
                    );
                break;
        }
    }

    public static async Task UpdateDownloadFileTransferProgress(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        IDownloadFileTransferProgress progress,
        CancellationToken cancellationToken = default
    )
    {
        switch (key.Type)
        {
            case DownloadTaskType.MovieData:
                await dbContext
                    .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.FileTransferSpeed, progress.FileTransferSpeed)
                                .SetProperty(x => x.FileDataTransferred, progress.FileDataTransferred)
                                .SetProperty(
                                    x => x.CurrentFileTransferBytesOffset,
                                    progress.CurrentFileTransferBytesOffset
                                )
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(
                                    x => x.Percentage,
                                    x =>
                                        x.DataTotal > 0
                                            ? progress.CurrentFileTransferBytesOffset * 100m / x.DataTotal
                                            : 0m
                                ),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.EpisodeData:
                await dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.FileTransferSpeed, progress.FileTransferSpeed)
                                .SetProperty(x => x.FileDataTransferred, progress.FileDataTransferred)
                                .SetProperty(
                                    x => x.CurrentFileTransferBytesOffset,
                                    progress.CurrentFileTransferBytesOffset
                                )
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(
                                    x => x.Percentage,
                                    x =>
                                        x.DataTotal > 0
                                            ? progress.CurrentFileTransferBytesOffset * 100m / x.DataTotal
                                            : 0m
                                ),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.PhotoImage:
                await dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.FileTransferSpeed, progress.FileTransferSpeed)
                                .SetProperty(x => x.FileDataTransferred, progress.FileDataTransferred)
                                .SetProperty(
                                    x => x.CurrentFileTransferBytesOffset,
                                    progress.CurrentFileTransferBytesOffset
                                )
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(
                                    x => x.Percentage,
                                    x =>
                                        x.DataTotal > 0
                                            ? progress.CurrentFileTransferBytesOffset * 100m / x.DataTotal
                                            : 0m
                                ),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.MusicTrackData:
                await dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.FileTransferSpeed, progress.FileTransferSpeed)
                                .SetProperty(x => x.FileDataTransferred, progress.FileDataTransferred)
                                .SetProperty(
                                    x => x.CurrentFileTransferBytesOffset,
                                    progress.CurrentFileTransferBytesOffset
                                )
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(
                                    x => x.Percentage,
                                    x =>
                                        x.DataTotal > 0
                                            ? progress.CurrentFileTransferBytesOffset * 100m / x.DataTotal
                                            : 0m
                                ),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.OtherVideoData:
                await dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.FileTransferSpeed, progress.FileTransferSpeed)
                                .SetProperty(x => x.FileDataTransferred, progress.FileDataTransferred)
                                .SetProperty(
                                    x => x.CurrentFileTransferBytesOffset,
                                    progress.CurrentFileTransferBytesOffset
                                )
                                .SetProperty(x => x.TimeRemaining, progress.TimeRemaining)
                                .SetProperty(
                                    x => x.Percentage,
                                    x =>
                                        x.DataTotal > 0
                                            ? progress.CurrentFileTransferBytesOffset * 100m / x.DataTotal
                                            : 0m
                                ),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.Movie:
            case DownloadTaskType.TvShow:
            case DownloadTaskType.Season:
            case DownloadTaskType.Episode:
            case DownloadTaskType.PhotoFolder:
                _log.Here()
                    .Error(
                        "{Name} of type {Type} is not supported in {MethodName}",
                        nameof(DownloadTaskType),
                        key.Type,
                        nameof(UpdateDownloadFileTransferProgress)
                    );
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, "Unsupported download task type.");
        }
    }

    public static async Task<List<DownloadTaskKey>> GetDownloadableChildTaskKeys(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken = default
    )
    {
        var keys = new List<DownloadTaskKey>();
        var downloadTask = await dbContext.GetDownloadTaskAsync(key, cancellationToken);
        if (downloadTask is null)
            return keys;

        FindDownloadableTaskKeys([downloadTask]);

        return keys;

        void FindDownloadableTaskKeys(ICollection<DownloadTaskGeneric> tasks)
        {
            if (!tasks.Any())
                return;

            foreach (var task in tasks.OrderByNatural(x => x.FullTitle))
            {
                if (task.IsDownloadable)
                    keys.Add(task.ToKey());

                if (task.Children.Any())
                    FindDownloadableTaskKeys(task.Children);
            }
        }
    }

    public static async Task<List<DownloadTaskGeneric>> GetDownloadableChildTasks(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken = default
    )
    {
        var keys = await dbContext.GetDownloadableChildTaskKeys(key, cancellationToken);

        var results = new List<DownloadTaskGeneric>(keys.Count);
        foreach (var childKey in keys)
        {
            var task = await dbContext.GetDownloadTaskAsync(childKey, cancellationToken);
            if (task is not null)
                results.Add(task);
        }

        return results;
    }

    public static async Task<int> DeleteOrphanedParentTasksAsync(this IReaparrDbContext dbContext, CancellationToken ct)
    {
        var totalRowsDeleted = 0;

        totalRowsDeleted += await dbContext
            .DownloadTaskMovie.Where(x => !dbContext.DownloadTaskMovieFile.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShowEpisode.Where(x => !dbContext.DownloadTaskTvShowEpisodeFile.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShowSeason.Where(x => !dbContext.DownloadTaskTvShowEpisode.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShow.Where(x => !dbContext.DownloadTaskTvShowSeason.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await DeleteEmptyPhotoFoldersAsync(dbContext, dbContext.DownloadTaskPhotoFolders, ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicTracks.Where(x => !dbContext.DownloadTaskMusicTrackFiles.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicAlbums.Where(x => !dbContext.DownloadTaskMusicTracks.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicArtists.Where(x => !dbContext.DownloadTaskMusicAlbums.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskOtherVideos.Where(x => !dbContext.DownloadTaskOtherVideoFiles.Any(y => y.ParentId == x.Id))
            .ExecuteDeleteAsync(ct);

        return totalRowsDeleted;
    }

    public static async Task<int> DeleteOrphanedParentTasksByServerIdAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        CancellationToken ct
    )
    {
        var totalRowsDeleted = 0;

        totalRowsDeleted += await dbContext
            .DownloadTaskMovie.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskMovieFile.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShowEpisode.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskTvShowEpisodeFile.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShowSeason.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskTvShowEpisode.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShow.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskTvShowSeason.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await DeleteEmptyPhotoFoldersAsync(
            dbContext,
            dbContext.DownloadTaskPhotoFolders.Where(x => x.PlexServerId == plexServerId),
            ct
        );
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicTracks.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskMusicTrackFiles.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicAlbums.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskMusicTracks.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicArtists.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskMusicAlbums.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskOtherVideos.Where(x =>
                x.PlexServerId == plexServerId && !dbContext.DownloadTaskOtherVideoFiles.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        return totalRowsDeleted;
    }

    public static async Task<int> DeleteOrphanedParentTasksByRootIdsAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyCollection<Guid> rootIds,
        CancellationToken ct
    )
    {
        if (rootIds.Count == 0)
            return 0;

        var totalRowsDeleted = 0;

        totalRowsDeleted += await dbContext
            .DownloadTaskMovie.Where(x =>
                rootIds.Contains(x.Id) && !dbContext.DownloadTaskMovieFile.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShowEpisode.Where(x =>
                rootIds.Contains(x.Parent!.ParentId)
                && !dbContext.DownloadTaskTvShowEpisodeFile.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShowSeason.Where(x =>
                rootIds.Contains(x.ParentId) && !dbContext.DownloadTaskTvShowEpisode.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await dbContext
            .DownloadTaskTvShow.Where(x =>
                rootIds.Contains(x.Id) && !dbContext.DownloadTaskTvShowSeason.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        var photoFolderIds = await GetPhotoFolderDescendantIdsAsync(dbContext, rootIds, ct);
        totalRowsDeleted += await DeleteEmptyPhotoFoldersAsync(
            dbContext,
            dbContext.DownloadTaskPhotoFolders.Where(x => photoFolderIds.Contains(x.Id)),
            ct
        );
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicTracks.Where(x =>
                rootIds.Contains(x.Parent!.ParentId)
                && !dbContext.DownloadTaskMusicTrackFiles.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicAlbums.Where(x =>
                rootIds.Contains(x.ParentId) && !dbContext.DownloadTaskMusicTracks.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskMusicArtists.Where(x =>
                rootIds.Contains(x.Id) && !dbContext.DownloadTaskMusicAlbums.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await dbContext
            .DownloadTaskOtherVideos.Where(x =>
                rootIds.Contains(x.Id) && !dbContext.DownloadTaskOtherVideoFiles.Any(y => y.ParentId == x.Id)
            )
            .ExecuteDeleteAsync(ct);

        return totalRowsDeleted;
    }

    public static async Task<HashSet<Guid>> GetAffectedRootDownloadTaskIdsAsync(
        this IReaparrDbContext dbContext,
        IReadOnlyCollection<Guid> downloadTaskIds,
        CancellationToken ct
    )
    {
        // TODO ugly inconsistent method, needs to be cleaned up and refactored to be more consistent with the rest of the codebase
        if (downloadTaskIds.Count == 0)
            return [];

        var movieRootIds = await dbContext
            .DownloadTaskMovie.Where(x => downloadTaskIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(ct);

        var movieFileRootIds = await dbContext
            .DownloadTaskMovieFile.Where(x => downloadTaskIds.Contains(x.Id))
            .Select(x => x.ParentId)
            .ToListAsync(ct);

        var tvShowRootIds = await dbContext
            .DownloadTaskTvShow.Where(x => downloadTaskIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(ct);

        var directSeasonRootIds = await dbContext
            .DownloadTaskTvShowSeason.Where(x => downloadTaskIds.Contains(x.Id))
            .Select(x => x.ParentId)
            .ToListAsync(ct);

        var episodeSeasonIds = await dbContext
            .DownloadTaskTvShowEpisode.Where(x => downloadTaskIds.Contains(x.Id))
            .Select(x => x.ParentId)
            .ToListAsync(ct);

        var episodeFileEpisodeIds = await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => downloadTaskIds.Contains(x.Id))
            .Select(x => x.ParentId)
            .ToListAsync(ct);

        var rootIds = new HashSet<Guid>(
            movieRootIds.Concat(movieFileRootIds).Concat(tvShowRootIds).Concat(directSeasonRootIds)
        );

        var seasonIds = episodeSeasonIds;
        if (episodeFileEpisodeIds.Count > 0)
        {
            var episodeDerivedSeasonIds = await dbContext
                .DownloadTaskTvShowEpisode.Where(x => episodeFileEpisodeIds.Contains(x.Id))
                .Select(x => x.ParentId)
                .ToListAsync(ct);
            seasonIds = seasonIds.Concat(episodeDerivedSeasonIds).Distinct().ToList();
        }

        if (seasonIds.Count > 0)
        {
            var seasonRootIds = await dbContext
                .DownloadTaskTvShowSeason.Where(x => seasonIds.Contains(x.Id))
                .Select(x => x.ParentId)
                .ToListAsync(ct);
            rootIds.UnionWith(seasonRootIds);
        }

        var photoFolders = await dbContext
            .DownloadTaskPhotoFolders.Select(x => new { x.Id, x.ParentId })
            .ToListAsync(ct);
        var photoParentsById = photoFolders.ToDictionary(x => x.Id, x => x.ParentId);
        var photoSelectedFolderIds = downloadTaskIds.Where(photoParentsById.ContainsKey).ToList();
        photoSelectedFolderIds.AddRange(
            await dbContext
                .DownloadTaskPhotoImageFiles.Where(x => downloadTaskIds.Contains(x.Id))
                .Select(x => x.ParentId)
                .ToListAsync(ct)
        );
        foreach (var selectedFolderId in photoSelectedFolderIds.Distinct())
        {
            var currentId = selectedFolderId;
            while (photoParentsById.TryGetValue(currentId, out var parentId) && parentId is { } parent)
                currentId = parent;
            rootIds.Add(currentId);
        }
        rootIds.UnionWith(
            await dbContext
                .DownloadTaskMusicArtists.Where(x =>
                    downloadTaskIds.Contains(x.Id)
                    || x.Children.Any(album =>
                        downloadTaskIds.Contains(album.Id)
                        || album.Children.Any(track =>
                            downloadTaskIds.Contains(track.Id)
                            || track.Children.Any(file => downloadTaskIds.Contains(file.Id))
                        )
                    )
                )
                .Select(x => x.Id)
                .ToListAsync(ct)
        );
        rootIds.UnionWith(
            await dbContext
                .DownloadTaskOtherVideos.Where(x =>
                    downloadTaskIds.Contains(x.Id) || x.Children.Any(file => downloadTaskIds.Contains(file.Id))
                )
                .Select(x => x.Id)
                .ToListAsync(ct)
        );

        return rootIds;
    }

    public static async Task<DownloadTaskLifecycleMetadata?> GetRootDownloadTaskLifecycleMetadataAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey rootKey,
        CancellationToken cancellationToken = default
    )
    {
        return rootKey.Type switch
        {
            DownloadTaskType.Movie => await dbContext
                .DownloadTaskMovie.Where(x => x.Id == rootKey.Id)
                .Select(x => new DownloadTaskLifecycleMetadata
                {
                    CreatedAt = x.CreatedAt,
                    SonarrIntegrationId = x.SonarrIntegrationId,
                    RadarrIntegrationId = x.RadarrIntegrationId,
                })
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.TvShow => await dbContext
                .DownloadTaskTvShow.Where(x => x.Id == rootKey.Id)
                .Select(x => new DownloadTaskLifecycleMetadata
                {
                    CreatedAt = x.CreatedAt,
                    SonarrIntegrationId = x.SonarrIntegrationId,
                    RadarrIntegrationId = x.RadarrIntegrationId,
                })
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.MusicArtist => await dbContext
                .DownloadTaskMusicArtists.Where(x => x.Id == rootKey.Id)
                .Select(x => new DownloadTaskLifecycleMetadata
                {
                    CreatedAt = x.CreatedAt,
                    SonarrIntegrationId = x.SonarrIntegrationId,
                    RadarrIntegrationId = x.RadarrIntegrationId,
                })
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.PhotoFolder => await dbContext
                .DownloadTaskPhotoFolders.Where(x => x.Id == rootKey.Id)
                .Select(x => new DownloadTaskLifecycleMetadata
                {
                    CreatedAt = x.CreatedAt,
                    SonarrIntegrationId = x.SonarrIntegrationId,
                    RadarrIntegrationId = x.RadarrIntegrationId,
                })
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.OtherVideo => await dbContext
                .DownloadTaskOtherVideos.Where(x => x.Id == rootKey.Id)
                .Select(x => new DownloadTaskLifecycleMetadata
                {
                    CreatedAt = x.CreatedAt,
                    SonarrIntegrationId = x.SonarrIntegrationId,
                    RadarrIntegrationId = x.RadarrIntegrationId,
                })
                .FirstOrDefaultAsync(cancellationToken),
            _ => null,
        };
    }

    public static async Task<DownloadTaskKey?> GetRootDownloadTaskKeyAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey key,
        IntegrationIdentity? integration = null,
        CancellationToken cancellationToken = default
    )
    {
        switch (key.Type)
        {
            case DownloadTaskType.Movie:
            case DownloadTaskType.TvShow:
                return key;
            case DownloadTaskType.MovieData:
                return await dbContext
                    .DownloadTaskMovieFile.WhereIntegrationIs(integration)
                    .Where(x => x.Id == key.Id)
                    .Select(x => new DownloadTaskKey
                    {
                        Id = x.ParentId,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        Type = DownloadTaskType.Movie,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            case DownloadTaskType.Season:
                return await dbContext
                    .DownloadTaskTvShowSeason.WhereIntegrationIs(integration)
                    .Where(x => x.Id == key.Id)
                    .Select(x => new DownloadTaskKey
                    {
                        Id = x.ParentId,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        Type = DownloadTaskType.TvShow,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            case DownloadTaskType.Episode:
            {
                var season = await dbContext
                    .DownloadTaskTvShowEpisode.WhereIntegrationIs(integration)
                    .Where(x => x.Id == key.Id)
                    .Select(x => new
                    {
                        x.ParentId,
                        x.PlexServerId,
                        x.PlexLibraryId,
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                if (season is null)
                    return null;

                return await dbContext
                    .DownloadTaskTvShowSeason.WhereIntegrationIs(integration)
                    .Where(x => x.Id == season.ParentId)
                    .Select(x => new DownloadTaskKey
                    {
                        Id = x.ParentId,
                        PlexServerId = season.PlexServerId,
                        PlexLibraryId = season.PlexLibraryId,
                        Type = DownloadTaskType.TvShow,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            }
            case DownloadTaskType.EpisodeData:
            {
                var episode = await dbContext
                    .DownloadTaskTvShowEpisodeFile.WhereIntegrationIs(integration)
                    .Where(x => x.Id == key.Id)
                    .Select(x => new
                    {
                        x.ParentId,
                        x.PlexServerId,
                        x.PlexLibraryId,
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                if (episode is null)
                    return null;

                var season = await dbContext
                    .DownloadTaskTvShowEpisode.Where(x => x.Id == episode.ParentId)
                    .Select(x => x.ParentId)
                    .FirstOrDefaultAsync(cancellationToken);

                if (season == Guid.Empty)
                    return null;

                return await dbContext
                    .DownloadTaskTvShowSeason.WhereIntegrationIs(integration)
                    .Where(x => x.Id == season)
                    .Select(x => new DownloadTaskKey
                    {
                        Id = x.ParentId,
                        PlexServerId = episode.PlexServerId,
                        PlexLibraryId = episode.PlexLibraryId,
                        Type = DownloadTaskType.TvShow,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            }
            case DownloadTaskType.PhotoFolder when integration is null:
                return await GetPhotoFolderRootKeyAsync(dbContext, key, cancellationToken);
            case DownloadTaskType.PhotoImage when integration is null:
            {
                var file = await dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                    .Select(x => new
                    {
                        x.ParentId,
                        x.PlexServerId,
                        x.PlexLibraryId,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
                if (file is null)
                    return null;

                return await GetPhotoFolderRootKeyAsync(
                    dbContext,
                    new DownloadTaskKey
                    {
                        Id = file.ParentId,
                        PlexServerId = file.PlexServerId,
                        PlexLibraryId = file.PlexLibraryId,
                        Type = DownloadTaskType.PhotoFolder,
                    },
                    cancellationToken
                );
            }
            case DownloadTaskType.MusicArtist when integration is null:
            case DownloadTaskType.OtherVideo when integration is null:
                return key;
            case DownloadTaskType.MusicAlbum when integration is null:
                return await dbContext
                    .DownloadTaskMusicAlbums.Where(x => x.Id == key.Id)
                    .ProjectToParentKey()
                    .FirstOrDefaultAsync(cancellationToken);
            case DownloadTaskType.MusicTrack when integration is null:
                return await dbContext
                    .DownloadTaskMusicTracks.Where(x => x.Id == key.Id)
                    .Select(x => new DownloadTaskKey
                    {
                        Id = x.Parent!.ParentId,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        Type = DownloadTaskType.MusicArtist,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            case DownloadTaskType.MusicTrackData when integration is null:
                return await dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                    .Select(x => new DownloadTaskKey
                    {
                        Id = x.Parent!.Parent!.ParentId,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                        Type = DownloadTaskType.MusicArtist,
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            case DownloadTaskType.OtherVideoData when integration is null:
                return await dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                    .ProjectToParentKey()
                    .FirstOrDefaultAsync(cancellationToken);
            default:
                return null;
        }
    }

    private static async Task<int> DeleteEmptyPhotoFoldersAsync(
        IReaparrDbContext dbContext,
        IQueryable<DownloadTaskPhotoFolder> folders,
        CancellationToken cancellationToken
    )
    {
        var emptyFolders = folders.Where(x =>
            !dbContext.DownloadTaskPhotoFolders.IgnoreQueryFilters(new[] { "IsEnabled" }).Any(y => y.ParentId == x.Id)
            && !dbContext
                .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(new[] { "IsEnabled" })
                .Any(y => y.ParentId == x.Id)
        );
        var totalRowsDeleted = 0;
        int rowsDeleted;
        do
        {
            rowsDeleted = await emptyFolders.ExecuteDeleteAsync(cancellationToken);
            totalRowsDeleted += rowsDeleted;
        } while (rowsDeleted > 0);

        return totalRowsDeleted;
    }

    private static async Task<List<DownloadTaskPhotoFolder>> GetPhotoFolderRootsAsync(
        IReaparrDbContext dbContext,
        int plexServerId,
        bool asTracking,
        CancellationToken cancellationToken
    )
    {
        var tracking = asTracking ? QueryTrackingBehavior.TrackAll : QueryTrackingBehavior.NoTracking;
        var folders = await dbContext
            .DownloadTaskPhotoFolders.IgnoreQueryFilters(["IsEnabled"])
            .AsTracking(tracking)
            .Where(x => plexServerId <= 0 || x.PlexServerId == plexServerId)
            .Include(x => x.PlexServer)
            .Include(x => x.PlexLibrary)
            .ToListAsync(cancellationToken);
        if (folders.Count == 0)
            return [];

        var files = await dbContext
            .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
            .AsTracking(tracking)
            .Where(x => plexServerId <= 0 || x.PlexServerId == plexServerId)
            .Include(x => x.PlexServer)
            .Include(x => x.PlexLibrary)
            .ToListAsync(cancellationToken);

        AttachPhotoFolderGraph(folders, files);
        return folders.Where(x => x.ParentId is null).OrderBy(x => x.CreatedAt).ToList();
    }

    private static async Task<DownloadTaskGeneric?> GetPhotoFolderTaskAsync(
        IReaparrDbContext dbContext,
        Guid folderId,
        CancellationToken cancellationToken
    )
    {
        var scope = await dbContext
            .DownloadTaskPhotoFolders.Where(x => x.Id == folderId)
            .Select(x => new { x.PlexServerId, x.PlexLibraryId })
            .FirstOrDefaultAsync(cancellationToken);
        if (scope is null)
            return null;

        var folders = await dbContext
            .DownloadTaskPhotoFolders.IgnoreQueryFilters(["IsEnabled"])
            .Where(x => x.PlexServerId == scope.PlexServerId && x.PlexLibraryId == scope.PlexLibraryId)
            .Include(x => x.PlexServer)
            .Include(x => x.PlexLibrary)
            .ToListAsync(cancellationToken);
        var files = await dbContext
            .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
            .Where(x => x.PlexServerId == scope.PlexServerId && x.PlexLibraryId == scope.PlexLibraryId)
            .Include(x => x.PlexServer)
            .Include(x => x.PlexLibrary)
            .ToListAsync(cancellationToken);

        AttachPhotoFolderGraph(folders, files);
        return folders.FirstOrDefault(x => x.Id == folderId)?.ToGeneric();
    }

    private static void AttachPhotoFolderGraph(
        IReadOnlyCollection<DownloadTaskPhotoFolder> folders,
        IReadOnlyCollection<DownloadTaskPhotoImageFile> files
    )
    {
        var byId = folders.ToDictionary(x => x.Id);
        foreach (var folder in folders)
        {
            folder.Children.Clear();
            folder.Files.Clear();
        }

        foreach (var folder in folders)
        {
            if (folder.ParentId is { } parentId && byId.TryGetValue(parentId, out var parent))
                parent.Children.Add(folder);
        }

        foreach (var file in files)
        {
            if (byId.TryGetValue(file.ParentId, out var parent))
                parent.Files.Add(file);
        }
    }

    private static async Task<DownloadTaskKey?> GetPhotoFolderRootKeyAsync(
        IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken
    )
    {
        var scope = await dbContext
            .DownloadTaskPhotoFolders.Where(x => x.Id == key.Id)
            .Select(x => new { x.PlexServerId, x.PlexLibraryId })
            .FirstOrDefaultAsync(cancellationToken);
        if (scope is null)
            return null;

        var folders = await dbContext
            .DownloadTaskPhotoFolders.Where(x =>
                x.PlexServerId == scope.PlexServerId && x.PlexLibraryId == scope.PlexLibraryId
            )
            .Select(x => new { x.Id, x.ParentId })
            .ToListAsync(cancellationToken);
        var parentById = folders.ToDictionary(x => x.Id, x => x.ParentId);
        if (!parentById.ContainsKey(key.Id))
            return null;

        var rootId = key.Id;
        while (parentById.TryGetValue(rootId, out var parentId) && parentId is { } parent)
            rootId = parent;

        return new DownloadTaskKey
        {
            Id = rootId,
            PlexServerId = scope.PlexServerId,
            PlexLibraryId = scope.PlexLibraryId,
            Type = DownloadTaskType.PhotoFolder,
        };
    }

    private static async Task<HashSet<Guid>> GetPhotoFolderDescendantIdsAsync(
        IReaparrDbContext dbContext,
        IReadOnlyCollection<Guid> rootIds,
        CancellationToken cancellationToken
    )
    {
        if (rootIds.Count == 0)
            return [];

        var folders = await dbContext
            .DownloadTaskPhotoFolders.Select(x => new { x.Id, x.ParentId })
            .ToListAsync(cancellationToken);
        var childrenByParent = folders
            .Where(x => x.ParentId.HasValue)
            .GroupBy(x => x.ParentId!.Value)
            .ToDictionary(x => x.Key, x => x.Select(y => y.Id).ToList());
        var result = new HashSet<Guid>();
        var pending = new Stack<Guid>(rootIds);
        while (pending.TryPop(out var currentId))
        {
            if (!result.Add(currentId) || !childrenByParent.TryGetValue(currentId, out var children))
                continue;

            foreach (var childId in children)
                pending.Push(childId);
        }

        return result;
    }
}
