namespace Reaparr.Application;

public class DeleteDownloadTasksByKeyCommandValidator : AbstractValidator<DeleteDownloadTasksByKeyCommand>
{
    public DeleteDownloadTasksByKeyCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Keys).NotEmpty();
    }
}

public class DeleteDownloadTasksByKeyCommandHandler : ICommandHandler<DeleteDownloadTasksByKeyCommand, Result>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;

    public DeleteDownloadTasksByKeyCommandHandler(
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher
    )
    {
        _dbContext = dbContext;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
    }

    public async Task<Result> ExecuteAsync(DeleteDownloadTasksByKeyCommand command, CancellationToken ct)
    {
        var result = await _dbContext.ExecuteTransactionAsync(
            async (db, token) =>
            {
                var requested = command.Keys.ToHashSet();
                var keys = await db.GetDownloadTaskKeysAsync(command.Keys.Select(x => x.Id).ToList(), token);
                keys.RemoveAll(x => !requested.Contains(x));
                return await DeleteSelectedAsync(db, keys, command.PruneOnlyParentIds, token);
            },
            ct
        );
        if (result.IsCancelledOrFailed)
            return result.ToResult().LogIfFailed();

        if (result.Value.Count > 0)
            await _downloadTaskUpdateDispatcher.OnTasksDeletedAsync(result.Value, ct);
        return Result.Ok();
    }

    // Both callers resolve their selection inside the same write transaction as the deletion.
    internal static async Task<List<DownloadTaskKey>> DeleteSelectedAsync(
        IReaparrDbContext db,
        List<DownloadTaskKey> keys,
        IReadOnlySet<Guid>? pruneOnly,
        CancellationToken ct
    )
    {
        if (keys.Count == 0)
            return [];

        var affectedRootIds = await db.GetAffectedRootDownloadTaskIdsAsync(keys.Select(k => k.Id).ToList(), ct);
        var orphanParentCandidates = await GetOrphanParentCandidatesAsync(db, affectedRootIds, ct);

        // Group by type so each delete targets its own task table.
        var direct = pruneOnly is null ? keys : keys.FindAll(x => !pruneOnly.Contains(x.Id));
        var byType = direct.ToLookup(k => k.Type, k => k.Id);

        await DeleteAsync(db.DownloadTaskMovie, DownloadTaskType.Movie);
        await DeleteAsync(db.DownloadTaskMovieFile, DownloadTaskType.MovieData);
        await DeleteAsync(db.DownloadTaskTvShow, DownloadTaskType.TvShow);
        await DeleteAsync(db.DownloadTaskTvShowSeason, DownloadTaskType.Season);
        await DeleteAsync(db.DownloadTaskTvShowEpisode, DownloadTaskType.Episode);
        await DeleteAsync(db.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData);
        await DeleteAsync(db.DownloadTaskPhotoFolders, DownloadTaskType.PhotoFolder);
        await DeleteAsync(db.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset);
        await DeleteAsync(db.DownloadTaskMusicArtists, DownloadTaskType.MusicArtist);
        await DeleteAsync(db.DownloadTaskMusicAlbums, DownloadTaskType.MusicAlbum);
        await DeleteAsync(db.DownloadTaskMusicTracks, DownloadTaskType.MusicTrack);
        await DeleteAsync(db.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData);
        await DeleteAsync(db.DownloadTaskOtherVideos, DownloadTaskType.OtherVideo);
        await DeleteAsync(db.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData);

        // Exclude roots that were already directly deleted above — orphan cleanup only
        // applies to roots whose children were removed, not roots deleted explicitly.
        var directlyDeletedRootIds = new HashSet<Guid>(
            byType[DownloadTaskType.Movie]
                .Concat(byType[DownloadTaskType.TvShow])
                .Concat(byType[DownloadTaskType.MusicArtist])
                .Concat(byType[DownloadTaskType.PhotoFolder])
                .Concat(byType[DownloadTaskType.OtherVideo])
        );
        var orphanRootIds = affectedRootIds.Where(id => !directlyDeletedRootIds.Contains(id)).ToList();
        await db.DeleteOrphanedParentTasksByRootIdsAsync(orphanRootIds, ct);

        var orphanDeletedParentKeys = await GetDeletedParentKeysAsync(db, orphanParentCandidates, ct);

        return direct.Union(orphanDeletedParentKeys).ToList();

        Task DeleteAsync<T>(IQueryable<T> tasks, DownloadTaskType type)
            where T : DownloadTaskBase =>
            db.BulkDeleteByIdsAsync(byType[type], (_, ids) => tasks.Where(x => ids.Contains(x.Id)), ct);
    }

    private static async Task<List<DownloadTaskKey>> GetOrphanParentCandidatesAsync(
        IReaparrDbContext db,
        IReadOnlyCollection<Guid> rootIds,
        CancellationToken ct
    )
    {
        if (rootIds.Count == 0)
            return [];

        var candidates = new List<DownloadTaskKey>();
        await AddCandidatesAsync(db.DownloadTaskMovie.Where(x => rootIds.Contains(x.Id)).ProjectToKey());
        await AddCandidatesAsync(db.DownloadTaskTvShow.Where(x => rootIds.Contains(x.Id)).ProjectToKey());
        await AddCandidatesAsync(db.DownloadTaskTvShowSeason.Where(x => rootIds.Contains(x.ParentId)).ProjectToKey());
        await AddCandidatesAsync(
            db.DownloadTaskTvShowEpisode.Where(x => rootIds.Contains(x.Parent!.ParentId)).ProjectToKey()
        );
        var photoFolderIds = await db.GetPhotoFolderDescendantIdsAsync(rootIds, ct);
        await AddCandidatesAsync(db.DownloadTaskPhotoFolders.Where(x => photoFolderIds.Contains(x.Id)).ProjectToKey());
        await AddCandidatesAsync(db.DownloadTaskMusicArtists.Where(x => rootIds.Contains(x.Id)).ProjectToKey());
        await AddCandidatesAsync(db.DownloadTaskMusicAlbums.Where(x => rootIds.Contains(x.ParentId)).ProjectToKey());
        await AddCandidatesAsync(
            db.DownloadTaskMusicTracks.Where(x => rootIds.Contains(x.Parent!.ParentId)).ProjectToKey()
        );
        await AddCandidatesAsync(db.DownloadTaskOtherVideos.Where(x => rootIds.Contains(x.Id)).ProjectToKey());

        return candidates.DistinctBy(x => (x.Id, x.Type, x.PlexServerId, x.PlexLibraryId)).ToList();

        async Task AddCandidatesAsync(IQueryable<DownloadTaskKey> query) =>
            candidates.AddRange(await query.ToListAsync(ct));
    }

    private static async Task<List<DownloadTaskKey>> GetDeletedParentKeysAsync(
        IReaparrDbContext db,
        IReadOnlyCollection<DownloadTaskKey> candidates,
        CancellationToken ct
    )
    {
        if (candidates.Count == 0)
            return [];

        var idsByType = candidates.GroupBy(x => x.Type).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

        var existing = new HashSet<Guid>();

        await AddExistingAsync(db.DownloadTaskMovie, DownloadTaskType.Movie);
        await AddExistingAsync(db.DownloadTaskTvShow, DownloadTaskType.TvShow);
        await AddExistingAsync(db.DownloadTaskTvShowSeason, DownloadTaskType.Season);
        await AddExistingAsync(db.DownloadTaskTvShowEpisode, DownloadTaskType.Episode);
        await AddExistingAsync(db.DownloadTaskPhotoFolders, DownloadTaskType.PhotoFolder);
        await AddExistingAsync(db.DownloadTaskMusicArtists, DownloadTaskType.MusicArtist);
        await AddExistingAsync(db.DownloadTaskMusicAlbums, DownloadTaskType.MusicAlbum);
        await AddExistingAsync(db.DownloadTaskMusicTracks, DownloadTaskType.MusicTrack);
        await AddExistingAsync(db.DownloadTaskOtherVideos, DownloadTaskType.OtherVideo);

        return candidates.Where(x => !existing.Contains(x.Id)).ToList();

        async Task AddExistingAsync<T>(IQueryable<T> tasks, DownloadTaskType type)
            where T : DownloadTaskBase
        {
            if (!idsByType.TryGetValue(type, out var ids) || ids.Count == 0)
                return;

            existing.UnionWith(await tasks.Where(x => ids.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct));
        }
    }
}
