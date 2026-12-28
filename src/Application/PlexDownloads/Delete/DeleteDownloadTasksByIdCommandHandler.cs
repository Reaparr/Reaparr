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

        if (result.Value.Removed.Count > 0)
            await _downloadTaskUpdateDispatcher.OnTasksDeletedAsync(result.Value.Removed, result.Value.Parents, ct);
        return Result.Ok();
    }

    // Both callers resolve their selection inside the same write transaction as the deletion.
    internal static async Task<(List<DownloadTaskKey> Removed, List<DownloadTaskKey> Parents)> DeleteSelectedAsync(
        IReaparrDbContext db,
        List<DownloadTaskKey> keys,
        IReadOnlySet<Guid>? pruneOnly,
        CancellationToken ct
    )
    {
        if (keys.Count == 0)
            return ([], []);

        var affectedRootIds = await db.GetAffectedRootDownloadTaskIdsAsync(keys.Select(k => k.Id).ToList(), ct);
        var orphanParentCandidates = await GetOrphanParentCandidatesAsync(db, affectedRootIds, ct);

        // Group by type so each delete targets its own task table.
        var direct = pruneOnly is null ? keys : keys.FindAll(x => !pruneOnly.Contains(x.Id));
        var byType = direct.ToLookup(k => k.Type, k => k.Id);
        var affectedParents = new HashSet<Guid>();
        await CaptureFileParentsAsync(db.DownloadTaskMovieFile, DownloadTaskType.MovieData);
        await CaptureFileParentsAsync(db.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData);
        await CaptureFileParentsAsync(db.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset);
        await CaptureFileParentsAsync(db.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData);
        await CaptureFileParentsAsync(db.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData);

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

        var orphanDeletedParentKeys = await GetDeletedParentKeysAsync(db, orphanParentCandidates.Keys, ct);
        // A pruned episode, track or folder can leave its own parent behind. Start at the
        // surviving boundary, not at every sibling under the affected roots.
        foreach (var removed in orphanDeletedParentKeys)
        {
            if (orphanParentCandidates.Remove(removed, out var parentId) && parentId.HasValue)
                affectedParents.Add(parentId.Value);
        }
        // Totals can change even if the aggregate status stays the same.
        var survivingParents = orphanParentCandidates.Keys.Where(x => affectedParents.Contains(x.Id)).ToList();
        foreach (var parent in survivingParents)
            await db.DetermineDownloadStatus(parent, ct);

        return (direct.Union(orphanDeletedParentKeys).ToList(), survivingParents);

        async Task CaptureFileParentsAsync<T>(IQueryable<T> files, DownloadTaskType type)
            where T : DownloadTaskFileBase
        {
            if (!byType.Contains(type))
                return;

            var ids = byType[type].ToArray();
            affectedParents.UnionWith(
                await files
                    .Where(x => EF.Parameter(ids).Contains(x.Id))
                    .Select(x => EF.Property<Guid>(x, "ParentId"))
                    .Distinct()
                    .ToListAsync(ct)
            );
        }

        Task DeleteAsync<T>(IQueryable<T> tasks, DownloadTaskType type)
            where T : DownloadTaskBase =>
            db.BulkDeleteByIdsAsync(byType[type], (_, ids) => tasks.Where(x => ids.Contains(x.Id)), ct);
    }

    private static async Task<Dictionary<DownloadTaskKey, Guid?>> GetOrphanParentCandidatesAsync(
        IReaparrDbContext db,
        IReadOnlyCollection<Guid> rootIds,
        CancellationToken ct
    )
    {
        if (rootIds.Count == 0)
            return [];

        var candidates = new Dictionary<DownloadTaskKey, Guid?>();
        await AddCandidatesAsync(db.DownloadTaskMovie.Where(x => rootIds.Contains(x.Id)));
        await AddCandidatesAsync(db.DownloadTaskTvShow.Where(x => rootIds.Contains(x.Id)));
        await AddCandidatesAsync(db.DownloadTaskTvShowSeason.Where(x => rootIds.Contains(x.ParentId)), hasParent: true);
        await AddCandidatesAsync(
            db.DownloadTaskTvShowEpisode.Where(x => rootIds.Contains(x.Parent!.ParentId)),
            hasParent: true
        );
        var photoFolderIds = await db.GetPhotoFolderDescendantIdsAsync(rootIds, ct);
        await AddCandidatesAsync(
            db.DownloadTaskPhotoFolders.Where(x => photoFolderIds.Contains(x.Id)),
            hasParent: true
        );
        await AddCandidatesAsync(db.DownloadTaskMusicArtists.Where(x => rootIds.Contains(x.Id)));
        await AddCandidatesAsync(db.DownloadTaskMusicAlbums.Where(x => rootIds.Contains(x.ParentId)), hasParent: true);
        await AddCandidatesAsync(
            db.DownloadTaskMusicTracks.Where(x => rootIds.Contains(x.Parent!.ParentId)),
            hasParent: true
        );
        await AddCandidatesAsync(db.DownloadTaskOtherVideos.Where(x => rootIds.Contains(x.Id)));

        return candidates;

        async Task AddCandidatesAsync<T>(IQueryable<T> query, bool hasParent = false)
            where T : DownloadTaskParentBase
        {
            var rows = await query
                .Select(x => new
                {
                    Key = new DownloadTaskKey
                    {
                        Id = x.Id,
                        Type = x.DownloadTaskType,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                    },
                    ParentId = hasParent ? EF.Property<Guid?>(x, "ParentId") : null,
                })
                .ToListAsync(ct);
            foreach (var row in rows)
                candidates.Add(row.Key, row.ParentId);
        }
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
