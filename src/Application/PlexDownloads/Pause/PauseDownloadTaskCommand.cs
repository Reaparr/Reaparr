namespace Reaparr.Application;

/// <summary>
/// Pauses and disposes of the PlexDownloadClient executing the <see cref="DownloadTaskGeneric"/> if it is downloading or pauses the FileTransfer
/// </summary>
/// <param name="DownloadTaskGuid">The id of the <see cref="DownloadTaskGeneric"/> to Pause.</param>
/// <returns>If successful a list of the DownloadTasks that were Paused.</returns>
public record PauseDownloadTaskCommand(Guid DownloadTaskGuid, bool AutoPause = false) : ICommand<Result>
{
    internal IReadOnlySet<Guid>? SelectedDescendantIds { get; init; }

    // Server holds stop Plex traffic, not a local move that won the race with cancellation.
    internal bool DownloadOnly { get; init; }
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

        var activeDownloadTasks = new Queue<DownloadTaskKey>();
        var fileTransferTasks = new Queue<DownloadTaskKey>();
        var activeMoves = new Queue<DownloadTaskKey>();

        void RecordFailure(Result failure) => (failures ??= []).Add(failure.LogIfFailed());

        async Task PauseDownloadAsync(DownloadTaskKey downloadTaskKey, bool stopped)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                command.AutoPause ? DownloadStatus.AutoPaused : DownloadStatus.Paused,
                stopped ? CancellationToken.None : cancellationToken
            );

            // The guarded pause leaves a child that reached file transfer for the move scheduler below.
            var current = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
            if (current is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                return;

            if (!command.DownloadOnly && current.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer)
                fileTransferTasks.Enqueue(downloadTaskKey);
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
            if (
                command.AutoPause
                && downloadTask.DownloadStatus
                    is DownloadStatus.Paused
                        or DownloadStatus.MovePaused
                        or DownloadStatus.Stopped
            )
                continue;

            _log.Here()
                .Information("Pausing DownloadTask with id {DownloadTaskTitle} from downloading", downloadTask.Title);

            var phase = downloadTask.DownloadTaskPhase;
            if (phase == DownloadTaskPhase.FileTransfer)
            {
                if (!command.DownloadOnly)
                    fileTransferTasks.Enqueue(downloadTaskKey);
                continue;
            }

            try
            {
                if (await _downloadTaskScheduler.IsDownloading(downloadTaskKey, cancellationToken))
                {
                    activeDownloadTasks.Enqueue(downloadTaskKey);
                    continue;
                }
            }
            catch (SchedulerException ex)
            {
                RecordFailure(Result.Fail(new ExceptionalError(ex)));
                continue;
            }

            await PauseDownloadAsync(downloadTaskKey, stopped: false);
        }

        async Task<Result> StopDownloadAsync(DownloadTaskKey task, bool knownActive)
        {
            var stop = await Result.Try(async Task<Result> () =>
            {
                if (!knownActive && !await _downloadTaskScheduler.IsDownloading(task, cancellationToken))
                    return Result.Ok();

                return await _downloadTaskScheduler.StopDownloadTaskJob(
                    task,
                    cancellationToken,
                    completeAfterInterrupt: true
                );
            });
            if (stop.IsCancelledOrFailed && stop.Reasons is not [QuartzJobNotScheduledError])
                return stop;

            // A job can finish while queued siblings are being paused. Follow its new phase instead.
            await PauseDownloadAsync(task, stopped: true);
            return Result.Ok();
        }

        // Either worker can wake the move queue. Drain waiting transfers before each interruption,
        // including downloads that finished while we were stopping them.
        while (fileTransferTasks.Count != 0 || activeDownloadTasks.Count != 0 || activeMoves.Count != 0)
        {
            if (fileTransferTasks.Count == 0 && activeDownloadTasks.TryDequeue(out var activeDownload))
            {
                var interruption = await StopDownloadAsync(activeDownload, knownActive: true);
                if (interruption.IsCancelledOrFailed)
                {
                    RecordFailure(interruption);
                    if (interruption.IsCancelled)
                        return await FinishAsync(continueMoveQueue);
                }
                continue;
            }

            var moving = fileTransferTasks.Count == 0;
            var task = moving ? activeMoves.Dequeue() : fileTransferTasks.Dequeue();
            var status = await _dbContext.GetDownloadStatusAsync(task);
            if (status is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                continue;
            if (command.AutoPause && status is DownloadStatus.Paused or DownloadStatus.MovePaused)
                continue;

            if (status.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer)
            {
                if (!moving)
                {
                    var probe = await Result.Try(() =>
                        _moveDownloadFileScheduler.IsDownloadFileMoving(task, cancellationToken)
                    );
                    if (probe.IsCancelledOrFailed)
                    {
                        RecordFailure(probe.ToResult());
                        if (probe.IsCancelled)
                            return await FinishAsync(continueMoveQueue);
                        continue;
                    }
                    if (probe.Value)
                    {
                        activeMoves.Enqueue(task);
                        continue;
                    }
                }
                var stop = moving
                    ? await Result.Try(() =>
                        _moveDownloadFileScheduler.StopMoveDownloadFileJob(task, cancellationToken)
                    )
                    : Result.Ok();
                if (stop.IsCancelledOrFailed && stop.Reasons is not [QuartzJobNotScheduledError])
                {
                    RecordFailure(stop);
                    if (stop.IsCancelled)
                        return await FinishAsync(continueMoveQueue);
                    continue;
                }

                status = await _dbContext.GetDownloadStatusAsync(task);
                if (status is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                    continue;
                if (command.AutoPause && status is DownloadStatus.Paused or DownloadStatus.MovePaused)
                    continue;
            }

            if (status is DownloadStatus.Downloading or DownloadStatus.Queued)
            {
                var stop = await StopDownloadAsync(task, knownActive: false);
                if (stop.IsCancelledOrFailed)
                {
                    RecordFailure(stop);
                    if (stop.IsCancelled)
                        return await FinishAsync(continueMoveQueue);
                }
                continue;
            }
            if (status.Value.ToDownloadTaskPhase() != DownloadTaskPhase.FileTransfer)
                continue;

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                task,
                command.AutoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused,
                CancellationToken.None
            );
            continueMoveQueue = true;
        }

        return await FinishAsync(continueMoveQueue);
    }
}
