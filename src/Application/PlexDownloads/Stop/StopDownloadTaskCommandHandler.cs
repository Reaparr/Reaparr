namespace Reaparr.Application;

public class StopDownloadTaskCommandValidator : AbstractValidator<StopDownloadTaskCommand>
{
    public StopDownloadTaskCommandValidator()
    {
        RuleFor(x => x.DownloadTaskGuid).NotEmpty();
    }
}

public class StopDownloadTaskCommandHandler : ICommandHandler<StopDownloadTaskCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IDownloadTaskScheduler _downloadTaskScheduler;
    private readonly IMoveDownloadFileScheduler _moveDownloadFileScheduler;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;
    private readonly DownloadAdmission _admission;
    private readonly DownloadOutputPaths _outputs;

    public StopDownloadTaskCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        ICommandExecutor commandExecutor,
        IDownloadTaskScheduler downloadTaskScheduler,
        IMoveDownloadFileScheduler moveDownloadFileScheduler,
        IMoveDownloadFileQueue moveDownloadFileQueue,
        DownloadAdmission admission,
        DownloadOutputPaths outputs
    )
    {
        _log = log.ForContext<StopDownloadTaskCommandHandler>();
        _dbContext = dbContext;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _commandExecutor = commandExecutor;
        _downloadTaskScheduler = downloadTaskScheduler;
        _moveDownloadFileScheduler = moveDownloadFileScheduler;
        _moveDownloadFileQueue = moveDownloadFileQueue;
        _admission = admission;
        _outputs = outputs;
    }

    public async Task<Result> ExecuteAsync(StopDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        // Completed downloads can outlive an enabled library and still need to be stopped before deletion.
        var selection = await _dbContext.GetDownloadTaskAsync(
            command.DownloadTaskGuid,
            command.ResolvedKey?.Type ?? DownloadTaskType.None,
            includeDisabledLibraries: true,
            cancellationToken
        );
        if (selection is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogError();

        using var deferred = _admission.DeferQueue(selection.PlexServerId);
        var continueMoveQueue = false;
        var moveDeferred = _admission.DeferMoveQueue(() => continueMoveQueue = true);
        try
        {
            var drained = await _admission.DrainQueueAdmissionAsync(selection.PlexServerId, cancellationToken);
            if (drained.IsCancelledOrFailed)
                return drained.LogIfFailed();
            var moveDrained = await _admission.DrainMoveQueueAdmissionAsync(cancellationToken);
            if (moveDrained.IsCancelledOrFailed)
                return moveDrained.LogIfFailed();
            var downloadTasks = selection.GetDownloadableChildTaskKeys();
            if (command.SelectedDescendantIds is { } selected)
                downloadTasks.RemoveAll(x => !selected.Contains(x.Id));
            var group = selection.DownloadTaskType.IsParent();
            var filesById = (
                await _dbContext.GetDownloadTaskFilesAsync(
                    downloadTasks,
                    includeDisabledLibraries: true,
                    cancellationToken
                )
            ).ToDictionary(
                x => x.Id,
                x =>
                    (
                        File: x,
                        RestartRevision: group && x.DownloadStatus == DownloadStatus.Restarting
                            ? _downloadTaskUpdateDispatcher.GetLifecycleRevision(x.Id)
                            : (long?)null
                    )
            );
            (DownloadTaskKey Key, long Revision, bool Move)? interrupted = null;
            async Task<Result> FinishAsync(Result result)
            {
                if (interrupted is { } stopped && result.IsCancelledOrFailed)
                {
                    // A failed cleanup must not strand an interrupted worker or restart its cancelled trigger.
                    var status = await _dbContext.GetDownloadStatusAsync(stopped.Key);
                    var needsPause = stopped.Move
                        ? status
                            is DownloadStatus.Moving
                                or DownloadStatus.DownloadFinished
                                or DownloadStatus.AutoMovePaused
                        : status is DownloadStatus.Downloading or DownloadStatus.Queued or DownloadStatus.AutoPaused;
                    if (needsPause && status is { } current)
                    {
                        var (_, pause) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                            stopped.Key,
                            current,
                            stopped.Revision,
                            stopped.Move ? DownloadStatus.MovePaused : DownloadStatus.Paused,
                            CancellationToken.None
                        );
                        if (pause.IsCancelledOrFailed)
                            result = Result.Merge(result, pause.LogIfFailed());
                    }
                }

                return result;
            }

            foreach (var downloadTaskKey in downloadTasks)
            {
                if (!filesById.TryGetValue(downloadTaskKey.Id, out var selectedFile))
                {
                    ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogError();
                    continue;
                }

                var downloadTask = selectedFile.File;
                interrupted = null;
                var downloadProbe = await Result.Try(() =>
                    _downloadTaskScheduler.IsDownloading(downloadTaskKey, cancellationToken)
                );
                if (downloadProbe.IsCancelledOrFailed)
                    return await FinishAsync(downloadProbe.ToResult().LogIfFailed());
                var isDownloading = downloadProbe.Value;
                if (isDownloading)
                {
                    var stopResult = await _downloadTaskScheduler.StopDownloadTaskJob(
                        downloadTaskKey,
                        cancellationToken,
                        completeAfterInterrupt: true
                    );
                    if (stopResult.IsCancelledOrFailed && stopResult.Reasons is not [QuartzJobNotScheduledError])
                        return await FinishAsync(stopResult.LogIfFailed());

                    _admission.Recheck(selection.PlexServerId);
                    interrupted = (
                        downloadTaskKey,
                        _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id),
                        false
                    );
                    if (cancellationToken.IsCancellationRequested)
                        return await FinishAsync(
                            ResultExtensions.TaskIsCancelled(nameof(StopDownloadTaskCommand)).LogIfFailed()
                        );
                }

                // A download can hand off to a move while Stop is waiting for its job to finish.
                var moveProbe = await Result.Try(() =>
                    _moveDownloadFileScheduler.IsDownloadFileMoving(downloadTaskKey, cancellationToken)
                );
                if (moveProbe.IsCancelledOrFailed)
                    return await FinishAsync(moveProbe.ToResult().LogIfFailed());
                var isMoving = moveProbe.Value;
                if (group && !isDownloading && !isMoving)
                {
                    // A restart has already cleaned up the previous download and has no job during source refresh.
                    if (selectedFile.RestartRevision is { } revision)
                    {
                        var (_, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                            downloadTaskKey,
                            DownloadStatus.Restarting,
                            revision,
                            DownloadStatus.Stopped,
                            cancellationToken
                        );
                        if (outcome.IsCancelledOrFailed)
                            return await FinishAsync(outcome.LogIfFailed());
                        continue;
                    }

                    await _dbContext.CreateDownloadClientLog(
                        downloadTaskKey,
                        NotificationLevel.Debug,
                        downloadTask.DownloadStatus,
                        $"Stop requested but skipped because task is not active (status: {downloadTask.DownloadStatus})"
                    );
                    continue;
                }

                _log.Here().Information("Stopping {DownloadTaskFullTitle}", downloadTask.FullTitle);
                if (isMoving)
                {
                    var stopMoveResult = await Result.Try(() =>
                        _moveDownloadFileScheduler.StopMoveDownloadFileJob(downloadTaskKey, cancellationToken)
                    );
                    if (
                        stopMoveResult.IsCancelledOrFailed && stopMoveResult.Reasons is not [QuartzJobNotScheduledError]
                    )
                        return await FinishAsync(stopMoveResult.LogIfFailed());

                    continueMoveQueue = true;
                    interrupted = (
                        downloadTaskKey,
                        _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id),
                        true
                    );
                    if (cancellationToken.IsCancellationRequested)
                        return await FinishAsync(
                            ResultExtensions.TaskIsCancelled(nameof(StopDownloadTaskCommand)).LogIfFailed()
                        );
                }

                // The job can write bytes or finish a rename while Stop waits for cancellation.
                IQueryable<DownloadTaskFileBase> files = downloadTaskKey.Type switch
                {
                    DownloadTaskType.MovieData => _dbContext.DownloadTaskMovieFile,
                    DownloadTaskType.EpisodeData => _dbContext.DownloadTaskTvShowEpisodeFile,
                    DownloadTaskType.PhotoAsset => _dbContext.DownloadTaskPhotoImageFiles,
                    DownloadTaskType.MusicTrackData => _dbContext.DownloadTaskMusicTrackFiles,
                    DownloadTaskType.OtherVideoData => _dbContext.DownloadTaskOtherVideoFiles,
                    _ => throw new InvalidOperationException($"Unexpected download file type: {downloadTaskKey.Type}"),
                };
                var cleanupRevision = command.RequireCleanRestart
                    ? _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id)
                    : 0;
                var current = await files
                    .Where(x => x.Id == downloadTaskKey.Id)
                    .Select(x => new
                    {
                        x.DownloadStatus,
                        x.DataReceived,
                        RestartFile = command.RequireCleanRestart ? x : null,
                    })
                    .FirstOrDefaultAsync(CancellationToken.None);
                if (current is null)
                    continue;
                var status = current.DownloadStatus;
                if (!isDownloading && status is DownloadStatus.Downloading or DownloadStatus.AutoPaused)
                    _admission.Recheck(selection.PlexServerId);
                var deleteFiles =
                    command.DeleteFiles
                    && (
                        command.DeleteCompletedFile
                        || status is not (DownloadStatus.Completed or DownloadStatus.MoveFinished)
                    );
                if (deleteFiles)
                {
                    _log.Here()
                        .Debug(
                            "Deleting partially downloaded files of {DownloadTaskFullTitle}",
                            downloadTask.FullTitle
                        );

                    var deleteFilesResult = await _commandExecutor.Send(
                        new DeleteDownloadTaskFilesCommand([downloadTaskKey])
                        {
                            PartialsOnly = command.PartialsOnly,
                            SkipCompletedFiles = !command.DeleteCompletedFile,
                            // A previous Stop resets completion evidence, even if a subsequent restart lost its source.
                            PreservePlainFile =
                                !command.DeleteCompletedFile
                                && (
                                    status
                                        is DownloadStatus.Stopped
                                            or DownloadStatus.SourceUnavailable
                                            or DownloadStatus.Restarting
                                    || (
                                        current.DataReceived == 0
                                        // Cancellation during URL lookup can pause a queued restart before any write.
                                        && (
                                            !isDownloading
                                            || status == DownloadStatus.Queued
                                            || downloadTask.DownloadStatus == DownloadStatus.Queued
                                        )
                                        && status.ToDownloadTaskPhase() != DownloadTaskPhase.FileTransfer
                                    )
                                ),
                        },
                        cancellationToken
                    );
                    // Cleanup reconciles lost resume data even if a later unlink fails.
                    var reconciled =
                        status != DownloadStatus.Stopped
                        && await _dbContext.GetDownloadStatusAsync(downloadTaskKey) == DownloadStatus.Stopped;
                    if (reconciled)
                    {
                        interrupted = null;
                        continueMoveQueue |= status.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer;
                    }
                    if (current.RestartFile is { } original && !deleteFilesResult.IsCancelled)
                    {
                        // Check the original name and saved ranges before a restart can replace either one.
                        // Retained and same-root downloads intentionally keep a plain file in the download directory.
                        var checkPlain =
                            !original.DirectoryMeta.KeepCompletedInDownloadFolder
                            && !DownloadOutputPaths.SameRoot(
                                original.DirectoryMeta.DownloadRootPath,
                                original.DirectoryMeta.DestinationRootPath
                            );
                        var clean = deleteFilesResult.IsFailed
                            ? deleteFilesResult
                            : Result.Try(() => _outputs.CheckForArtifacts(original, includePlain: checkPlain));
                        if (clean.IsFailed)
                        {
                            // A concurrent Stop can also produce Stopped. Only follow our own reset's revision.
                            var reset = deleteFilesResult
                                .Successes.OfType<ReconciledDownloadProgress>()
                                .FirstOrDefault(x => x.TaskId == original.Id);
                            if (reset is not null)
                            {
                                original.DownloadStatus = DownloadStatus.Stopped;
                                if (reset.RevisionAdvanced)
                                    cleanupRevision++;
                            }
                            original.DirectoryMeta.RestartCleanupRequired = true;
                            var marked = false;
                            var mark = await _dbContext.ExecuteTransactionOnceAsync(
                                async (db, token) =>
                                {
                                    if (
                                        _downloadTaskUpdateDispatcher.GetLifecycleRevision(original.Id)
                                        == cleanupRevision
                                    )
                                        marked = await db.UpdateDownloadTaskDirectoryAsync(original, token) == 1;
                                },
                                CancellationToken.None
                            );
                            if (mark.IsCancelledOrFailed)
                                return await FinishAsync(Result.Merge(clean, mark.LogIfFailed()));
                            if (!marked)
                                return await FinishAsync(clean.LogIfFailed());
                            var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                                downloadTaskKey,
                                original.DownloadStatus,
                                cleanupRevision,
                                DownloadStatus.StorageError,
                                CancellationToken.None,
                                clean
                            );
                            if (committed)
                                interrupted = null;
                            outcome.LogIfFailed();
                            return await FinishAsync(clean.LogIfFailed());
                        }
                    }
                    if (deleteFilesResult.IsCancelledOrFailed)
                        return await FinishAsync(deleteFilesResult.LogIfFailed());
                    if (reconciled)
                        continue;
                }

                _log.Here()
                    .Debug(
                        "Resetting download progress for {Guid} ({DownloadTaskFileName})",
                        downloadTaskKey.Id,
                        downloadTask.FileName
                    );

                // An accepted interruption or completed unlink must reach the database even after disconnect.
                var settlementToken =
                    isDownloading || isMoving || deleteFiles ? CancellationToken.None : cancellationToken;
                var resetResult = await _dbContext.ResetDownloadTaskProgress(
                    downloadTaskKey,
                    DownloadStatus.Stopped,
                    settlementToken
                );
                if (resetResult.IsCancelledOrFailed)
                    return await FinishAsync(resetResult.LogIfFailed());
                interrupted = null;
                await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                    downloadTaskKey,
                    DownloadStatus.Stopped,
                    settlementToken
                );
                continueMoveQueue |= status.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer;
            }

            return await FinishAsync(Result.Ok());
        }
        finally
        {
            moveDeferred.Dispose();
            if (continueMoveQueue)
            {
                var queueResult = await Result.Try(() =>
                    _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(CancellationToken.None)
                );
                queueResult.LogIfFailed();
            }
        }
    }
}
