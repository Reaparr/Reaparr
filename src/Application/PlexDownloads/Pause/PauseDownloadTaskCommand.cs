namespace Reaparr.Application;

/// <summary>
/// Pauses and disposes of the PlexDownloadClient executing the <see cref="DownloadTaskGeneric"/> if it is downloading or pauses the FileTransfer
/// </summary>
/// <param name="DownloadTaskGuid">The id of the <see cref="DownloadTaskGeneric"/> to Pause.</param>
/// <returns>If successful a list of the DownloadTasks that were Paused.</returns>
public record PauseDownloadTaskCommand(Guid DownloadTaskGuid, bool AutoPause = false) : ICommand<Result>
{
    internal IReadOnlySet<Guid>? SelectedDescendantIds { get; init; }

    // Server holds and competing starts stop Plex traffic, not local moves.
    internal bool DownloadOnly { get; init; }
    internal bool? IsCustomSchedule { get; init; }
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
    private readonly DownloadAdmission _admission;
    private readonly ITelemetry _telemetry;

    public PauseDownloadTaskCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IDownloadTaskScheduler downloadTaskScheduler,
        IMoveDownloadFileScheduler moveDownloadFileScheduler,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IMoveDownloadFileQueue moveDownloadFileQueue,
        DownloadAdmission admission,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<PauseDownloadTaskCommandHandler>();
        _dbContext = dbContext;
        _downloadTaskScheduler = downloadTaskScheduler;
        _moveDownloadFileScheduler = moveDownloadFileScheduler;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _moveDownloadFileQueue = moveDownloadFileQueue;
        _admission = admission;
        _telemetry = telemetry;
    }

    public async Task<Result> ExecuteAsync(PauseDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        var key = await _dbContext.GetDownloadTaskKeyAsync(command.DownloadTaskGuid, cancellationToken);
        if (key is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogError();

        var manual = !command.AutoPause && !command.DownloadOnly;
        using var deferred = manual ? _admission.DeferQueue(key.PlexServerId) : null;
        var continueMoveQueue = false;
        var moveDeferred = !command.DownloadOnly ? _admission.DeferMoveQueue(() => continueMoveQueue = true) : null;
        try
        {
            if (manual)
            {
                var drained = await _admission.DrainQueueAdmissionAsync(key.PlexServerId, cancellationToken);
                if (drained.IsCancelledOrFailed)
                    return drained.LogIfFailed();
            }
            if (!command.DownloadOnly)
            {
                var moveDrained = await _admission.DrainMoveQueueAdmissionAsync(cancellationToken);
                if (moveDrained.IsCancelledOrFailed)
                    return moveDrained.LogIfFailed();
            }
            var downloadTasks = await _dbContext.GetDownloadableChildTaskKeys(key, cancellationToken);
            if (command.SelectedDescendantIds is { } selected)
                downloadTasks.RemoveAll(x => !selected.Contains(x.Id));
            var filesById = (await _dbContext.GetDownloadTaskFilesAsync(downloadTasks, cancellationToken)).ToDictionary(
                x => x.Id
            );
            List<Result>? failures = null;
            Result Finish() =>
                failures switch
                {
                    null => Result.Ok(),
                    [var failure] => failure,
                    _ => failures.Merge(),
                };

            var activeDownloadTasks = new Queue<(DownloadTaskKey Key, long Revision)>();
            var fileTransferTasks = new Queue<DownloadTaskKey>();
            var activeMoves = new Queue<DownloadTaskKey>();

            void RecordFailure(Result failure) => (failures ??= []).Add(failure.LogIfFailed());

            async Task<Result> PauseDownloadAsync(DownloadTaskKey downloadTaskKey, bool stopped, long revision)
            {
                var pause = command.AutoPause ? DownloadStatus.AutoPaused : DownloadStatus.Paused;
                var token = stopped ? CancellationToken.None : cancellationToken;
                if (command.DownloadOnly)
                {
                    var expected = filesById[downloadTaskKey.Id].DownloadStatus;
                    // A queued job may have started and reset its offsets while Quartz was interrupting it.
                    // Confirm no replacement job took over before refreshing the revision.
                    if (stopped)
                    {
                        var currentRevision = _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id);
                        if (
                            (expected != DownloadStatus.Downloading || currentRevision != revision)
                            && await _dbContext.GetDownloadStatusAsync(downloadTaskKey) == DownloadStatus.Downloading
                        )
                        {
                            var probe = await Result.Try(() =>
                                _downloadTaskScheduler.IsDownloading(downloadTaskKey, CancellationToken.None)
                            );
                            if (probe.IsCancelledOrFailed)
                                return probe.ToResult();
                            if (!probe.Value)
                            {
                                expected = DownloadStatus.Downloading;
                                revision = currentRevision;
                            }
                        }
                    }
                    var (changed, guarded) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                        downloadTaskKey,
                        expected,
                        revision,
                        pause,
                        token
                    );
                    if (changed && expected == DownloadStatus.Downloading && command.IsCustomSchedule is { } custom)
                        _telemetry.ScheduleEnforcementChanged(
                            downloadTaskKey.PlexServerId,
                            custom,
                            TelemetryAction.Pause
                        );
                    return guarded;
                }

                var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    downloadTaskKey,
                    pause,
                    token
                );
                // A cancelled trigger has no listener. A running job's listener can precede the pause write.
                if (manual && (committed || outcome.IsSuccess))
                {
                    var before = filesById[downloadTaskKey.Id].DownloadStatus;
                    if (stopped || before is DownloadStatus.Downloading or DownloadStatus.AutoPaused)
                        _admission.Recheck(key.PlexServerId);
                }
                // A worker can hand off to transfer while the pause waits for the progress gate.
                if (!committed && outcome.IsSuccess)
                {
                    var current = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
                    if (
                        current is not null and not DownloadStatus.MoveFinished
                        && current.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer
                    )
                        fileTransferTasks.Enqueue(downloadTaskKey);
                }
                return outcome;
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
                if (
                    command.DownloadOnly
                    && downloadTask.DownloadStatus
                        is DownloadStatus.Stopped
                            or DownloadStatus.Restarting
                            or DownloadStatus.Paused
                )
                    continue;

                // Shutdown must not make a manual hold or an unfinished source refresh resumable.
                if (
                    command.AutoPause
                    && downloadTask.DownloadStatus
                        is DownloadStatus.Paused
                            or DownloadStatus.MovePaused
                            or DownloadStatus.Stopped
                            or DownloadStatus.Restarting
                )
                    continue;

                _log.Here()
                    .Information(
                        "Pausing DownloadTask with id {DownloadTaskTitle} from downloading",
                        downloadTask.Title
                    );

                var phase = downloadTask.DownloadTaskPhase;
                if (phase == DownloadTaskPhase.FileTransfer)
                {
                    if (!command.DownloadOnly)
                        fileTransferTasks.Enqueue(downloadTaskKey);
                    continue;
                }

                var revision = command.DownloadOnly
                    ? _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id)
                    : 0L;
                var probe = await Result.Try(() =>
                    _downloadTaskScheduler.IsDownloading(downloadTaskKey, cancellationToken)
                );
                if (probe.IsCancelledOrFailed)
                {
                    RecordFailure(probe.ToResult());
                    if (probe.IsCancelled)
                        return Finish();
                    continue;
                }
                if (probe.Value)
                {
                    activeDownloadTasks.Enqueue((downloadTaskKey, revision));
                    continue;
                }

                var pauseResult = await PauseDownloadAsync(downloadTaskKey, stopped: false, revision);
                if (pauseResult.IsCancelledOrFailed)
                {
                    RecordFailure(pauseResult);
                    if (pauseResult.IsCancelled)
                        return Finish();
                }
            }

            async Task<Result> StopDownloadAsync(DownloadTaskKey task, bool knownActive, long revision = 0)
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
                return await PauseDownloadAsync(task, stopped: true, revision);
            }

            // Either worker can wake the move queue. Drain waiting transfers before each interruption,
            // including downloads that finished while we were stopping them.
            while (fileTransferTasks.Count != 0 || activeDownloadTasks.Count != 0 || activeMoves.Count != 0)
            {
                if (fileTransferTasks.Count == 0 && activeDownloadTasks.TryDequeue(out var activeDownload))
                {
                    var interruption = await StopDownloadAsync(
                        activeDownload.Key,
                        knownActive: true,
                        activeDownload.Revision
                    );
                    if (interruption.IsCancelledOrFailed)
                    {
                        RecordFailure(interruption);
                        if (interruption.IsCancelled)
                            return Finish();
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
                    var beforeProbe = status.Value;
                    if (!moving)
                    {
                        var probe = await Result.Try(() =>
                            _moveDownloadFileScheduler.IsDownloadFileMoving(task, cancellationToken)
                        );
                        if (probe.IsCancelledOrFailed)
                        {
                            RecordFailure(probe.ToResult());
                            if (probe.IsCancelled)
                                return Finish();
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
                            return Finish();
                        continue;
                    }

                    status = await _dbContext.GetDownloadStatusAsync(task);
                    if (status is null or DownloadStatus.Completed or DownloadStatus.MoveFinished)
                        continue;
                    if (command.AutoPause && status is DownloadStatus.Paused or DownloadStatus.MovePaused)
                        continue;
                    // A move job can start and claim Moving between IsDownloadFileMoving and the pause write.
                    if (!moving && beforeProbe != DownloadStatus.Moving && status == DownloadStatus.Moving)
                    {
                        activeMoves.Enqueue(task);
                        continue;
                    }
                }

                if (status is DownloadStatus.Downloading or DownloadStatus.Queued)
                {
                    var stop = await StopDownloadAsync(task, knownActive: false);
                    if (stop.IsCancelledOrFailed)
                    {
                        RecordFailure(stop);
                        if (stop.IsCancelled)
                            return Finish();
                    }
                    continue;
                }
                if (status.Value.ToDownloadTaskPhase() != DownloadTaskPhase.FileTransfer)
                    continue;

                var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    task,
                    command.AutoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused,
                    CancellationToken.None
                );
                continueMoveQueue |= committed;
                if (!committed && outcome.IsSuccess)
                {
                    // The worker can checkpoint its own pause, or a restart can win while we wait for the gate.
                    status = await _dbContext.GetDownloadStatusAsync(task);
                    continueMoveQueue |= status == DownloadStatus.MovePaused;
                    if (status is DownloadStatus.Downloading or DownloadStatus.Queued)
                        fileTransferTasks.Enqueue(task);
                }
                if (outcome.IsCancelledOrFailed)
                {
                    RecordFailure(outcome);
                    if (outcome.IsCancelled)
                        return Finish();
                }
            }

            return Finish();
        }
        finally
        {
            moveDeferred?.Dispose();
            // Settle every selected child before considering a waiting move.
            if (continueMoveQueue && !command.AutoPause)
            {
                var queueResult = await Result.Try(() =>
                    _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(CancellationToken.None)
                );
                queueResult.LogIfFailed();
            }
        }
    }
}
