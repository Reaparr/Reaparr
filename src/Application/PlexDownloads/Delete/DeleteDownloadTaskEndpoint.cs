namespace Reaparr.Application;

public record DeleteDownloadTaskEndpointRequest
{
    [FromBody]
    public required List<Guid> DownloadTaskIds { get; init; }
}

public class DeleteDownloadTaskEndpointRequestValidator : Validator<DeleteDownloadTaskEndpointRequest>
{
    public DeleteDownloadTaskEndpointRequestValidator()
    {
        RuleFor(x => x.DownloadTaskIds).NotEmpty();
    }
}

public class DeleteDownloadTaskEndpoint : Endpoint<DeleteDownloadTaskEndpointRequest, BaseResultDTO>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;
    private readonly IFile _file;
    private readonly IDownloadTaskUpdateDispatcher _dispatcher;
    private readonly DownloadOutputPaths _outputs;
    private readonly IDownloadQueue _downloadQueue;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;

    public DeleteDownloadTaskEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry,
        IFile file,
        IDownloadTaskUpdateDispatcher dispatcher,
        DownloadOutputPaths outputs,
        IDownloadQueue downloadQueue,
        IMoveDownloadFileQueue moveDownloadFileQueue
    )
    {
        _log = log.ForContext<DeleteDownloadTaskEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
        _file = file;
        _dispatcher = dispatcher;
        _outputs = outputs;
        _downloadQueue = downloadQueue;
        _moveDownloadFileQueue = moveDownloadFileQueue;
    }

    public override void Configure()
    {
        Delete(ApiRoutes.DownloadController + "/delete");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(DeleteDownloadTaskEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);

        // Resolve keys upfront for stop handling and to avoid sending an empty delete command.
        var keys = await _dbContext.GetDownloadTaskKeysAsync(req.DownloadTaskIds, ct);
        if (keys.Count == 0)
        {
            var noOpResult = Result.Ok();
            _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, noOpResult);
            await Send.FluentResult(noOpResult, ct);
            return;
        }

        using var deferred = _downloadQueue.DeferChecks(keys.Select(x => x.PlexServerId));
        await using var moveDeferred = _moveDownloadFileQueue.DeferChecks();
        var descendants = new HashSet<Guid>();
        var selectedFiles = new List<DownloadTaskKey>();
        var expanded = new HashSet<Guid>();
        foreach (var parent in keys.Where(x => !x.Type.IsDownloadable()))
        {
            if (descendants.Contains(parent.Id))
                continue;
            var tree = await _dbContext.GetDownloadTaskAsync(
                parent.Id,
                parent.Type,
                includeDisabledLibraries: true,
                ct
            );
            expanded.Add(parent.Id);
            if (tree is not null)
                CollectChildren(tree, descendants, selectedFiles);
        }

        var photoIds = selectedFiles.Where(x => x.Type == DownloadTaskType.PhotoAsset).Select(x => x.Id).ToHashSet();
        foreach (var key in keys)
        {
            // The parent already covers explicitly selected children.
            if (descendants.Contains(key.Id))
                continue;
            var photo = key.Type is DownloadTaskType.PhotoFolder or DownloadTaskType.PhotoAsset;
            if (key.Type == DownloadTaskType.PhotoAsset)
                photoIds.Add(key.Id);

            // Pause also settles waiting folder children and keeps their resume data if file cleanup fails.
            var stopResult = photo
                ? await _commandExecutor.Send(
                    new PauseDownloadTaskCommand(key.Id)
                    {
                        SelectedDescendantIds = key.Type == DownloadTaskType.PhotoFolder ? photoIds : null,
                    },
                    ct
                )
                : await _commandExecutor.Send(
                    new StopDownloadTaskCommand(key)
                    {
                        PartialsOnly = true,
                        SelectedDescendantIds = expanded.Contains(key.Id) ? descendants : null,
                    },
                    ct
                );
            if (stopResult.IsCancelledOrFailed)
            {
                _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, stopResult);
                await Send.FluentResult(stopResult, ct);
                return;
            }
        }

        // Different destinations can share a staging path. Clean them together after all stops have settled.
        if (photoIds.Count > 0)
        {
            var photoIdArray = photoIds.ToArray();
            var photos = await _dbContext
                .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
                .Where(x => EF.Parameter(photoIdArray).Contains(x.Id))
                .Select(x => new
                {
                    x.DownloadStatus,
                    Key = new DownloadTaskKey
                    {
                        Id = x.Id,
                        Type = DownloadTaskType.PhotoAsset,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                    },
                })
                .ToListAsync(ct);
            if (
                photos.Count != photoIds.Count
                || photos.Exists(x =>
                    x.DownloadStatus
                        is not (
                            DownloadStatus.Completed
                            or DownloadStatus.MoveFinished
                            or DownloadStatus.Paused
                            or DownloadStatus.MovePaused
                        )
                )
            )
            {
                var failure = Result.Fail("Not all selected photos could be paused for deletion.").LogError();
                _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, failure);
                await Send.FluentResult(failure, ct);
                return;
            }
            var cleanup = photos
                .Where(x => x.DownloadStatus is DownloadStatus.Paused or DownloadStatus.MovePaused)
                .Select(x => x.Key)
                .ToList();
            if (cleanup.Count > 0)
            {
                var cleanupResult = await _commandExecutor.Send(
                    new DeleteDownloadTaskFilesCommand(cleanup) { PartialsOnly = true },
                    ct
                );
                if (cleanupResult.IsCancelledOrFailed)
                {
                    _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, cleanupResult);
                    await Send.FluentResult(cleanupResult, ct);
                    return;
                }
            }
        }

        // Stop handles individual titles and photo cleanup ran above. Only grouped selections skip idle parts.
        if (keys.Any(x => x.Type.IsParent() && x.Type != DownloadTaskType.PhotoFolder))
        {
            var cleanup = await DeleteIdlePartials(
                selectedFiles.FindAll(x => x.Type is DownloadTaskType.EpisodeData or DownloadTaskType.MusicTrackData),
                ct
            );
            if (cleanup.IsCancelledOrFailed)
            {
                _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, cleanup);
                await Send.FluentResult(cleanup, ct);
                return;
            }
        }

        // Delete only the observed leaves. Orphan pruning keeps a parent if another request added a child.
        var deleteKeys =
            expanded.Count == 0 ? keys : keys.Where(x => !descendants.Contains(x.Id)).Concat(selectedFiles).ToList();
        var deleteResult = await _commandExecutor.Send(
            new DeleteDownloadTasksByKeyCommand(deleteKeys)
            {
                PruneOnlyParentIds = expanded.Count == 0 ? null : expanded,
            },
            ct
        );

        _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, deleteResult);
        await Send.FluentResult(deleteResult, ct);
    }

    private static void CollectChildren(
        DownloadTaskGeneric parent,
        HashSet<Guid> descendants,
        List<DownloadTaskKey> files
    )
    {
        foreach (var child in parent.Children)
        {
            if (!descendants.Add(child.Id))
                continue;
            if (child.IsDownloadable)
                files.Add(child.ToKey());
            else
                CollectChildren(child, descendants, files);
        }
    }

    private async Task<Result> DeleteIdlePartials(List<DownloadTaskKey> selectedFiles, CancellationToken ct)
    {
        if (selectedFiles.Count == 0)
            return Result.Ok();

        // A concurrent manual Start or transfer can activate a selected child after Stop finishes.
        var active = await _dbContext.GetDownloadTaskKeysByStatusAsync(
            selectedFiles,
            [DownloadStatus.Downloading, DownloadStatus.Moving],
            ct
        );
        if (active.Count > 0)
            return Result
                .Fail("Cannot delete download tasks while a download or file transfer is still active.")
                .LogError();

        var statuses = DownloadOutputPaths.IdlePartialStatuses;
        var candidates = await _dbContext.GetDownloadTaskKeysByStatusAsync(selectedFiles, statuses, ct);
        if (candidates.Count == 0)
            return Result.Ok();

        // Compute ownership outside the SQLite write lock so scans never stall unrelated writes.
        var files = await _dbContext.GetDownloadTaskFilesAsync(candidates, includeDisabledLibraries: true, ct);
        files.RemoveAll(x => !statuses.Contains(x.DownloadStatus));
        var partials = await _outputs.GetOwnedPartialsAsync(_dbContext, files, ct);
        if (partials.Count == 0)
            return Result.Ok();

        var notified = new HashSet<DownloadTaskKey>();
        var result = Result.Ok();
        foreach (var group in partials.GroupBy(pair => pair.Value.Id))
        {
            var file = group.First().Value;
            var key = file.ToKey();
            var paths = group.Select(pair => pair.Key).ToList();
            var reservations = new System.Reactive.Disposables.CompositeDisposable();
            var existingPaths = new List<string>(paths.Count);
            try
            {
                foreach (var path in paths)
                {
                    var reservation = _outputs.TryReservePartial(path);
                    if (reservation is null)
                        continue;
                    if (!_file.Exists(path))
                    {
                        reservation.Dispose();
                        continue;
                    }
                    reservations.Add(reservation);
                    existingPaths.Add(path);
                }

                if (existingPaths.Count == 0)
                    continue;

                var removed = new List<string>(existingPaths.Count);
                // Keep the write transaction scoped to one file; never replay an unlink on a DB retry.
                var transaction = await _dbContext.ExecuteTransactionOnceAsync(
                    async (db, token) =>
                    {
                        var current = await db.GetDownloadStatusAsync(key);
                        if (current is null || !statuses.Contains(current.Value))
                            return;

                        if (current.Value != DownloadStatus.Stopped)
                            await db.ResetDownloadTaskProgress(key, DownloadStatus.Stopped, token);
                        foreach (var path in existingPaths)
                        {
                            _file.Delete(path);
                            removed.Add(path);
                        }
                    },
                    CancellationToken.None
                );

                if (transaction.IsCancelledOrFailed && removed.Count > 0)
                {
                    // A database rollback cannot undo an unlink. Reconcile only if the row still matches.
                    var recovery = await _dbContext.ExecuteTransactionOnceAsync(
                        async (db, token) =>
                        {
                            var current = (
                                await db.GetDownloadTaskFilesAsync([key], includeDisabledLibraries: true, token)
                            ).FirstOrDefault();
                            if (
                                current is null
                                || current.DownloadStatus != file.DownloadStatus
                                || current.DownloadFilePath != file.DownloadFilePath
                                || current.GetLegacyPartialPath() != file.GetLegacyPartialPath()
                                || current.DestinationDirectory != file.DestinationDirectory
                                || current.DataReceived != file.DataReceived
                                || current.PlexApiPartId != file.PlexApiPartId
                                || removed.All(path => _file.Exists(path))
                            )
                                return;

                            // If only the stage was unlinked, the complete source still belongs to this move.
                            // Keeping the paused/error state lets a second Delete clean it up after the lock clears.
                            if (
                                current.DownloadTaskPhase == DownloadTaskPhase.FileTransfer
                                && removed.All(path => path != Path.GetFullPath(current.DownloadFilePath))
                                && _file.Exists(current.DownloadFilePath)
                            )
                                return;
                            await db.ResetDownloadTaskProgress(key, DownloadStatus.Stopped, token);
                        },
                        CancellationToken.None
                    );
                    if (recovery.IsCancelledOrFailed)
                        transaction = Result.Merge(transaction, recovery);
                }

                if (removed.Count > 0)
                    notified.Add(key);

                if (transaction.IsCancelledOrFailed)
                {
                    result = transaction.LogIfFailed();
                    break;
                }
            }
            finally
            {
                reservations.Dispose();
            }
        }

        foreach (var key in notified)
        {
            await _dbContext.DetermineDownloadStatus(key, CancellationToken.None);
            _dispatcher.NotifyFileTransferProgress(key);
        }

        return result;
    }
}
