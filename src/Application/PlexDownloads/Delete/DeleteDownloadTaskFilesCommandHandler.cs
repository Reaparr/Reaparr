namespace Reaparr.Application;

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
        allFileTasks.RemoveAll(task => !deleting.Contains(task.ToKey()));

        var protectedPaths = await GetOtherPhotoPathsAsync(allFileTasks, cancellationToken);
        var removed = allFileTasks.Exists(HasResumeState)
            ? new HashSet<string>(PhotoDownloadSelector.DestinationPathComparer)
            : null;
        var deleteFileResult = await Result.Try(async Task<Result> () =>
        {
            foreach (var task in allFileTasks)
            {
                if (string.IsNullOrEmpty(task.DownloadDirectory))
                    continue;
                using var reservation = await _outputs.TryReserveAsync(_dbContext, task, cancellationToken, deleting);
                if (reservation is null)
                    continue;
                var result = DeleteFileIfPresent(task, protectedPaths, removed);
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
                if (!HasResumeState(task) || string.IsNullOrEmpty(task.DownloadDirectory))
                    continue;
                var partial = _path.GetFullPath(task.DownloadFilePath);
                var staging = GetStagingPath(task);
                var lostMoveSource =
                    task.DownloadTaskPhase == DownloadTaskPhase.FileTransfer
                    && removed.Contains(partial.RemoveReapTempSuffix())
                    && (protectedPaths?.Contains(partial) == true || !_file.Exists(partial));
                if (
                    !removed.Contains(partial)
                    && !removed.Contains(_path.GetFullPath(task.GetLegacyPartialPath()))
                    && (staging is null || !removed.Contains(_path.GetFullPath(staging)))
                    && !lostMoveSource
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
                await _dispatcher.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None);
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
            return Result.Ok();

        var active = await _dbContext.GetActiveDownloadDirectoriesAsync(deleting, cancellationToken);
        var activeDirectories = active.Select(NormalizeDirectory).ToHashSet(active.Comparer);
        foreach (var (directory, stopRoot) in directoryToStopRoot)
        {
            var deleteDirectoryResult = DeleteDirectoryIfEmpty(directory, stopRoot, activeDirectories);
            if (deleteDirectoryResult.IsFailed)
                return deleteDirectoryResult;
        }

        return Result.Ok();
    }

    private static bool HasResumeState(DownloadTaskFileBase task) =>
        task.DownloadStatus
            is DownloadStatus.Paused
                or DownloadStatus.AutoPaused
                or DownloadStatus.MovePaused
                or DownloadStatus.AutoMovePaused
                or DownloadStatus.MoveError
                or DownloadStatus.DownloadFinished;

    private async Task<HashSet<string>?> GetOtherPhotoPathsAsync(
        List<DownloadTaskFileBase> files,
        CancellationToken cancellationToken
    )
    {
        if (!files.Exists(x => x is DownloadTaskPhotoImageFile))
            return null;

        var photos = files.OfType<DownloadTaskPhotoImageFile>().ToList();
        var ids = photos.Select(x => x.Id).ToArray();
        var owners = _dbContext
            .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
            .Where(x => !ids.Contains(x.Id) && x.DownloadStatus != DownloadStatus.Deleted);
        if (!OperatingSystem.IsWindows())
        {
            // A plain filename can itself end in .reaptemp and overlap another task's partial.
            var names = photos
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
            // A longer original can also clamp to the selected name. SQLite counts code points,
            // so only rule out names that fit even at four UTF-8 bytes per code point.
            var alwaysFits = FilePathExtensions.MaxDownloadFileNameLength / 4;
            owners = owners.Where(x => names.Contains(x.FileName) || x.FileName.Length > alwaysFits);
        }

        var paths = new HashSet<string>(PhotoDownloadSelector.DestinationPathComparer);
        var matches = await owners
            .Select(x => new
            {
                x.DirectoryMeta,
                x.FileName,
                x.DownloadStatus,
            })
            .ToListAsync(cancellationToken);
        foreach (var owner in matches)
        {
            var directory = owner.DirectoryMeta.GetDownloadDirectory(DownloadTaskType.PhotoAsset);
            var name = owner.FileName.TryClampDownloadFileName(directory);
            var plain = name is null ? null : _path.GetFullPath(_path.Combine(directory, name));
            if (
                owner.DownloadStatus
                is not (DownloadStatus.Completed or DownloadStatus.MoveFinished or DownloadStatus.Stopped)
            )
            {
                if (plain is not null)
                    paths.Add(plain + FilePathExtensions.TempDownloadFileSuffix);
                paths.Add(
                    _path.GetFullPath(
                        _path.Combine(
                            directory,
                            Path.GetFileName(owner.FileName) + FilePathExtensions.TempDownloadFileSuffix
                        )
                    )
                );
            }

            // Move recovery accepts the plain source, and global retention is not captured on the row.
            if (
                owner.DownloadStatus is DownloadStatus.Completed or DownloadStatus.Stopped
                || owner.DownloadStatus.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer
            )
            {
                if (plain is not null)
                    paths.Add(plain);
                paths.Add(_path.GetFullPath(_path.Combine(directory, Path.GetFileName(owner.FileName))));
                var destination = owner.DirectoryMeta.GetDestinationDirectory(DownloadTaskType.PhotoAsset);
                paths.Add(_path.GetFullPath(_path.Combine(destination, Path.GetFileName(owner.FileName))));
                if (owner.FileName.TryClampDownloadFileName(destination) is { } destinationName)
                    paths.Add(_path.GetFullPath(_path.Combine(destination, destinationName)));
            }
        }

        return paths;
    }

    private static string? GetStagingPath(DownloadTaskFileBase task) =>
        string.IsNullOrEmpty(task.DestinationDirectory)
            ? null
            : MoveFileWithResumeCommandHandler.GetStagingPath(task.DestinationFilePath, task.Id);

    /// <summary>
    /// Deletes the source file for the given task from the download directory.
    /// Checks both the <c>.reaptemp</c>-suffixed path (active download) and the plain path
    /// (file already renamed after keep-in-downloads or completed move-to-same-folder step).
    /// </summary>
    private Result DeleteFileIfPresent(
        DownloadTaskFileBase task,
        HashSet<string>? protectedPaths,
        HashSet<string>? removed
    )
    {
        // Keep the staged prefix resumable if the source cannot be deleted.
        var reapTempPath = task.DownloadFilePath;
        var plainPath = reapTempPath.RemoveReapTempSuffix();
        var deletedAny = false;

        var legacyPartial = task.GetLegacyPartialPath();
        var stagingPath = GetStagingPath(task);
        foreach (
            var candidate in new[]
            {
                reapTempPath,
                plainPath,
                legacyPartial == reapTempPath ? null : legacyPartial,
                stagingPath,
            }
        )
        {
            if (string.IsNullOrEmpty(candidate) || !_file.Exists(candidate))
                continue;
            if (task is DownloadTaskPhotoImageFile && protectedPaths?.Contains(_path.GetFullPath(candidate)) == true)
                continue;

            _log.Here()
                .Debug("Deleting download file for {DownloadTaskTitle} at {FilePath}", task.FullTitle, candidate);

            var deleteResult = Result.Try(() => _file.Delete(candidate));
            if (deleteResult.IsFailed)
            {
                return deleteResult.WithError($"Failed to delete download file '{candidate}' for '{task.FullTitle}'");
            }

            removed?.Add(_path.GetFullPath(candidate));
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
