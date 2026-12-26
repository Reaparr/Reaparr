using Microsoft.Extensions.Hosting;

namespace Reaparr.Application;

public class MoveDownloadFileJobQueue : IMoveDownloadFileQueue
{
    private static readonly DownloadStatus[] _readyStatuses =
    [
        DownloadStatus.DownloadFinished,
        DownloadStatus.AutoMovePaused,
    ];
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IMoveDownloadFileScheduler _moveDownloadFileScheduler;
    private readonly IHostApplicationLifetime _appLifetime;

    public MoveDownloadFileJobQueue(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IMoveDownloadFileScheduler moveDownloadFileScheduler,
        IHostApplicationLifetime appLifetime
    )
    {
        _log = log.ForContext<MoveDownloadFileJobQueue>();
        _dbContextFactory = dbContextFactory;
        _moveDownloadFileScheduler = moveDownloadFileScheduler;
        _appLifetime = appLifetime;
    }

    /// <inheritdoc/>
    public Task<Result> CheckMoveDownloadFileJobQueue() => CheckMoveDownloadFileJobQueue(CancellationToken.None);

    /// <inheritdoc/>
    public async Task<Result> CheckMoveDownloadFileJobQueue(CancellationToken cancellationToken)
    {
        if (_appLifetime.ApplicationStopping.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(CheckMoveDownloadFileJobQueue));

        // Create a new DbContext for this operation to avoid threading issues
        using var dbContext = await _dbContextFactory.CreateAsync();

        // Find the oldest ready-to-move task.
        var movieCandidates = dbContext
            .DownloadTaskMovieFile.Where(x => _readyStatuses.Contains(x.DownloadStatus))
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
                Type = DownloadTaskType.MovieData,
                x.CreatedAt,
            });

        var episodeCandidates = dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => _readyStatuses.Contains(x.DownloadStatus))
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
                Type = DownloadTaskType.EpisodeData,
                x.CreatedAt,
            });

        var photoCandidates = dbContext
            .DownloadTaskPhotoImageFiles.Where(x => _readyStatuses.Contains(x.DownloadStatus))
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
                Type = DownloadTaskType.PhotoAsset,
                x.CreatedAt,
            });

        var musicCandidates = dbContext
            .DownloadTaskMusicTrackFiles.Where(x => _readyStatuses.Contains(x.DownloadStatus))
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
                Type = DownloadTaskType.MusicTrackData,
                x.CreatedAt,
            });

        var otherVideoCandidates = dbContext
            .DownloadTaskOtherVideoFiles.Where(x => _readyStatuses.Contains(x.DownloadStatus))
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
                Type = DownloadTaskType.OtherVideoData,
                x.CreatedAt,
            });
        var activeServers = dbContext.PlexServers.IgnoreIsEnabledFilter();
        var key = await movieCandidates
            .Concat(episodeCandidates)
            .Concat(photoCandidates)
            .Concat(musicCandidates)
            .Concat(otherVideoCandidates)
            .Where(x => activeServers.Any(server => server.Id == x.PlexServerId))
            .OrderBy(x => x.CreatedAt)
            .Select(x => new DownloadTaskKey
            {
                Id = x.Id,
                PlexServerId = x.PlexServerId,
                PlexLibraryId = x.PlexLibraryId,
                Type = x.Type,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (key is null)
        {
            _log.Here().Debug("No completed download or automatically paused transfer found, nothing to move");
            return Result.Ok();
        }

        if (_appLifetime.ApplicationStopping.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(CheckMoveDownloadFileJobQueue));

        var startResult = await _moveDownloadFileScheduler.StartMoveDownloadFileJob(key, cancellationToken);
        return startResult.IsSuccess ? Result.Ok() : startResult;
    }
}
