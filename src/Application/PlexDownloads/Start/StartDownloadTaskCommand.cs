namespace Reaparr.Application;

public record StartDownloadTaskCommand(Guid DownloadTaskGuid) : ICommand<Result>;

public class StartDownloadTaskCommandValidator : AbstractValidator<StartDownloadTaskCommand>
{
    public StartDownloadTaskCommandValidator()
    {
        RuleFor(x => x.DownloadTaskGuid).NotEmpty();
    }
}

public class StartDownloadTaskCommandHandler : ICommandHandler<StartDownloadTaskCommand, Result>
{
    private static readonly DownloadStatus[] _resumablePausedStatuses =
    [
        DownloadStatus.Paused,
        DownloadStatus.AutoPaused,
        DownloadStatus.MovePaused,
        DownloadStatus.AutoMovePaused,
    ];

    private readonly IReaparrDbContext _dbContext;
    private readonly IServerDownloadCalendar _calendar;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IEventPublisher _eventPublisher;
    private readonly IDownloadTaskScheduler _downloadTaskScheduler;
    private readonly IMoveDownloadFileScheduler _moveDownloadFileScheduler;

    public StartDownloadTaskCommandHandler(
        IReaparrDbContext dbContext,
        IServerDownloadCalendar calendar,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        IDownloadTaskScheduler downloadTaskScheduler,
        IMoveDownloadFileScheduler moveDownloadFileScheduler
    )
    {
        _dbContext = dbContext;
        _calendar = calendar;
        _commandExecutor = commandExecutor;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _eventPublisher = eventPublisher;
        _downloadTaskScheduler = downloadTaskScheduler;
        _moveDownloadFileScheduler = moveDownloadFileScheduler;
    }

    public async Task<Result> ExecuteAsync(StartDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        var key = await _dbContext.GetDownloadTaskKeyAsync(command.DownloadTaskGuid, cancellationToken);
        if (key is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogError();

        var downloadableChildTasks = await _dbContext.GetDownloadableChildTasks(key, cancellationToken);
        if (!downloadableChildTasks.Any())
            return ResultExtensions.IsEmpty(nameof(downloadableChildTasks)).LogWarning();

        var nextDownloadTask = downloadableChildTasks.FirstOrDefault(x =>
            _resumablePausedStatuses.Contains(x.DownloadStatus)
        );
        nextDownloadTask ??= downloadableChildTasks.FirstOrDefault(x =>
            x.DownloadTaskPhase != DownloadTaskPhase.Completed
        );
        nextDownloadTask ??= downloadableChildTasks.First();
        var nextDownloadTaskKey = nextDownloadTask.ToKey();
        long? resumeRevision =
            nextDownloadTask.DownloadStatus == DownloadStatus.MovePaused
                ? _downloadTaskUpdateDispatcher.GetLifecycleRevision(nextDownloadTaskKey.Id)
                : null;
        List<(DownloadTaskKey Key, long Revision)>? pausedParts = null;
        if (
            key.Type is DownloadTaskType.Movie or DownloadTaskType.Episode
            && nextDownloadTask.DownloadStatus is DownloadStatus.Paused or DownloadStatus.AutoPaused
        )
        {
            foreach (var part in downloadableChildTasks)
            {
                if (part.Id == nextDownloadTask.Id || part.DownloadStatus != DownloadStatus.Paused)
                    continue;

                pausedParts ??= [];
                pausedParts.Add((part.ToKey(), _downloadTaskUpdateDispatcher.GetLifecycleRevision(part.Id)));
            }
        }

        if (
            nextDownloadTask.DownloadTaskPhase is DownloadTaskPhase.None or DownloadTaskPhase.Downloading
            && await _calendar.IsHeldAsync(nextDownloadTaskKey.PlexServerId)
        )
        {
            return Result.Fail("Downloads are paused manually or by schedule for this server").LogWarning();
        }

        await _dbContext.CreateDownloadClientLog(
            nextDownloadTaskKey,
            NotificationLevel.Information,
            DownloadStatus.Queued,
            $"Start requested for download task {nextDownloadTaskKey.Id} ({nextDownloadTask.FileName})"
        );

        var queuedWaitingTasks = new List<(DownloadTaskKey Key, DownloadStatus Status, long? QueuedRevision)>();

        if (
            key.Type
            is DownloadTaskType.TvShow
                or DownloadTaskType.Season
                or DownloadTaskType.MusicArtist
                or DownloadTaskType.MusicAlbum
                or DownloadTaskType.PhotoFolder
        )
        {
            DownloadStatus[] statusesToQueue = nextDownloadTask.DownloadStatus switch
            {
                DownloadStatus.Paused or DownloadStatus.AutoPaused =>
                [
                    DownloadStatus.Paused,
                    DownloadStatus.AutoPaused,
                ],
                DownloadStatus.Stopped => [DownloadStatus.Stopped],
                _ => [],
            };

            foreach (
                var waitingTask in downloadableChildTasks.Where(x =>
                    x.Id != nextDownloadTask.Id && statusesToQueue.Contains(x.DownloadStatus)
                )
            )
            {
                queuedWaitingTasks.Add((waitingTask.ToKey(), waitingTask.DownloadStatus, null));
                await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                    waitingTask.ToKey(),
                    DownloadStatus.Queued,
                    cancellationToken
                );
            }
        }

        // Start the download task depending on the phase.
        switch (nextDownloadTask.DownloadTaskPhase)
        {
            case DownloadTaskPhase.None:
            case DownloadTaskPhase.Downloading:
                var downloadPreviousStatus = nextDownloadTask.DownloadStatus;
                var wasPaused =
                    downloadPreviousStatus
                    is DownloadStatus.Paused
                        or DownloadStatus.AutoPaused
                        or DownloadStatus.Stopped;
                if (wasPaused)
                {
                    await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                        nextDownloadTaskKey,
                        DownloadStatus.Queued,
                        cancellationToken
                    );
                }

                var activeResult = await Result.Try(() =>
                    _downloadTaskScheduler.IsDownloading(nextDownloadTaskKey, cancellationToken)
                );
                var alreadyDownloading = activeResult.IsSuccess && activeResult.Value;
                if (!alreadyDownloading)
                {
                    var startResult = activeResult.IsCancelledOrFailed
                        ? activeResult.ToResult()
                        : await _downloadTaskScheduler.StartDownloadTaskJob(nextDownloadTaskKey, cancellationToken);
                    if (startResult.IsCancelledOrFailed)
                    {
                        if (wasPaused)
                            queuedWaitingTasks.Add((nextDownloadTaskKey, downloadPreviousStatus, null));

                        return (await RestoreQueuedTasks(queuedWaitingTasks, startResult)).LogIfFailed();
                    }

                    // Another request may have admitted this key since the initial probe.
                    alreadyDownloading = startResult.Successes.Any(x => x is DownloadJobAlreadyActive);
                }

                if (!alreadyDownloading)
                {
                    var handoffResult = await Result.Try(async Task<Result> () =>
                    {
                        var activeDownloadKeys = await _downloadTaskScheduler.GetCurrentlyDownloadingKeysByServer(
                            key.PlexServerId
                        );

                        // Avoid pausing the download task that just started.
                        foreach (var downloadKey in activeDownloadKeys.Where(x => x != nextDownloadTaskKey))
                        {
                            var pauseResult = await _commandExecutor.Send(
                                new PauseDownloadTaskCommand(downloadKey.Id),
                                cancellationToken
                            );
                            if (pauseResult.IsCancelledOrFailed)
                                return pauseResult;
                        }

                        return Result.Ok();
                    });
                    if (handoffResult.IsCancelledOrFailed)
                    {
                        var cleanupResult = await UndoFailedHandoff(
                            nextDownloadTaskKey,
                            downloadPreviousStatus,
                            queuedWaitingTasks
                        );
                        return Result.Merge(handoffResult, cleanupResult).LogIfFailed();
                    }
                }

                // A concurrent queue check must not start another part before the handoff succeeds.
                if (pausedParts is not null)
                {
                    foreach (var (partKey, revision) in pausedParts)
                    {
                        var (committed, queueResult) = await _downloadTaskUpdateDispatcher.QueuePausedPartAsync(
                            partKey,
                            revision
                        );
                        // A stale resume is a successful no-op; a failed rollup can follow a committed write.
                        if (committed && !alreadyDownloading)
                            queuedWaitingTasks.Add((partKey, DownloadStatus.Paused, revision + 1));
                        if (!queueResult.IsCancelledOrFailed)
                            continue;
                        if (alreadyDownloading)
                            return queueResult.LogIfFailed();

                        var cleanupResult = await UndoFailedHandoff(
                            nextDownloadTaskKey,
                            downloadPreviousStatus,
                            queuedWaitingTasks
                        );
                        return Result.Merge(queueResult, cleanupResult).LogIfFailed();
                    }
                }

                break;

            case DownloadTaskPhase.FileTransfer:
                // Multiple merging tasks can be processing at the same time.
                if (
                    resumeRevision.HasValue
                    || !await _moveDownloadFileScheduler.IsDownloadFileMoving(nextDownloadTaskKey, cancellationToken)
                )
                {
                    var moveResult = await _moveDownloadFileScheduler.StartMoveDownloadFileJob(
                        nextDownloadTaskKey,
                        cancellationToken,
                        resumeRevision
                    );
                    if (moveResult.IsCancelledOrFailed)
                        return moveResult.LogIfFailed();
                }

                break;

            case DownloadTaskPhase.Completed:
                return Result.Fail("Download task is already completed and cannot be started again").LogWarning();

            case DownloadTaskPhase.Unknown:
                return Result.Fail("Download task is in an unknown phase and cannot be started").LogError();

            default:
                throw new ArgumentOutOfRangeException(
                    $"{nextDownloadTask.DownloadTaskPhase} is not a valid DownloadTaskPhase enum value"
                );
        }

        await _eventPublisher.PublishAsync(new CheckDownloadQueueEvent(key.PlexServerId), cancellationToken);

        return Result.Ok();
    }

    private async Task<Result> RestoreQueuedTasks(
        List<(DownloadTaskKey Key, DownloadStatus Status, long? QueuedRevision)> tasks,
        Result result
    )
    {
        foreach (var (key, status, queuedRevision) in tasks)
        {
            var restore = await _downloadTaskUpdateDispatcher.RestoreQueuedTaskAsync(key, status, queuedRevision);
            if (restore.IsCancelledOrFailed)
                result = Result.Merge(result, restore);
        }

        return result;
    }

    private async Task<Result> UndoFailedHandoff(
        DownloadTaskKey startedKey,
        DownloadStatus previousStatus,
        List<(DownloadTaskKey Key, DownloadStatus Status, long? QueuedRevision)> queuedWaitingTasks
    )
    {
        // Request cancellation must not prevent stopping the job that this request just started.
        using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var stopResult = await Result.Try(async Task<Result> () =>
        {
            if (!await _downloadTaskScheduler.IsDownloading(startedKey, cleanupTimeout.Token))
                return Result.Ok();

            return await _downloadTaskScheduler.StopDownloadTaskJob(startedKey, cleanupTimeout.Token);
        });

        var restoreResult = await Result.Try(async Task () =>
        {
            if (stopResult.IsSuccess)
            {
                var currentStatus = await _dbContext.GetDownloadStatusAsync(startedKey);
                if (
                    currentStatus != previousStatus
                    && currentStatus
                        is DownloadStatus.Queued
                            or DownloadStatus.Downloading
                            or DownloadStatus.Paused
                            or DownloadStatus.AutoPaused
                )
                {
                    await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                        startedKey,
                        previousStatus,
                        CancellationToken.None
                    );
                }
            }
        });

        return await RestoreQueuedTasks(queuedWaitingTasks, Result.Merge(stopResult, restoreResult));
    }
}
