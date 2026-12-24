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
        var keys = command.Keys;
        var allFileTasks = await _dbContext.GetDownloadTaskFilesAsync(keys, cancellationToken);
        var deleting = allFileTasks.Select(x => x.ToKey()).ToHashSet();

        var protectedPaths = await GetOtherPhotoPathsAsync(allFileTasks, cancellationToken);
        var removed = protectedPaths is null
            ? null
            : new HashSet<string>(PhotoDownloadSelector.DestinationPathComparer);
        var deleteFileResult = Result.Ok();
        foreach (var task in allFileTasks)
        {
            if (string.IsNullOrEmpty(task.DownloadDirectory))
                continue;
            using var reservation = await _outputs.TryReserveAsync(_dbContext, task, cancellationToken, deleting);
            if (reservation is null)
                continue;
            deleteFileResult = DeleteFileIfPresent(task, protectedPaths, removed);
            if (deleteFileResult.IsFailed)
                break;
        }

        // A later file or directory can fail. Only invalidate offsets whose backing bytes were removed.
        if (removed is { Count: > 0 })
        {
            foreach (var photo in allFileTasks.OfType<DownloadTaskPhotoImageFile>())
            {
                if (photo.DownloadStatus is not (DownloadStatus.Paused or DownloadStatus.MovePaused))
                    continue;
                var partial = _path.GetFullPath(photo.DownloadFilePath);
                var staging = GetStagingPath(photo);
                var lostMoveSource =
                    photo.DownloadStatus == DownloadStatus.MovePaused
                    && removed.Contains(partial.RemoveReapTempSuffix())
                    && (protectedPaths!.Contains(partial) || !_file.Exists(partial));
                if (
                    !removed.Contains(partial)
                    && !removed.Contains(_path.GetFullPath(photo.GetLegacyPartialPath()))
                    && (staging is null || !removed.Contains(_path.GetFullPath(staging)))
                    && !lostMoveSource
                )
                    continue;
                var key = photo.ToKey();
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
        if (deleteFileResult.IsFailed)
            return deleteFileResult;

        // After deleting files, clean up any empty directories left behind.
        // Build a deduplicated map of download directory → stop root so recursion is
        // strictly bounded and can never delete the category folder or anything above it.
        var directoryToStopRoot = allFileTasks
            .Where(t => !string.IsNullOrEmpty(t.DownloadDirectory))
            .GroupBy(t => t.DownloadDirectory, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var task = g.First();
                    var downloadRoot = task.DirectoryMeta.DownloadRootPath;
                    if (string.IsNullOrEmpty(downloadRoot))
                        return _path.GetPathRoot(_path.GetFullPath(g.Key)) ?? string.Empty;

                    return task.DirectoryMeta.GetDownloadCategoryDirectory(task.DownloadTaskType);
                },
                StringComparer.OrdinalIgnoreCase
            );

        var activeDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (allFileTasks.Count > 0)
        {
            activeDirectories = await _dbContext.GetActiveDownloadDirectoriesAsync(deleting, cancellationToken);
        }

        foreach (var (directory, stopRoot) in directoryToStopRoot)
        {
            if (activeDirectories.Contains(directory))
                continue;
            var deleteDirectoryResult = DeleteDirectoryIfEmpty(directory, stopRoot);
            if (deleteDirectoryResult.IsFailed)
                return deleteDirectoryResult;
        }

        return Result.Ok();
    }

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
                        x.FileName.AddReaparrTempSuffixToFileName(),
                        x.FileName + FilePathExtensions.TempDownloadFileSuffix,
                    }
                )
                .Distinct()
                .ToArray();
            owners = owners.Where(x => names.Contains(x.FileName));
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
        // DownloadFilePath includes the .reaptemp suffix — check it first.
        var reapTempPath = task.DownloadFilePath;
        var plainPath = reapTempPath.RemoveReapTempSuffix();
        var deletedAny = false;

        var legacyPartial = task.GetLegacyPartialPath();
        var stagingPath = GetStagingPath(task);
        foreach (
            var candidate in new[]
            {
                stagingPath,
                reapTempPath,
                plainPath,
                legacyPartial == reapTempPath ? null : legacyPartial,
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
                deleteResult.LogIfFailed();
                return deleteResult.WithError($"Failed to delete download file '{candidate}' for '{task.FullTitle}'");
            }

            if (task is DownloadTaskPhotoImageFile)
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

    /// <summary>
    /// Recursively deletes a directory and its parents as long as each one is empty.
    /// Stops before reaching or exceeding <paramref name="stopRoot"/>.
    /// </summary>
    private Result DeleteDirectoryIfEmpty(string directory, string stopRoot)
    {
        if (string.IsNullOrEmpty(directory) || !_directory.Exists(directory))
            return Result.Ok();

        // Never delete at or above the stop root (category folder) — checked on every call,
        // including the very first, so the stopRoot itself can never be accidentally deleted.
        var normalizedDir = _path
            .GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedStop = _path
            .GetFullPath(stopRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (
            string.Equals(normalizedDir, normalizedStop, StringComparison.OrdinalIgnoreCase)
            || !normalizedDir.StartsWith(
                normalizedStop + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            )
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
            return DeleteDirectoryIfEmpty(parent.Value, stopRoot);

        return Result.Ok();
    }
}
