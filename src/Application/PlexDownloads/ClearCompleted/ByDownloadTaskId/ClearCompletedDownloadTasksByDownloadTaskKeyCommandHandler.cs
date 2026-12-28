namespace Reaparr.Application;

public class ClearCompletedDownloadTasksByDownloadTaskKeyCommandValidator
    : Validator<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>
{
    public ClearCompletedDownloadTasksByDownloadTaskKeyCommandValidator()
    {
        RuleFor(x => x.DownloadTaskKeys).NotEmpty();
    }
}

public class ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler
    : ICommandHandler<ClearCompletedDownloadTasksByDownloadTaskKeyCommand, Result<int>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadTaskUpdateDispatcher _dispatcher;

    public ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher dispatcher
    )
    {
        _dbContext = dbContext;
        _dispatcher = dispatcher;
    }

    public async Task<Result<int>> ExecuteAsync(
        ClearCompletedDownloadTasksByDownloadTaskKeyCommand request,
        CancellationToken ct
    )
    {
        var result = await _dbContext.ExecuteTransactionAsync(
            (db, token) => ClearAsync(db, request.DownloadTaskKeys, token),
            ct
        );
        if (result.IsCancelledOrFailed)
            return result.ToResult<int>().LogIfFailed();
        if (result.Value.Notifications.Count > 0)
            await _dispatcher.OnTasksDeletedAsync(result.Value.Notifications, result.Value.Parents, ct);
        return Result.Ok(result.Value.Count);
    }

    private static async Task<(
        int Count,
        List<DownloadTaskKey> Notifications,
        List<DownloadTaskKey> Parents
    )> ClearAsync(IReaparrDbContext db, List<DownloadTaskKey> requested, CancellationToken ct)
    {
        var keys = await db.GetDownloadTaskKeysByStatusAsync(requested, [DownloadStatus.Completed], ct);
        var selection = requested.ToHashSet();
        keys.RemoveAll(x => !selection.Contains(x));
        if (keys.Count == 0)
            return (0, [], []);

        var serverIds = keys.Select(x => x.PlexServerId).Distinct().ToArray();
        var visibleServers = await db
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => serverIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToHashSetAsync(ct);
        keys.RemoveAll(x => !visibleServers.Contains(x.PlexServerId));
        if (keys.Count == 0)
            return (0, [], []);

        // A completed parent can have new, active children. Expand only the selected branches and
        // delete completed files, never a parent by cascade. Empty ancestors are pruned afterwards.
        var selected = keys.ToHashSet();
        var byType = keys.ToLookup(x => x.Type, x => x.Id);
        var parents = new Dictionary<Guid, Guid>();
        var pruneOnly = keys.Where(x => !x.Type.IsDownloadable()).Select(x => x.Id).ToHashSet();
        await AddFilesAsync(db.DownloadTaskMovieFile, DownloadTaskType.MovieData, byType[DownloadTaskType.Movie]);
        await AddFilesAsync(
            db.DownloadTaskOtherVideoFiles,
            DownloadTaskType.OtherVideoData,
            byType[DownloadTaskType.OtherVideo]
        );
        var seasons = await AddParentsAsync(db.DownloadTaskTvShowSeason, byType[DownloadTaskType.TvShow]);
        var episodes = await AddParentsAsync(
            db.DownloadTaskTvShowEpisode,
            seasons.Concat(byType[DownloadTaskType.Season])
        );
        await AddFilesAsync(
            db.DownloadTaskTvShowEpisodeFile,
            DownloadTaskType.EpisodeData,
            episodes.Concat(byType[DownloadTaskType.Episode])
        );
        var albums = await AddParentsAsync(db.DownloadTaskMusicAlbums, byType[DownloadTaskType.MusicArtist]);
        var tracks = await AddParentsAsync(
            db.DownloadTaskMusicTracks,
            albums.Concat(byType[DownloadTaskType.MusicAlbum])
        );
        await AddFilesAsync(
            db.DownloadTaskMusicTrackFiles,
            DownloadTaskType.MusicTrackData,
            tracks.Concat(byType[DownloadTaskType.MusicTrack])
        );
        var folders = byType[DownloadTaskType.PhotoFolder].ToHashSet();
        var level = folders.ToList();
        while (level.Count > 0)
        {
            level = await AddParentsAsync(db.DownloadTaskPhotoFolders, level);
            level.RemoveAll(id => !folders.Add(id));
        }
        await AddFilesAsync(db.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset, folders);

        var (removed, survivingParents) = await DeleteDownloadTasksByKeyCommandHandler.DeleteSelectedAsync(
            db,
            keys,
            pruneOnly,
            ct
        );
        selected.IntersectWith(removed);
        // The client drops a whole branch when its selected root disappears.
        var clearedIds = selected.Select(x => x.Id).ToHashSet();
        removed.RemoveAll(key =>
        {
            if (selected.Contains(key))
                return false;
            var id = key.Id;
            while (parents.TryGetValue(id, out id))
                if (clearedIds.Contains(id))
                    return true;
            return false;
        });
        return (selected.Count, removed, survivingParents);

        async Task<List<Guid>> AddParentsAsync<T>(IQueryable<T> tasks, IEnumerable<Guid> parentIds)
            where T : DownloadTaskParentBase
        {
            var ids = parentIds.Distinct().ToArray();
            if (ids.Length == 0)
                return [];
            var rows = await tasks
                .Where(x => ids.Contains(EF.Property<Guid>(x, "ParentId")))
                .Select(x => new { x.Id, ParentId = EF.Property<Guid>(x, "ParentId") })
                .ToListAsync(ct);
            foreach (var row in rows)
                parents[row.Id] = row.ParentId;
            return rows.ConvertAll(x => x.Id);
        }

        async Task AddFilesAsync<T>(IQueryable<T> files, DownloadTaskType type, IEnumerable<Guid> parentIds)
            where T : DownloadTaskFileBase
        {
            var ids = parentIds.Distinct().ToArray();
            if (ids.Length == 0)
                return;
            var rows = await files
                .Where(x =>
                    x.DownloadStatus == DownloadStatus.Completed && ids.Contains(EF.Property<Guid>(x, "ParentId"))
                )
                .Select(x => new
                {
                    ParentId = EF.Property<Guid>(x, "ParentId"),
                    Key = new DownloadTaskKey
                    {
                        Id = x.Id,
                        Type = type,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                    },
                })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                parents[row.Key.Id] = row.ParentId;
                if (!selected.Contains(row.Key))
                    keys.Add(row.Key);
            }
        }
    }
}
