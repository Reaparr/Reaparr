namespace Reaparr.Application;

/// <summary>
/// Reset download tasks left in active download, move, or restart states from a previous run before the scheduler starts.
/// </summary>
public record RecoverInterruptedDownloadsCommand : ICommand<Result>;

public class RecoverInterruptedDownloadsCommandValidator : AbstractValidator<RecoverInterruptedDownloadsCommand>
{
    public RecoverInterruptedDownloadsCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class RecoverInterruptedDownloadsCommandHandler : ICommandHandler<RecoverInterruptedDownloadsCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;

    public RecoverInterruptedDownloadsCommandHandler(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher
    )
    {
        _log = log.ForContext<RecoverInterruptedDownloadsCommandHandler>();
        _dbContextFactory = dbContextFactory;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
    }

    public async Task<Result> ExecuteAsync(
        RecoverInterruptedDownloadsCommand command,
        CancellationToken cancellationToken
    )
    {
        using var dbContext = await _dbContextFactory.CreateAsync();

        DownloadStatus[] interrupted =
        [
            DownloadStatus.Downloading,
            DownloadStatus.Moving,
            DownloadStatus.MoveFinished,
            DownloadStatus.Restarting,
        ];
        // A crash can leave a committed automatic pause with live rates. Do not replay the transition.
        await ClearPausedRatesAsync(dbContext.DownloadTaskMovieFile);
        await ClearPausedRatesAsync(dbContext.DownloadTaskTvShowEpisodeFile);
        await ClearPausedRatesAsync(dbContext.DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"]));
        await ClearPausedRatesAsync(dbContext.DownloadTaskMusicTrackFiles);
        await ClearPausedRatesAsync(dbContext.DownloadTaskOtherVideoFiles);
        var fileTasks = await dbContext.GetDownloadTaskFilesByStatusAsync(interrupted, cancellationToken);

        var attempted = new List<DownloadTaskKey>(fileTasks.Count);
        foreach (var zombie in fileTasks)
        {
            var resetStatus = zombie.DownloadStatus switch
            {
                DownloadStatus.Moving => DownloadStatus.AutoMovePaused,
                DownloadStatus.MoveFinished => DownloadStatus.Completed,
                // An interrupted restart may not have finished refreshing source metadata; require an explicit restart.
                DownloadStatus.Restarting => DownloadStatus.Stopped,
                _ => DownloadStatus.AutoPaused,
            };
            _log.Here()
                .Warning(
                    "Recovering interrupted download task {DownloadTaskId} ({FullTitle}) on PlexServer {PlexServerId} — was left in {DownloadStatus} across a restart, resetting to {ResetStatus}",
                    zombie.Id,
                    zombie.FullTitle,
                    zombie.PlexServerId,
                    zombie.DownloadStatus,
                    resetStatus
                );
            var key = zombie.ToKey();
            // Only non-pause transitions need explicit rate cleanup.
            if (
                resetStatus is DownloadStatus.Completed or DownloadStatus.Stopped
                && (zombie.DownloadSpeed != 0 || zombie.FileTransferSpeed != 0 || zombie.TimeRemaining != 0)
            )
                await dbContext.ClearDownloadSpeed(key, cancellationToken);

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(key, resetStatus, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(RecoverInterruptedDownloadsCommand));

            attempted.Add(key);
        }

        // Status dispatch logs failures internally. Only count resets that actually left the interrupted state.
        var stillInterrupted = await dbContext.GetDownloadTaskKeysByStatusAsync(
            attempted,
            interrupted,
            cancellationToken
        );
        if (stillInterrupted.Count > 0)
            return Result.Fail($"Failed to recover {stillInterrupted.Count} interrupted download task(s)").LogError();

        // A crash can commit the final file status before its ancestors are updated.
        var parents = await Interrupted(dbContext.DownloadTaskTvShowEpisode, DownloadTaskType.Episode)
            .Concat(Interrupted(dbContext.DownloadTaskTvShowSeason, DownloadTaskType.Season))
            .Concat(Interrupted(dbContext.DownloadTaskTvShow, DownloadTaskType.TvShow))
            .Concat(Interrupted(dbContext.DownloadTaskMusicTracks, DownloadTaskType.MusicTrack))
            .Concat(Interrupted(dbContext.DownloadTaskMusicAlbums, DownloadTaskType.MusicAlbum))
            .Concat(Interrupted(dbContext.DownloadTaskMusicArtists, DownloadTaskType.MusicArtist))
            .Concat(Interrupted(dbContext.DownloadTaskPhotoFolders, DownloadTaskType.PhotoFolder))
            .Concat(Interrupted(dbContext.DownloadTaskMovie, DownloadTaskType.Movie))
            .Concat(Interrupted(dbContext.DownloadTaskOtherVideos, DownloadTaskType.OtherVideo))
            .ToListAsync(cancellationToken);
        foreach (var parent in parents)
            await dbContext.DetermineDownloadStatus(parent, cancellationToken);

        if (attempted.Count == 0)
            return Result.Ok();

        _log.Here()
            .Information(
                "Recovered {Count} interrupted active download or move task(s) from a previous run",
                attempted.Count
            );

        return Result.Ok();

        Task<int> ClearPausedRatesAsync<T>(IQueryable<T> files)
            where T : DownloadTaskFileBase =>
            files
                .Where(x =>
                    x.DownloadStatus == DownloadStatus.AutoPaused || x.DownloadStatus == DownloadStatus.AutoMovePaused
                )
                .Where(x => x.DownloadSpeed != 0 || x.FileTransferSpeed != 0 || x.TimeRemaining != 0)
                .ExecuteUpdateAsync(
                    setters =>
                        setters
                            .SetProperty(x => x.DownloadSpeed, 0L)
                            .SetProperty(x => x.FileTransferSpeed, 0L)
                            .SetProperty(x => x.TimeRemaining, 0),
                    cancellationToken
                );

        IQueryable<DownloadTaskKey> Interrupted<T>(IQueryable<T> tasks, DownloadTaskType type)
            where T : DownloadTaskParentBase =>
            tasks
                .Where(x => interrupted.Contains(x.DownloadStatus))
                .Select(x => new DownloadTaskKey
                {
                    Id = x.Id,
                    PlexServerId = x.PlexServerId,
                    PlexLibraryId = x.PlexLibraryId,
                    Type = type,
                });
    }
}
