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
            // A second Stop on an explicitly selected child would also remove its plain file.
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
                    new DeleteDownloadTaskFilesCommand(cleanup) { PartialOnly = true },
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
                var unique = new Dictionary<string, DownloadTaskFileBase>(StringComparer.OrdinalIgnoreCase);
                var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    if (
                        !statuses.Contains(file.DownloadStatus)
                        || !Path.IsPathFullyQualified(file.DirectoryMeta.DownloadRootPath)
                        || string.IsNullOrEmpty(file.DownloadDirectory)
                        || string.IsNullOrWhiteSpace(file.FileName)
                        || Path.GetFileName(file.FileName) != file.FileName
                    )
                        continue;
                    if (file.DownloadStatus != DownloadStatus.Stopped)
                    {
                        var category = Path.GetFullPath(
                            file.DirectoryMeta.GetDownloadCategoryDirectory(file.DownloadTaskType)
                        );
                        var current = Path.GetFullPath(file.DownloadFilePath);
                        var legacy = Path.GetFullPath(file.GetLegacyPartialPath());
                        var saved = file.DirectDownloadSnapshot is { Chunks.Count: > 0 } snapshot
                            ? Path.GetFullPath(snapshot.FileName + snapshot.DownloadingFileExtension)
                            : null;
                        AddSource(current);
                        if (legacy != current)
                            AddSource(legacy);

                        void AddSource(string path)
                        {
                            if (
                                path.StartsWith(category + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                && (saved is null || saved == path)
                            )
                                AddCandidate(path);
                        }
                    }

                    // If unlinking staging failed after removing the source, a retry sees a stopped row.
                    if (
                        file.DownloadStatus
                            is DownloadStatus.MovePaused
                                or DownloadStatus.AutoMovePaused
                                or DownloadStatus.Stopped
                        && Path.IsPathFullyQualified(file.DirectoryMeta.DestinationRootPath)
                    )
                    {
                        var root = Path.GetFullPath(file.DirectoryMeta.DestinationRootPath);
                        if (!Path.EndsInDirectorySeparator(root))
                            root += Path.DirectorySeparatorChar;
                        var stage = Path.GetFullPath(
                            MoveFileWithResumeCommandHandler.GetStagingPath(file.DestinationFilePath, file.Id)
                        );
                        if (stage.StartsWith(root, StringComparison.Ordinal))
                            AddCandidate(stage);
                    }

                    void AddCandidate(string path)
                    {
                        if (!unique.TryAdd(path, file))
                            shared.Add(path);
                    }
                }
                if (unique.Count == 0)
                    return;

                await ProtectOwners(db.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData);
                await ProtectOwners(db.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData);
                await ProtectOwners(db.DownloadTaskMovieFile, DownloadTaskType.MovieData);
                await ProtectOwners(db.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData);
                await ProtectOwners(db.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset);
                var reset = new HashSet<Guid>();
                foreach (var (path, file) in unique)
                {
                    if (shared.Contains(path))
                        continue;
                    using var reservation = _outputs.TryReservePartial(path);
                    if (reservation is null || !_file.Exists(path))
                        continue;
                    if (file.DownloadStatus != DownloadStatus.Stopped && reset.Add(file.Id))
                        await db.ResetDownloadTaskProgress(file.ToKey(), DownloadStatus.Stopped, token);
                    _file.Delete(path);
                    removed.Add((file, path));
                }

                async Task ProtectOwners<T>(IQueryable<T> query, DownloadTaskType type)
                    where T : DownloadTaskFileBase
                {
                    var owners = await query
                        .IgnoreQueryFilters()
                        .Select(x => new
                        {
                            x.Id,
                            x.DirectoryMeta,
                            x.FileName,
                            x.DirectDownloadSnapshot,
                        })
                        .ToListAsync(token);
                    foreach (var owner in owners)
                    {
                        var directory = owner.DirectoryMeta.GetDownloadDirectory(type);
                        if (!string.IsNullOrEmpty(directory))
                        {
                            Protect(Path.Combine(directory, owner.FileName));
                            if (owner.FileName.TryClampDownloadFileName(directory) is { } name)
                            {
                                var plain = Path.Combine(directory, name);
                                Protect(plain);
                                var partial = Path.GetFullPath(plain + FilePathExtensions.TempDownloadFileSuffix);
                                if (unique.TryGetValue(partial, out var currentOwner) && currentOwner.Id != owner.Id)
                                    shared.Add(partial);
                            }
                            var legacy = Path.GetFullPath(
                                Path.Combine(
                                    directory,
                                    Path.GetFileName(owner.FileName) + FilePathExtensions.TempDownloadFileSuffix
                                )
                            );
                            if (unique.TryGetValue(legacy, out var selected) && selected.Id != owner.Id)
                                shared.Add(legacy);
                        }
                        var destination = owner.DirectoryMeta.GetDestinationDirectory(type);
                        if (!string.IsNullOrEmpty(destination))
                        {
                            Protect(Path.Combine(destination, owner.FileName));
                            if (owner.FileName.TryClampDownloadFileName(destination) is { } destinationName)
                                Protect(Path.Combine(destination, destinationName));
                        }
                        if (owner.DirectDownloadSnapshot is { } snapshot && !string.IsNullOrEmpty(snapshot.FileName))
                        {
                            Protect(snapshot.FileName);
                            var saved = Path.GetFullPath(snapshot.FileName + snapshot.DownloadingFileExtension);
                            if (unique.TryGetValue(saved, out var selected) && selected.Id != owner.Id)
                                shared.Add(saved);
                        }
                    }
                }

                void Protect(string path)
                {
                    var normalized = Path.GetFullPath(path);
                    if (unique.ContainsKey(normalized))
                        shared.Add(normalized);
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
