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
    private readonly ICommandExecutor _commandExecutor;
    private readonly IDownloadTaskUpdateDispatcher _dispatcher;

    public ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher dispatcher
    )
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _dispatcher = dispatcher;
    }

    public async Task<Result<int>> ExecuteAsync(
        ClearCompletedDownloadTasksByDownloadTaskKeyCommand request,
        CancellationToken ct
    )
    {
        var completedKeys = await _dbContext.GetDownloadTaskKeysByStatusAsync(
            request.DownloadTaskKeys,
            [DownloadStatus.Completed],
            ct
        );

        if (completedKeys.Count == 0)
            return Result.Ok(0);

        var tvKeys = completedKeys.FindAll(x =>
            x.Type
                is DownloadTaskType.TvShow
                    or DownloadTaskType.Season
                    or DownloadTaskType.Episode
                    or DownloadTaskType.EpisodeData
        );
        var cleared = 0;
        if (tvKeys.Count > 0)
        {
            var result = await _dbContext.ExecuteTransactionAsync((db, token) => ClearTvAsync(db, tvKeys, token), ct);
            if (result.IsCancelledOrFailed)
                return result.ToResult<int>().LogIfFailed();
            foreach (var key in result.Value.Notifications)
                await _dispatcher.OnStatusChangedAsync(key, DownloadStatus.Deleted, ct);
            cleared = result.Value.Count;
            completedKeys.RemoveAll(x =>
                x.Type
                    is DownloadTaskType.TvShow
                        or DownloadTaskType.Season
                        or DownloadTaskType.Episode
                        or DownloadTaskType.EpisodeData
            );
        }
        if (completedKeys.Count == 0)
            return Result.Ok(cleared);
        var deleteResult = await _commandExecutor.Send(new DeleteDownloadTasksByKeyCommand(completedKeys), ct);

        return deleteResult.IsFailed ? deleteResult.LogIfFailed() : Result.Ok(cleared + completedKeys.Count);
    }

    private static async Task<(int Count, List<DownloadTaskKey> Notifications)> ClearTvAsync(
        IReaparrDbContext db,
        List<DownloadTaskKey> requested,
        CancellationToken ct
    )
    {
        // Recheck the selection under the write lock; a new version can arrive after the initial lookup.
        var keys = await db.GetDownloadTaskKeysByStatusAsync(requested, [DownloadStatus.Completed], ct);
        var byType = keys.ToLookup(x => x.Type, x => x.Id);
        var shows = byType[DownloadTaskType.TvShow].ToArray();
        var seasons = byType[DownloadTaskType.Season].ToArray();
        var episodes = byType[DownloadTaskType.Episode].ToArray();
        var files = byType[DownloadTaskType.EpisodeData].ToArray();
        var rootIds = await db.GetAffectedRootDownloadTaskIdsAsync(keys.Select(x => x.Id).ToArray(), ct);
        var leaves = await db
            .DownloadTaskTvShowEpisodeFile.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && (
                    files.Contains(x.Id)
                    || (episodes.Contains(x.ParentId) && x.PlexServerId == x.Parent!.PlexServerId)
                    || (seasons.Contains(x.Parent!.ParentId) && x.PlexServerId == x.Parent.Parent!.PlexServerId)
                    || (
                        shows.Contains(x.Parent!.Parent!.ParentId)
                        && x.PlexServerId == x.Parent.Parent.Parent!.PlexServerId
                    )
                )
            )
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
                x.ParentId,
            })
            .ToListAsync(ct);
        var removed = leaves
            .Select(x => new DownloadTaskKey
            {
                Id = x.Id,
                Type = DownloadTaskType.EpisodeData,
                PlexServerId = x.PlexServerId,
                PlexLibraryId = x.PlexLibraryId,
            })
            .ToHashSet();
        await db.BulkDeleteByIdsAsync(
            leaves.Select(x => x.Id),
            (ctx, ids) => ctx.DownloadTaskTvShowEpisodeFile.Where(x => ids.Contains(x.Id)),
            ct
        );
        var emptyEpisodes = await db
            .DownloadTaskTvShowEpisode.Where(x => !x.Children.Any() && rootIds.Contains(x.Parent!.ParentId))
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(ct);
        removed.UnionWith(
            emptyEpisodes.Select(x => new DownloadTaskKey
            {
                Id = x.Id,
                Type = DownloadTaskType.Episode,
                PlexServerId = x.PlexServerId,
                PlexLibraryId = x.PlexLibraryId,
            })
        );
        await db.BulkDeleteByIdsAsync(
            emptyEpisodes.Select(x => x.Id),
            (ctx, ids) => ctx.DownloadTaskTvShowEpisode.Where(x => ids.Contains(x.Id) && !x.Children.Any()),
            ct
        );
        var emptySeasons = await db
            .DownloadTaskTvShowSeason.Where(x => !x.Children.Any() && rootIds.Contains(x.ParentId))
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(ct);
        removed.UnionWith(
            emptySeasons.Select(x => new DownloadTaskKey
            {
                Id = x.Id,
                Type = DownloadTaskType.Season,
                PlexServerId = x.PlexServerId,
                PlexLibraryId = x.PlexLibraryId,
            })
        );
        await db.BulkDeleteByIdsAsync(
            emptySeasons.Select(x => x.Id),
            (ctx, ids) => ctx.DownloadTaskTvShowSeason.Where(x => ids.Contains(x.Id) && !x.Children.Any()),
            ct
        );
        var emptyShows = await db
            .DownloadTaskTvShow.Where(x => rootIds.Contains(x.Id) && !x.Children.Any())
            .ProjectToKey()
            .ToListAsync(ct);
        removed.UnionWith(emptyShows);
        await db.BulkDeleteByIdsAsync(
            emptyShows.Select(x => x.Id),
            (ctx, ids) => ctx.DownloadTaskTvShow.Where(x => ids.Contains(x.Id) && !x.Children.Any()),
            ct
        );
        // A selected parent deletion already removes its entire subtree from the client.
        var selected = keys.Where(removed.Contains).Select(x => x.Id).ToHashSet();
        var hidden = new HashSet<Guid>();
        foreach (var season in emptySeasons)
            if (selected.Contains(season.ParentId))
                hidden.Add(season.Id);
        foreach (var episode in emptyEpisodes)
            if (selected.Contains(episode.ParentId) || hidden.Contains(episode.ParentId))
                hidden.Add(episode.Id);
        foreach (var leaf in leaves)
            if (selected.Contains(leaf.ParentId) || hidden.Contains(leaf.ParentId))
                hidden.Add(leaf.Id);
        return (selected.Count, removed.Where(x => !hidden.Contains(x.Id) || selected.Contains(x.Id)).ToList());
    }
}
