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

    public DeleteDownloadTaskEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry,
        IFile file,
        IDownloadTaskUpdateDispatcher dispatcher,
        DownloadOutputPaths outputs
    )
    {
        _log = log.ForContext<DeleteDownloadTaskEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
        _file = file;
        _dispatcher = dispatcher;
        _outputs = outputs;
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
            var photos = await _dbContext
                .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
                .Where(x => photoIds.Contains(x.Id))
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
            var cleanup = await DeletePausedPartials(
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

    private async Task<Result> DeletePausedPartials(List<DownloadTaskKey> selectedFiles, CancellationToken ct)
    {
        DownloadStatus[] statuses =
        [
            DownloadStatus.Paused,
            DownloadStatus.AutoPaused,
            DownloadStatus.MovePaused,
            DownloadStatus.AutoMovePaused,
            DownloadStatus.MoveError,
            DownloadStatus.Stopped,
        ];
        var candidates = await _dbContext.GetDownloadTaskKeysByStatusAsync(selectedFiles, statuses, ct);
        if (candidates.Count == 0)
            return Result.Ok();

        var removed = new List<(DownloadTaskFileBase File, string Path)>();
        // Serialize the ownership check with queue changes. Never replay a filesystem operation on a DB retry.
        var transaction = await _dbContext.ExecuteTransactionOnceAsync(
            async (db, token) =>
            {
                var files = await db.GetDownloadTaskFilesAsync(candidates, includeDisabledLibraries: true, token);
                files.RemoveAll(x => !statuses.Contains(x.DownloadStatus));
                var partials = await _outputs.GetOwnedPartialsAsync(db, files, token);
                var reset = new HashSet<Guid>();
                foreach (var (path, file) in partials)
                {
                    using var reservation = _outputs.TryReservePartial(path);
                    if (reservation is null || !_file.Exists(path))
                        continue;
                    if (file.DownloadStatus != DownloadStatus.Stopped && reset.Add(file.Id))
                        await db.ResetDownloadTaskProgress(file.ToKey(), DownloadStatus.Stopped, token);
                    _file.Delete(path);
                    removed.Add((file, path));
                }
            },
            CancellationToken.None
        );
        if (transaction.IsCancelledOrFailed && removed.Count > 0)
        {
            // A database rollback cannot undo an unlink. Reconcile only the original, still-paused files.
            var recovery = await _dbContext.ExecuteTransactionOnceAsync(
                async (db, token) =>
                {
                    var previous = removed.ToLookup(x => x.File.ToKey());
                    var remaining = await db.GetDownloadTaskFilesAsync(
                        previous.Select(group => group.Key).ToList(),
                        includeDisabledLibraries: true,
                        token
                    );
                    foreach (var current in remaining)
                    {
                        var key = current.ToKey();
                        var original = previous[key].First().File;
                        if (
                            current.DownloadStatus != original.DownloadStatus
                            || current.DownloadFilePath != original.DownloadFilePath
                            || current.GetLegacyPartialPath() != original.GetLegacyPartialPath()
                            || current.DestinationDirectory != original.DestinationDirectory
                            || current.DataReceived != original.DataReceived
                            || current.PlexApiPartId != original.PlexApiPartId
                            || previous[key].All(item => _file.Exists(item.Path))
                        )
                            continue;
                        // If only the stage was unlinked, the complete source still belongs to this move.
                        // Keeping the paused/error state lets a second Delete clean it up after the lock clears.
                        if (
                            current.DownloadTaskPhase == DownloadTaskPhase.FileTransfer
                            && previous[key].All(item => item.Path != Path.GetFullPath(current.DownloadFilePath))
                            && _file.Exists(current.DownloadFilePath)
                        )
                            continue;
                        await db.ResetDownloadTaskProgress(key, DownloadStatus.Stopped, token);
                    }
                },
                CancellationToken.None
            );
            if (recovery.IsCancelledOrFailed)
                return Result.Merge(transaction, recovery).LogIfFailed();
        }
        foreach (var key in removed.Select(item => item.File.ToKey()).Distinct())
        {
            await _dbContext.DetermineDownloadStatus(key, CancellationToken.None);
            _dispatcher.NotifyFileTransferProgress(key);
        }
        return transaction.LogIfFailed();
    }
}
