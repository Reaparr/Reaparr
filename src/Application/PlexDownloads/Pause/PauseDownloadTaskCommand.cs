namespace Reaparr.Application;

/// <summary>
/// Pauses and disposes of the PlexDownloadClient executing the <see cref="DownloadTaskGeneric"/> if it is downloading or pauses the FileTransfer
/// </summary>
/// <param name="DownloadTaskGuid">The id of the <see cref="DownloadTaskGeneric"/> to Pause.</param>
/// <returns>If successful a list of the DownloadTasks that were Paused.</returns>
public record PauseDownloadTaskCommand(Guid DownloadTaskGuid, bool AutoPause = false) : ICommand<Result>
{
    internal IReadOnlySet<Guid>? SelectedDescendantIds { get; init; }
}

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
        if (command.SelectedDescendantIds is { } selected)
            downloadTasks.RemoveAll(x => !selected.Contains(x.Id));
        var filesById = (await _dbContext.GetDownloadTaskFilesAsync(downloadTasks, cancellationToken)).ToDictionary(x =>
            x.Id
        );
        List<Result>? failures = null;
        var continueMoveQueue = false;
        async Task<Result> FinishAsync(bool continueMoveQueue1)
        {
            // Settle every selected child before considering a waiting move.
            if (continueMoveQueue1 && !command.AutoPause)
            {
                var queueResult = await Result.Try(() =>
                    _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(CancellationToken.None)
                );
                queueResult.LogIfFailed();
            }

            return failures switch
            {
                null => Result.Ok(),
                [var failure] => failure,
                _ => failures.Merge(),
            };
        }

        var activeDownloadTasks = new List<DownloadTaskKey>();
        var fileTransferTasks = new List<DownloadTaskKey>();

        void RecordFailure(Result failure) => (failures ??= []).Add(failure.LogIfFailed());

        async Task PauseDownloadAsync(DownloadTaskKey downloadTaskKey)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                command.AutoPause ? DownloadStatus.AutoPaused : DownloadStatus.Paused,
                cancellationToken
            );

            // The guarded pause leaves a child that reached file transfer for the move scheduler below.
            var current = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
            if (current is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                return;

            if (current.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer)
                fileTransferTasks.Add(downloadTaskKey);
        }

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

            // A manually paused file must not become eligible for automatic resume on startup.
            if (command.AutoPause && downloadTask.DownloadStatus is DownloadStatus.Paused or DownloadStatus.MovePaused)
                continue;

            _log.Here()
                .Information("Pausing DownloadTask with id {DownloadTaskTitle} from downloading", downloadTask.Title);

            var phase = downloadTask.DownloadTaskPhase;
            if (phase == DownloadTaskPhase.FileTransfer)
            {
                fileTransferTasks.Add(downloadTaskKey);
                continue;
            }

            try
            {
                if (await _downloadTaskScheduler.IsDownloading(downloadTaskKey, cancellationToken))
                {
                    activeDownloadTasks.Add(downloadTaskKey);
                    continue;
                }
            }
            catch (SchedulerException ex)
            {
                RecordFailure(Result.Fail(new ExceptionalError(ex)));
                continue;
            }

            await PauseDownloadAsync(downloadTaskKey);
        }

        foreach (var downloadTaskKey in activeDownloadTasks)
        {
            Result stopResult;
            try
            {
                stopResult = await _downloadTaskScheduler.StopDownloadTaskJob(downloadTaskKey, cancellationToken);
            }
            catch (SchedulerException ex)
            {
                RecordFailure(Result.Fail(new ExceptionalError(ex)));
                continue;
            }

            // A job can finish while queued siblings are being paused. Follow its new phase instead.
            if (stopResult.IsFailed && stopResult.Reasons is not [QuartzJobNotScheduledError])
            {
                RecordFailure(stopResult);
                if (stopResult.IsCancelled)
                    return await FinishAsync(continueMoveQueue);

                continue;
            }

            await PauseDownloadAsync(downloadTaskKey);
        }

        foreach (var downloadTaskKey in fileTransferTasks)
        {
            // DownloadFinished is already in the file-transfer phase. Cancel a queued or running move before preserving it as paused.
            try
            {
                if (await _moveDownloadFileScheduler.IsDownloadFileMoving(downloadTaskKey, cancellationToken))
                {
                    var stopResult = await _moveDownloadFileScheduler.StopMoveDownloadFileJob(
                        downloadTaskKey,
                        cancellationToken
                    );
                    if (stopResult.IsFailed && stopResult.Reasons is not [QuartzJobNotScheduledError])
                    {
                        RecordFailure(stopResult);
                        if (stopResult.IsCancelled)
                            return await FinishAsync(continueMoveQueue);

                        continue;
                    }
                }
            }
            catch (SchedulerException ex)
            {
                RecordFailure(Result.Fail(new ExceptionalError(ex)));
                continue;
            }

            // A rename can finish during cancellation. Never turn its final output back into a cleanup candidate.
            var fileTransferStatus = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
            if (fileTransferStatus is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                continue;

            // Auto-pause must not downgrade a manual move pause into an auto-resumable state.
            if (command.AutoPause && fileTransferStatus is DownloadStatus.MovePaused)
                continue;

            await _dbContext.ClearDownloadSpeed(downloadTaskKey, cancellationToken);

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                command.AutoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused,
                cancellationToken
            );
            continueMoveQueue = true;
        }

        return await FinishAsync(continueMoveQueue);
    }
}
