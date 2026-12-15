namespace Reaparr.Application;

/// <summary>
/// Pauses and disposes of the PlexDownloadClient executing the <see cref="DownloadTaskGeneric"/> if it is downloading or pauses the FileTransfer
/// </summary>
/// <param name="DownloadTaskGuid">The id of the <see cref="DownloadTaskGeneric"/> to Pause.</param>
/// <returns>If successful a list of the DownloadTasks that were Paused.</returns>
public record PauseDownloadTaskCommand(Guid DownloadTaskGuid, bool AutoPause = false) : ICommand<Result>;

public class PauseDownloadTaskCommandValidator : AbstractValidator<PauseDownloadTaskCommand>
{
    public PauseDownloadTaskCommandValidator()
    {
        RuleFor(x => x.DownloadTaskGuid).NotEmpty();
    }
}

public class PauseDownloadTaskCommandHandler : ICommandHandler<PauseDownloadTaskCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadTaskScheduler _downloadTaskScheduler;
    private readonly IMoveDownloadFileScheduler _moveDownloadFileScheduler;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;

    public PauseDownloadTaskCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IDownloadTaskScheduler downloadTaskScheduler,
        IMoveDownloadFileScheduler moveDownloadFileScheduler,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IMoveDownloadFileQueue moveDownloadFileQueue
    )
    {
        _log = log.ForContext<PauseDownloadTaskCommandHandler>();
        _dbContext = dbContext;
        _downloadTaskScheduler = downloadTaskScheduler;
        _moveDownloadFileScheduler = moveDownloadFileScheduler;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _moveDownloadFileQueue = moveDownloadFileQueue;
    }

    public async Task<Result> ExecuteAsync(PauseDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        var key = await _dbContext.GetDownloadTaskKeyAsync(command.DownloadTaskGuid, cancellationToken);
        if (key is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogError();

        var downloadTasks = await _dbContext.GetDownloadableChildTaskKeys(key, cancellationToken);
        var filesById = (await _dbContext.GetDownloadTaskFilesAsync(downloadTasks, cancellationToken)).ToDictionary(x =>
            x.Id
        );
        var continueMoveQueue = false;
        async Task<Result> FinishAsync(Result result)
        {
            // Settle every selected child before considering a waiting move.
            if (continueMoveQueue && !command.AutoPause)
            {
                var queueResult = await Result.Try(() =>
                    _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(CancellationToken.None)
                );
                queueResult.LogIfFailed();
            }

            return result;
        }

        var activeDownloadTasks = new List<DownloadTaskKey>();
        var fileTransferTasks = new List<DownloadTaskKey>();

        // Pause idle/queued siblings first so stopping an active download cannot let DownloadJobListener start a queued sibling.
        foreach (var downloadTaskKey in downloadTasks)
        {
            if (!filesById.TryGetValue(downloadTaskKey.Id, out var downloadTask))
            {
                ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogError();
                continue;
            }

            if (downloadTask.DownloadTaskPhase == DownloadTaskPhase.Completed)
                continue;

            // A finished move must never be reset — the file is already at the destination.
            // MoveDownloadFileJob will transition it to Completed; pausing here would corrupt progress.
            if (downloadTask.DownloadStatus == DownloadStatus.MoveFinished)
                continue;

            _log.Here()
                .Information("Pausing DownloadTask with id {DownloadTaskTitle} from downloading", downloadTask.Title);

            var phase = downloadTask.DownloadTaskPhase;
            if (phase == DownloadTaskPhase.FileTransfer)
            {
                fileTransferTasks.Add(downloadTaskKey);
                continue;
            }

            if (await _downloadTaskScheduler.IsDownloading(downloadTaskKey, cancellationToken))
            {
                activeDownloadTasks.Add(downloadTaskKey);
                continue;
            }

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                command.AutoPause ? DownloadStatus.AutoPaused : DownloadStatus.Paused,
                cancellationToken
            );

            // The guarded pause leaves a child that reached file transfer for the move scheduler below.
            var current = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
            if (current is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                continue;

            if (current.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer)
                fileTransferTasks.Add(downloadTaskKey);
        }

        foreach (var downloadTaskKey in activeDownloadTasks)
        {
            var stopResult = await _downloadTaskScheduler.StopDownloadTaskJob(downloadTaskKey, cancellationToken);
            // A job can finish while queued siblings are being paused. The guarded update below follows its new phase.
            if (stopResult.IsCancelledOrFailed && stopResult.Errors is not [QuartzJobNotScheduledError])
                return await FinishAsync(stopResult.LogIfFailed());

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                command.AutoPause ? DownloadStatus.AutoPaused : DownloadStatus.Paused,
                cancellationToken
            );

            // The guarded pause leaves a child that reached file transfer for the move scheduler below.
            var current = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
            if (current is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                continue;

            if (current.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer)
                fileTransferTasks.Add(downloadTaskKey);
        }

        foreach (var downloadTaskKey in fileTransferTasks)
        {
            // DownloadFinished is already in the file-transfer phase. Cancel a queued or running move before preserving it as paused.
            var isMoving = await _moveDownloadFileScheduler.IsDownloadFileMoving(downloadTaskKey, cancellationToken);
            if (isMoving)
            {
                var stopMoveResult = await _moveDownloadFileScheduler.StopMoveDownloadFileJob(
                    downloadTaskKey,
                    cancellationToken
                );
                if (stopMoveResult.IsCancelledOrFailed)
                    return await FinishAsync(stopMoveResult.LogIfFailed());
            }

            // A rename can finish during cancellation. Never turn its final output back into a cleanup candidate.
            if (
                await _dbContext.GetDownloadStatusAsync(downloadTaskKey)
                is null
                    or DownloadStatus.Completed
                    or DownloadStatus.MoveFinished
            )
                continue;

            await _dbContext.ClearDownloadSpeed(downloadTaskKey, cancellationToken);

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                command.AutoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused,
                cancellationToken
            );
            continueMoveQueue = true;
        }

        return await FinishAsync(Result.Ok());
    }
}
