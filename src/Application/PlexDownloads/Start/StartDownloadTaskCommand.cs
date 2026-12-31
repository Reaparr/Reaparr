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
    private readonly DownloadAdmission _admission;
    private readonly IMoveDownloadFileScheduler _moveDownloadFileScheduler;

    public StartDownloadTaskCommandHandler(
        IReaparrDbContext dbContext,
        IServerDownloadCalendar calendar,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        IDownloadTaskScheduler downloadTaskScheduler,
        DownloadAdmission admission,
        IMoveDownloadFileScheduler moveDownloadFileScheduler
    )
    {
        _dbContext = dbContext;
        _calendar = calendar;
        _commandExecutor = commandExecutor;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _eventPublisher = eventPublisher;
        _downloadTaskScheduler = downloadTaskScheduler;
        _admission = admission;
        _moveDownloadFileScheduler = moveDownloadFileScheduler;
    }

    public async Task<Result> ExecuteAsync(StartDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        var key = await _dbContext.GetDownloadTaskKeyAsync(command.DownloadTaskGuid, cancellationToken);
        if (key is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogError();

        var admission = await Result.Try(() => _admission.EnterStartAsync(key.PlexServerId, cancellationToken));
        if (admission.IsCancelledOrFailed)
            return admission.ToResult().LogIfFailed();

        Result result;
        using (admission.Value)
            result = await StartAsync(key, cancellationToken);

        if (result.IsSuccess)
            await _eventPublisher.PublishAsync(new CheckDownloadQueueEvent(key.PlexServerId), cancellationToken);
        return result;
    }

    private async Task<Result> StartAsync(DownloadTaskKey key, CancellationToken cancellationToken)
    {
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
        var previousStatus = nextDownloadTask.DownloadStatus;
        if (previousStatus == DownloadStatus.Restarting)
            return Result.Fail("Cannot start a download while its source is being refreshed").LogWarning();

        var download = nextDownloadTask.DownloadTaskPhase is DownloadTaskPhase.None or DownloadTaskPhase.Downloading;
        var revision =
            download || previousStatus == DownloadStatus.MovePaused
                ? _downloadTaskUpdateDispatcher.GetLifecycleRevision(nextDownloadTaskKey.Id)
                : 0L;
        var resume = previousStatus is DownloadStatus.Paused or DownloadStatus.AutoPaused or DownloadStatus.Stopped;
        var multipart = key.Type is DownloadTaskType.Movie or DownloadTaskType.Episode;
        List<(DownloadTaskKey Key, DownloadStatus Status, long Revision)>? waiting = null;
        if (
            resume
            && (
                multipart
                || key.Type
                    is DownloadTaskType.TvShow
                        or DownloadTaskType.Season
                        or DownloadTaskType.MusicArtist
                        or DownloadTaskType.MusicAlbum
                        or DownloadTaskType.PhotoFolder
            )
        )
        {
            foreach (var child in downloadableChildTasks)
            {
                if (child.Id == nextDownloadTask.Id)
                    continue;

                var eligible =
                    previousStatus == DownloadStatus.Stopped
                        ? !multipart && child.DownloadStatus == DownloadStatus.Stopped
                        : child.DownloadStatus == DownloadStatus.Paused
                            || !multipart && child.DownloadStatus == DownloadStatus.AutoPaused;
                if (eligible)
                    (waiting ??= []).Add(
                        (
                            child.ToKey(),
                            child.DownloadStatus,
                            _downloadTaskUpdateDispatcher.GetLifecycleRevision(child.Id)
                        )
                    );
            }
        }

        if (download && await _calendar.IsHeldAsync(nextDownloadTaskKey.PlexServerId))
        {
            return Result.Fail("Downloads are paused manually or by schedule for this server").LogWarning();
        }

        await _dbContext.CreateDownloadClientLog(
            nextDownloadTaskKey,
            NotificationLevel.Information,
            DownloadStatus.Queued,
            $"Start requested for download task {nextDownloadTaskKey.Id} ({nextDownloadTask.FileName})"
        );

        List<(DownloadTaskKey Key, DownloadStatus Status, long QueuedRevision)>? queuedWaitingTasks = null;
        void RecordQueued(DownloadTaskKey task, DownloadStatus status, long queuedRevision) =>
            (queuedWaitingTasks ??= []).Add((task, status, queuedRevision));

        async Task<Result> QueueWaitingTasksAsync(
            List<(DownloadTaskKey Key, DownloadStatus Status, long Revision)> children,
            CancellationToken token
        )
        {
            foreach (var (child, status, captured) in children)
            {
                var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    child,
                    status,
                    captured,
                    DownloadStatus.Queued,
                    token
                );
                if (committed)
                    RecordQueued(child, status, captured + 1);
                if (outcome.IsCancelledOrFailed)
                    return outcome;
            }
            return Result.Ok();
        }

        // Start the download task depending on the phase.
        switch (nextDownloadTask.DownloadTaskPhase)
        {
            case DownloadTaskPhase.None:
            case DownloadTaskPhase.Downloading:
                if (!multipart && waiting is not null)
                {
                    var queued = await QueueWaitingTasksAsync(waiting, cancellationToken);
                    if (queued.IsCancelledOrFailed)
                        return (await RestoreQueuedTasks(queuedWaitingTasks, queued)).LogIfFailed();
                }

                if (resume)
                {
                    var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                        nextDownloadTaskKey,
                        previousStatus,
                        revision,
                        DownloadStatus.Queued,
                        cancellationToken
                    );
                    if (!committed || outcome.IsCancelledOrFailed)
                    {
                        if (committed)
                            RecordQueued(nextDownloadTaskKey, previousStatus, revision + 1);
                        var failure = outcome.IsCancelledOrFailed
                            ? outcome
                            : ResultExtensions.TaskIsCancelled(nameof(StartDownloadTaskCommand));
                        return (await RestoreQueuedTasks(queuedWaitingTasks, failure)).LogIfFailed();
                    }
                    revision++;
                }

                var expectedStatus = resume ? DownloadStatus.Queued : previousStatus;
                var startResult = await Result.Try(async Task<Result> () =>
                {
                    if (await _downloadTaskScheduler.IsDownloading(nextDownloadTaskKey, cancellationToken))
                        return Result.Ok().WithSuccess(new DownloadJobAlreadyActive());

                    if (
                        await _dbContext.GetDownloadStatusAsync(nextDownloadTaskKey) != expectedStatus
                        || _downloadTaskUpdateDispatcher.GetLifecycleRevision(nextDownloadTaskKey.Id) != revision
                    )
                        return ResultExtensions.TaskIsCancelled(nameof(StartDownloadTaskCommand));

                    return await _downloadTaskScheduler.StartDownloadTaskJob(nextDownloadTaskKey, cancellationToken);
                });
                if (startResult.IsCancelledOrFailed)
                {
                    if (resume)
                        RecordQueued(nextDownloadTaskKey, previousStatus, revision);
                    return (await RestoreQueuedTasks(queuedWaitingTasks, startResult)).LogIfFailed();
                }

                // A job already owned by Quartz must not be rolled back by this request.
                var alreadyDownloading = startResult.Successes.Any(x => x is DownloadJobAlreadyActive);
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
                            var current = await _dbContext.GetDownloadStatusAsync(nextDownloadTaskKey);
                            if (
                                current != DownloadStatus.Downloading
                                && (
                                    current != expectedStatus
                                    || _downloadTaskUpdateDispatcher.GetLifecycleRevision(nextDownloadTaskKey.Id)
                                        != revision
                                )
                            )
                                return ResultExtensions.TaskIsCancelled(nameof(StartDownloadTaskCommand));

                            var pauseResult = await _commandExecutor.Send(
                                new PauseDownloadTaskCommand(downloadKey.Id) { DownloadOnly = true },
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
                            previousStatus,
                            resume ? revision : null,
                            queuedWaitingTasks
                        );
                        return Result.Merge(handoffResult, cleanupResult).LogIfFailed();
                    }
                }

                // A concurrent queue check must not start another part before the handoff succeeds.
                if (multipart && waiting is not null)
                {
                    var queueResult = await QueueWaitingTasksAsync(waiting, CancellationToken.None);
                    if (queueResult.IsCancelledOrFailed)
                    {
                        if (alreadyDownloading)
                            return (await RestoreQueuedTasks(queuedWaitingTasks, queueResult)).LogIfFailed();

                        var cleanupResult = await UndoFailedHandoff(
                            nextDownloadTaskKey,
                            previousStatus,
                            revision,
                            queuedWaitingTasks
                        );
                        return Result.Merge(queueResult, cleanupResult).LogIfFailed();
                    }
                }

                break;

            case DownloadTaskPhase.FileTransfer:
                long? resumeRevision = previousStatus == DownloadStatus.MovePaused ? revision : null;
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

        return Result.Ok();
    }

    private async Task<Result> RestoreQueuedTasks(
        List<(DownloadTaskKey Key, DownloadStatus Status, long QueuedRevision)>? tasks,
        Result result
    )
    {
        if (tasks is null)
            return result;

        foreach (var (key, status, queuedRevision) in tasks)
        {
            var (_, restore) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                key,
                DownloadStatus.Queued,
                queuedRevision,
                status,
                CancellationToken.None
            );
            if (restore.IsCancelledOrFailed)
                result = Result.Merge(result, restore);
        }

        return result;
    }

    private async Task<Result> UndoFailedHandoff(
        DownloadTaskKey startedKey,
        DownloadStatus previousStatus,
        long? queuedRevision,
        List<(DownloadTaskKey Key, DownloadStatus Status, long QueuedRevision)>? queuedWaitingTasks
    )
    {
        // Request cancellation must not prevent stopping the job that this request just started.
        using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var stopResult = await Result.Try(async Task<Result> () =>
        {
            if (!await _downloadTaskScheduler.IsDownloading(startedKey, cleanupTimeout.Token))
                return Result.Ok();

            var stop = await _downloadTaskScheduler.StopDownloadTaskJob(startedKey, cleanupTimeout.Token);
            return stop.Reasons is [QuartzJobNotScheduledError] ? Result.Ok() : stop;
        });
        if (stopResult.IsCancelledOrFailed)
            return await RestoreQueuedTasks(queuedWaitingTasks, stopResult);

        var restoreResult = await Result.Try(async Task<Result> () =>
        {
            var current = await _dbContext.GetDownloadStatusAsync(startedKey);
            // Admission is still held: only our stopped job could have advanced to Downloading, including progress resets.
            var revision = current switch
            {
                DownloadStatus.Queued => queuedRevision,
                DownloadStatus.Downloading when previousStatus != DownloadStatus.Downloading =>
                    _downloadTaskUpdateDispatcher.GetLifecycleRevision(startedKey.Id),
                _ => null,
            };
            if (current is null || revision is null)
                return Result.Ok();

            // A Downloading attempt may have written partial bytes; preserve them as Paused rather than raw Stopped.
            var restoreStatus =
                current == DownloadStatus.Downloading && previousStatus == DownloadStatus.Stopped
                    ? DownloadStatus.Paused
                    : previousStatus;

            var (_, restore) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                startedKey,
                current.Value,
                revision.Value,
                restoreStatus,
                CancellationToken.None
            );
            return restore;
        });

        return await RestoreQueuedTasks(queuedWaitingTasks, restoreResult);
    }
}
