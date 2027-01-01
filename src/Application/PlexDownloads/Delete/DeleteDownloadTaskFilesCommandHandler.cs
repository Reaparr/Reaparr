namespace Reaparr.Application;

internal sealed class ReconciledDownloadProgress : Success
{
    public ReconciledDownloadProgress(Guid taskId, bool revisionAdvanced)
        : base("Removed backing file and reset progress")
    {
        TaskId = taskId;
        RevisionAdvanced = revisionAdvanced;
    }

    public Guid TaskId { get; }
    public bool RevisionAdvanced { get; }
}

public class DeleteDownloadTaskFilesCommandValidator : AbstractValidator<DeleteDownloadTaskFilesCommand>
{
    public DeleteDownloadTaskFilesCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Keys).NotEmpty();
    }
}

public class DeleteDownloadTaskFilesCommandHandler : ICommandHandler<DeleteDownloadTaskFilesCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IFile _file;
    private readonly IDirectory _directory;
    private readonly IPath _path;
    private readonly IDownloadTaskUpdateDispatcher _dispatcher;
    private readonly DownloadOutputPaths _outputs;

    public DeleteDownloadTaskFilesCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IFile file,
        IDirectory directory,
        IPath path,
        IDownloadTaskUpdateDispatcher dispatcher,
        DownloadOutputPaths outputs
    )
    {
        _log = log.ForContext<DeleteDownloadTaskFilesCommandHandler>();
        _dbContext = dbContext;
        _file = file;
        _directory = directory;
        _path = path;
        _dispatcher = dispatcher;
        _outputs = outputs;
    }

    public async Task<Result> ExecuteAsync(DeleteDownloadTaskFilesCommand command, CancellationToken cancellationToken)
    {
        var deleting = command.Keys.ToHashSet();
        var allFileTasks = await _dbContext.GetDownloadTaskFilesAsync(
            command.Keys,
            includeDisabledLibraries: true,
            cancellationToken
        );
        allFileTasks.RemoveAll(task =>
            !deleting.Contains(task.ToKey()) || string.IsNullOrEmpty(task.DownloadDirectory)
        );
        HashSet<string>? protectedPaths = null;
        HashSet<string>? removed = null;
        // Do not admit a resumed move between unlinking its staged output and resetting its offsets.
        using var reservations = new System.Reactive.Disposables.CompositeDisposable();
        var reservedPaths =
            allFileTasks.Count > 1 ? new HashSet<string>(PhotoDownloadSelector.DestinationPathComparer) : null;
        var deleteFileResult = await Result.Try(async Task<Result> () =>
        {
            // Reserve the batch before deciding which siblings still own bytes. A move can publish
            // its only completed copy between selection and acquisition of a shared source.
            var eligible = 0;
            HashSet<Guid>? firstCopyOnly = null;
            var skipCompleted = command.PartialsOnly || command.SkipCompletedFiles;
            for (var index = 0; index < allFileTasks.Count; index++)
            {
                var task = allFileTasks[index];
                if (skipCompleted && task.DownloadStatus is DownloadStatus.Completed or DownloadStatus.MoveFinished)
                    continue;
                var stagingPath = GetStagingPath(task, overwrite: true);
                var firstCopy = GetStagingPath(task, overwrite: false);
                var (lease, busy) = await _outputs.TryReserveCleanupAsync(
                    _dbContext,
                    task,
                    stagingPath,
                    cancellationToken,
                    deleting,
                    reservedPaths
                );
                if (busy)
                    return Result.Fail("Another operation owns the download files for {DownloadTaskId}", task.Id);
                // A sibling can own the source without owning this task's first copy.
                var hasSourceReservation = lease is not null;
                if (lease is null)
                {
                    if (firstCopy is null || !_file.Exists(firstCopy))
                        continue;
                    lease = _outputs.TryReservePartial(firstCopy);
                    if (lease is null)
                        return Result.Fail("Another operation owns the download files for {DownloadTaskId}", task.Id);
                }
                reservations.Add(lease);
                if (
                    skipCompleted
                    && await _dbContext.GetDownloadStatusAsync(task.ToKey())
                        is null
                            or DownloadStatus.Completed
                            or DownloadStatus.MoveFinished
                )
                    continue;
                if (!hasSourceReservation)
                    (firstCopyOnly ??= []).Add(task.Id);
                allFileTasks[eligible++] = task;
            }
            allFileTasks.RemoveRange(eligible, allFileTasks.Count - eligible);
            deleting.IntersectWith(allFileTasks.Select(x => x.ToKey()));
            var ownedPartials = command.PartialsOnly
                ? await _outputs.GetOwnedPartialsAsync(_dbContext, allFileTasks, cancellationToken, firstCopyOnly)
                : null;
            if (!command.PartialsOnly)
                protectedPaths = await GetOtherDownloadPathsAsync(allFileTasks, firstCopyOnly, cancellationToken);
            if (allFileTasks.Exists(HasResumeState))
                removed = new HashSet<string>(PhotoDownloadSelector.DestinationPathComparer);
            foreach (var task in allFileTasks)
            {
                var result = DeleteFileIfPresent(
                    task,
                    GetStagingPath(task, overwrite: true),
                    GetStagingPath(task, overwrite: false),
                    firstCopyOnly?.Contains(task.Id) != true,
                    ownedPartials,
                    protectedPaths,
                    removed,
                    command.PreservePlainFile
                );
                if (result.IsCancelledOrFailed)
                    return result;
            }
            return Result.Ok();
        });

        // A later file or directory can fail. Only invalidate offsets whose backing bytes were removed.
        if (removed is { Count: > 0 })
        {
            foreach (var task in allFileTasks)
            {
                if (!HasResumeState(task))
                    continue;
                var partial = _outputs.GetIdentity(task.DownloadFilePath);
                var staging = GetStagingPath(task, overwrite: true);
                var firstCopy = GetStagingPath(task, overwrite: false);
                var lostPlainSource =
                    HasSourceProgress(task)
                    && removed.Contains(partial.RemoveReapTempSuffix())
                    && (protectedPaths?.Contains(partial) == true || !_file.Exists(partial));
                if (
                    !removed.Contains(partial)
                    && !removed.Contains(_outputs.GetIdentity(task.GetLegacyPartialPath()))
                    && (staging is null || !removed.Contains(_outputs.GetIdentity(staging)))
                    && (firstCopy is null || !removed.Contains(_outputs.GetIdentity(firstCopy)))
                    && !lostPlainSource
                )
                    continue;
                // The current and pre-upgrade paths can coexist. Only one backs the saved ranges.
                if (
                    task.DownloadTaskPhase != DownloadTaskPhase.FileTransfer
                    && task.DirectDownloadSnapshot is { Chunks.Count: > 0, FileName.Length: > 0 } snapshot
                    && !removed.Contains(_outputs.GetIdentity(snapshot.FileName + snapshot.DownloadingFileExtension))
                    && !removed.Contains(_outputs.GetIdentity(snapshot.FileName))
                )
                    continue;
                // A failed unlink can leave the complete move source available for a second removal attempt.
                if (
                    deleteFileResult.IsFailed
                    && firstCopy is not null
                    && removed.Contains(_outputs.GetIdentity(firstCopy))
                    && !removed.Contains(partial)
                    && !lostPlainSource
                    && (_file.Exists(partial) || _file.Exists(partial.RemoveReapTempSuffix()))
                )
                    continue;
                var key = task.ToKey();
                var reset = await _dbContext.ResetDownloadTaskProgress(
                    key,
                    DownloadStatus.Stopped,
                    CancellationToken.None
                );
                if (reset.IsCancelledOrFailed)
                    return reset.LogIfFailed();
                if (task.DirectoryMeta.DestinationSource == DownloadDestinationSource.Legacy)
                {
                    await _dispatcher.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None);
                    continue;
                }
                var (committed, outcome) = await _dispatcher.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Stopped,
                    CancellationToken.None
                );
                outcome.LogIfFailed();
                deleteFileResult.WithSuccess(new ReconciledDownloadProgress(task.Id, committed));
            }
        }
        if (deleteFileResult.IsCancelledOrFailed)
            return deleteFileResult.LogIfFailed();

        var directoryToStopRoot = new Dictionary<string, string>(PhotoDownloadSelector.DestinationPathComparer);
        foreach (var task in allFileTasks)
        {
            var directory = task.DownloadDirectory;
            if (!string.IsNullOrEmpty(directory))
                directoryToStopRoot.TryAdd(
                    NormalizeDirectory(directory),
                    NormalizeDirectory(task.DirectoryMeta.GetDownloadCategoryDirectory(task.DownloadTaskType))
                );
        }
        if (directoryToStopRoot.Count == 0)
            return deleteFileResult;

        var active = await _dbContext.GetActiveDownloadDirectoriesAsync(deleting, cancellationToken);
        var activeDirectories = active.Select(NormalizeDirectory).ToHashSet(active.Comparer);
        foreach (var (directory, stopRoot) in directoryToStopRoot)
        {
            var deleteDirectoryResult = DeleteDirectoryIfEmpty(directory, stopRoot, activeDirectories);
            if (deleteDirectoryResult.IsFailed)
                return deleteDirectoryResult.WithSuccesses(deleteFileResult.Successes);
        }

        return deleteFileResult;
    }

    private static bool HasSourceProgress(DownloadTaskFileBase task) =>
        task.DownloadTaskPhase == DownloadTaskPhase.FileTransfer
        || task.DataReceived > 0
        || task.DirectDownloadSnapshot is not null;

    private static bool HasResumeState(DownloadTaskFileBase task) =>
        task.DownloadStatus switch
        {
            DownloadStatus.Stopped => false,
            DownloadStatus.Downloading or DownloadStatus.Moving or DownloadStatus.Paused or DownloadStatus.AutoPaused =>
                true,
            _ => DownloadOutputPaths.IdlePartialStatuses.Contains(task.DownloadStatus) && HasSourceProgress(task),
        };

    private async Task<HashSet<string>?> GetOtherDownloadPathsAsync(
        List<DownloadTaskFileBase> files,
        HashSet<Guid>? firstCopyOnly,
        CancellationToken cancellationToken
    )
    {
        if (files.Count == 0)
            return null;

        var ids = files.Select(x => x.Id).Where(id => firstCopyOnly?.Contains(id) != true).ToArray();
        var paths = new HashSet<string>(PhotoDownloadSelector.DestinationPathComparer);
        // A plain filename can itself end in .reaptemp and overlap another task's partial.
        var names = OperatingSystem.IsWindows()
            ? null
            : files
                .SelectMany(x =>
                    new[]
                    {
                        x.FileName,
                        x.FileName.RemoveReapTempSuffix(),
                        x.FileName.ClampDownloadFileName(),
                        x.FileName.AddReaparrTempSuffixToFileName(),
                        x.FileName + FilePathExtensions.TempDownloadFileSuffix,
                    }
                )
                .Distinct()
                .ToArray();
        // A destination can point into a different family's download directory.
        await AddOwnersAsync(_dbContext.DownloadTaskMovieFile, DownloadTaskType.MovieData);
        await AddOwnersAsync(_dbContext.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData);
        await AddOwnersAsync(_dbContext.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData);
        await AddOwnersAsync(_dbContext.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset);
        await AddOwnersAsync(_dbContext.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData);
        return paths;

        async Task AddOwnersAsync<T>(IQueryable<T> query, DownloadTaskType type)
            where T : DownloadTaskFileBase
        {
            var owners = query
                .IgnoreQueryFilters(["IsEnabled"])
                .Where(x =>
                    (ids.Length == 0 || !EF.Parameter(ids).Contains(x.Id)) && x.DownloadStatus != DownloadStatus.Deleted
                );
            if (names is not null)
            {
                // A longer original can clamp to the selected name. SQLite counts code points, not UTF-8 bytes.
                var alwaysFits = FilePathExtensions.MaxDownloadFileNameLength / 4;
                owners = owners.Where(x =>
                    EF.Parameter(names).Contains(x.FileName)
                    || x.FileName.Length > alwaysFits
                    || (
                        DownloadOutputPaths.PartialDownloadStatuses.Contains(x.DownloadStatus)
                        && x.DirectDownloadSnapshot != null
                    )
                );
            }

            var matches = await owners
                .Select(x => new
                {
                    x.DirectoryMeta,
                    x.FileName,
                    x.DownloadStatus,
                    Snapshot = DownloadOutputPaths.PartialDownloadStatuses.Contains(x.DownloadStatus)
                        ? x.DirectDownloadSnapshot
                        : null,
                })
                .ToListAsync(cancellationToken);
            foreach (var owner in matches)
            {
                if (owner.Snapshot is { Chunks.Count: > 0, FileName.Length: > 0 } snapshot)
                    paths.Add(_outputs.GetIdentity(snapshot.FileName + snapshot.DownloadingFileExtension));
                AddPaths(owner.DirectoryMeta, type, owner.FileName, owner.DownloadStatus);
            }
        }

        void AddPaths(DownloadTaskDirectory meta, DownloadTaskType type, string fileName, DownloadStatus status)
        {
            if (string.IsNullOrEmpty(fileName))
                return;
            var directory = meta.GetDownloadDirectory(type);
            var hasDirectory = !string.IsNullOrEmpty(directory);
            var name = hasDirectory ? fileName.TryClampDownloadFileName(directory) : null;
            var plain = name is null ? null : _outputs.GetIdentity(_path.Combine(directory, name));
            if (
                hasDirectory
                && status is not (DownloadStatus.Completed or DownloadStatus.MoveFinished or DownloadStatus.Stopped)
            )
            {
                if (plain is not null)
                    paths.Add(plain + FilePathExtensions.TempDownloadFileSuffix);
                paths.Add(
                    _outputs.GetIdentity(
                        _path.Combine(directory, Path.GetFileName(fileName) + FilePathExtensions.TempDownloadFileSuffix)
                    )
                );
            }

            // Move recovery accepts the plain source, and global retention is not captured on the row.
            if (
                status
                    is DownloadStatus.Completed
                        or DownloadStatus.Stopped
                        or DownloadStatus.SourceUnavailable
                        or DownloadStatus.Restarting
                || status.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer
            )
            {
                if (plain is not null)
                    paths.Add(plain);
                if (hasDirectory)
                    paths.Add(_outputs.GetIdentity(_path.Combine(directory, Path.GetFileName(fileName))));
                var destination = meta.GetDestinationDirectory(type);
                if (!string.IsNullOrEmpty(destination))
                {
                    paths.Add(_outputs.GetIdentity(_path.Combine(destination, Path.GetFileName(fileName))));
                    if (fileName.TryClampDownloadFileName(destination) is { } destinationName)
                        paths.Add(_outputs.GetIdentity(_path.Combine(destination, destinationName)));
                }
            }
        }
    }

    private static string? GetStagingPath(DownloadTaskFileBase task, bool overwrite) =>
        string.IsNullOrEmpty(task.DestinationDirectory)
            ? null
            : DownloadOutputPaths.GetMoveStagingPath(task.DestinationDirectory, task.Id, overwrite);

    /// <summary>
    /// Deletes the source file for the given task from the download directory.
    /// Checks both the <c>.reaptemp</c>-suffixed path (active download) and the plain path
    /// (file already renamed after keep-in-downloads or completed move-to-same-folder step).
    /// </summary>
    private Result DeleteFileIfPresent(
        DownloadTaskFileBase task,
        string? stagingPath,
        string? firstCopy,
        bool hasSourceReservation,
        Dictionary<string, DownloadTaskFileBase>? ownedPartials,
        HashSet<string>? protectedPaths,
        HashSet<string>? removed,
        bool preservePlainFile
    )
    {
        // Preserve the replacement prefix on source failure; a first copy has a durable no-overwrite marker.
        var reapTempPath = task.DownloadFilePath;
        var plainPath = reapTempPath.RemoveReapTempSuffix();
        var deletedAny = false;

        var legacyPartial = task.GetLegacyPartialPath();
        foreach (
            var candidate in new[]
            {
                firstCopy,
                reapTempPath,
                ownedPartials is null && !preservePlainFile ? plainPath : null,
                legacyPartial == reapTempPath ? null : legacyPartial,
                stagingPath,
            }
        )
        {
            if (string.IsNullOrEmpty(candidate) || (!hasSourceReservation && candidate != firstCopy))
                continue;
            if (
                ownedPartials is not null
                && (!ownedPartials.TryGetValue(_path.GetFullPath(candidate), out var owner) || owner.Id != task.Id)
            )
                continue;
            if (!_file.Exists(candidate))
                continue;
            var identity = _outputs.GetIdentity(candidate);
            if (protectedPaths?.Contains(identity) == true)
                continue;

            _log.Here()
                .Debug("Deleting download file for {DownloadTaskTitle} at {FilePath}", task.FullTitle, candidate);

            var deleteResult = Result.Try(() => _file.Delete(candidate));
            if (deleteResult.IsFailed)
            {
                return deleteResult.WithError($"Failed to delete download file '{candidate}' for '{task.FullTitle}'");
            }

            removed?.Add(identity);
            deletedAny = true;
        }

        if (deletedAny)
            return Result.Ok();

        _log.Here()
            .Debug(
                "No unshared download file to delete for {DownloadTaskTitle} (checked {ReapTempPath} and {PlainPath})",
                task.FullTitle,
                reapTempPath,
                plainPath
            );

        return Result.Ok();
    }

    private string NormalizeDirectory(string directory) =>
        _path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private Result DeleteDirectoryIfEmpty(string directory, string stopRoot, IReadOnlySet<string> activeDirectories)
    {
        if (
            !directory.StartsWith(
                stopRoot + Path.DirectorySeparatorChar,
                PhotoDownloadSelector.DestinationPathComparison
            )
            || activeDirectories.Contains(directory)
            || !_directory.Exists(directory)
        )
            return Result.Ok();

        var entries = Result.Try(() => _directory.GetFileSystemEntries(directory).ToList());
        if (entries.IsFailed)
        {
            entries.LogIfFailed();
            return entries.ToResult().WithError($"Failed to enumerate download directory '{directory}'");
        }

        if (entries.Value.Count > 0)
            return Result.Ok();

        _log.Here().Debug("Deleting empty download directory {Directory}", directory);
        var deleteResult = Result.Try(() => _directory.Delete(directory));
        if (deleteResult.IsFailed)
        {
            deleteResult.LogIfFailed();
            return deleteResult.WithError($"Failed to delete empty download directory '{directory}'");
        }

        // Walk up one level and try again (e.g. remove Season folder, then TvShow folder).
        // The guard at the top of this method will stop recursion before the stop root is reached.
        var parent = Result.Try(() => _path.GetDirectoryName(directory));
        if (parent.IsFailed)
        {
            parent.LogIfFailed();
            return parent.ToResult().WithError($"Failed to resolve parent directory for '{directory}'");
        }

        if (!string.IsNullOrEmpty(parent.Value))
            return DeleteDirectoryIfEmpty(parent.Value, stopRoot, activeDirectories);

        return Result.Ok();
    }
}
