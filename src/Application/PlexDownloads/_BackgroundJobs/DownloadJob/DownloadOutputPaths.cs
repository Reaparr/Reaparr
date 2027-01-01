namespace Reaparr.Application;

/// <summary>Coordinates source and output paths for download writers, moves and destructive cleanup.</summary>
public sealed class DownloadOutputPaths
{
    private readonly IFile _file;
    private readonly IDirectoryInfoFactory _directories;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DownloadWriter?> _active = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
    );

    public DownloadOutputPaths(IFile file, IDirectoryInfoFactory directories)
    {
        _file = file;
        _directories = directories;
    }

    internal static bool SameRoot(string previous, string current) =>
        PhotoDownloadSelector.DestinationPathComparer.Equals(
            PhotoDownloadSelector.NormalizeRootPath(previous),
            PhotoDownloadSelector.NormalizeRootPath(current)
        );

    internal Result CheckForArtifacts(DownloadTaskFileBase task, bool includePlain = true)
    {
        var directory = task.DownloadDirectory;
        if (!string.IsNullOrEmpty(directory))
        {
            var partial = task.DownloadFilePath;
            var result = CheckPair(partial);
            if (result.IsFailed)
                return result;
            var legacy = task.GetLegacyPartialPath();
            if (legacy != partial)
            {
                result = CheckPair(legacy, legacyName: true);
                if (result.IsFailed)
                    return result;
            }
        }
        if (task.DirectDownloadSnapshot is { FileName.Length: > 0 } snapshot)
        {
            var saved = CheckAbsent(snapshot.FileName + snapshot.DownloadingFileExtension);
            return saved.IsFailed || !includePlain ? saved : CheckAbsent(snapshot.FileName);
        }
        return Result.Ok();

        Result CheckPair(string path, bool legacyName = false)
        {
            var partial = CheckAbsent(path, legacyName);
            return partial.IsFailed || !includePlain ? partial : CheckAbsent(path.RemoveReapTempSuffix(), legacyName);
        }

        Result CheckAbsent(string path, bool legacyName = false)
        {
            // File.Exists also returns false for access failures. Only a missing entry proves absence.
            var attributes = Result.Try(() => _file.GetAttributes(path));
            if (
                attributes.HasException<FileNotFoundException>()
                || attributes.HasException<DirectoryNotFoundException>()
                // An unclamped basename can exceed the filesystem limit only after adding the suffix.
                || legacyName && attributes.HasException<PathTooLongException>()
            )
                return Result.Ok();
            if (attributes.IsFailed)
                return attributes.ToResult().LogIfFailed();
            return Result.Fail("Download output still exists at {Path} for task {TaskId}", path, task.Id).LogError();
        }
    }

    internal Result CheckWritable(string directory) =>
        Result
            .Try(() =>
            {
                using var probe = _file.Open(
                    Path.Combine(directory, Path.GetRandomFileName()),
                    new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Options = FileOptions.DeleteOnClose,
                    }
                );
            })
            .LogIfFailed();

    internal string GetIdentity(string path) => GetIdentity(_directories, path);

    // Resolve parent links, not the file itself: moving or unlinking a file operates on its directory entry.
    internal static string GetIdentity(IDirectoryInfoFactory directories, string path)
    {
        var file = Path.GetFullPath(path);
        var parent = directories.New(Path.GetDirectoryName(file)!);
        while (parent is not null)
        {
            if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                var resolved = parent.ResolveLinkTarget(true)
                    ?? throw new IOException($"Cannot resolve '{parent.FullName}'");
                file = Path.GetFullPath(Path.Combine(resolved.FullName, Path.GetRelativePath(parent.FullName, file)));
                parent = directories.New(resolved.FullName);
            }
            parent = parent.Parent;
        }
        return file;
    }

    internal bool PathsMatch(string first, string second) =>
        _active.Comparer.Equals(GetIdentity(first), GetIdentity(second));

    private sealed class DownloadWriter(DownloadTaskKey key)
    {
        public DownloadTaskKey Key { get; } = key;
        public TaskCompletionSource? Released { get; set; }
    }

    internal async Task<IDisposable?> TryReserveMoveAsync(
        IReaparrDbContext db,
        DownloadTaskFileBase task,
        string? stagingPath,
        CancellationToken cancellationToken,
        bool keepInDownloads = false
    )
    {
        var paths = new HashSet<string>(_active.Comparer);
        if (!string.IsNullOrWhiteSpace(task.DownloadFilePath))
        {
            var partial = GetIdentity(task.DownloadFilePath);
            paths.Add(partial);
            paths.Add(partial.RemoveReapTempSuffix());

            // Another job can see DownloadFinished before this file's client has closed its output.
            Task? released = null;
            lock (_gate)
            {
                if (_active.GetValueOrDefault(partial) is { } writer && writer.Key == task.ToKey())
                    released = (writer.Released ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
            if (released is not null)
                await released.WaitAsync(cancellationToken);
        }
        if (!keepInDownloads && !string.IsNullOrWhiteSpace(task.DestinationFilePath))
            paths.Add(GetIdentity(task.DestinationFilePath));
        if (stagingPath is not null)
        {
            paths.Add(GetIdentity(stagingPath));
            paths.Add(GetIdentity(GetMoveStagingPath(task.DestinationDirectory, task.Id, overwrite: false)));
        }
        return await TryReserveAsync(db, task, paths, cancellationToken, null, TryReserve(paths).Reservation);
    }

    internal Task<IDisposable?> TryReserveAsync(
        IReaparrDbContext db,
        DownloadTaskFileBase task,
        CancellationToken cancellationToken,
        string? originalPartial = null
    )
    {
        var partial = GetIdentity(task.DownloadFilePath);
        var paths = new HashSet<string>(_active.Comparer) { partial, partial.RemoveReapTempSuffix() };
        if (originalPartial is not null)
            paths.Add(GetIdentity(originalPartial));
        if (task.DirectDownloadSnapshot is { FileName.Length: > 0 } snapshot)
        {
            paths.Add(GetIdentity(snapshot.FileName));
            paths.Add(GetIdentity(snapshot.FileName + snapshot.DownloadingFileExtension));
        }

        return TryReserveAsync(db, task, paths, cancellationToken, null, TryReserve(paths, task.ToKey()).Reservation);
    }

    internal async Task<(IDisposable? Reservation, bool Busy)> TryReserveCleanupAsync(
        IReaparrDbContext db,
        DownloadTaskFileBase task,
        string? stagingPath,
        CancellationToken cancellationToken,
        IReadOnlySet<DownloadTaskKey> deleting,
        HashSet<string>? reservedPaths
    )
    {
        var partial = GetIdentity(task.DownloadFilePath);
        var paths = new HashSet<string>(_active.Comparer)
        {
            partial,
            partial.RemoveReapTempSuffix(),
            GetIdentity(task.GetLegacyPartialPath()),
        };
        if (stagingPath is not null)
        {
            paths.Add(GetIdentity(stagingPath));
            paths.Add(GetIdentity(GetMoveStagingPath(task.DestinationDirectory, task.Id, overwrite: false)));
        }

        // Selected siblings can share a source but have different staging files. Check each one's full
        // set against persisted owners, acquiring only paths not already held by this cleanup batch.
        var unreserved = paths;
        if (reservedPaths is { Count: > 0 } && reservedPaths.Overlaps(paths))
        {
            unreserved = new HashSet<string>(paths, _active.Comparer);
            unreserved.ExceptWith(reservedPaths);
        }
        var (reservation, busy) = TryReserve(unreserved, deleting: deleting);
        if (reservation is null)
            return (null, busy);

        var lease = await TryReserveAsync(db, task, paths, cancellationToken, deleting, reservation);
        if (lease is not null)
            reservedPaths?.UnionWith(unreserved);
        return (lease, false);
    }

    private async Task<IDisposable?> TryReserveAsync(
        IReaparrDbContext db,
        DownloadTaskFileBase task,
        HashSet<string> paths,
        CancellationToken cancellationToken,
        IReadOnlySet<DownloadTaskKey>? deleting,
        IDisposable? reservation
    )
    {
        if (reservation is null)
            return null;

        var writer = deleting is null;
        var names = writer && !OperatingSystem.IsWindows() ? paths.Select(Path.GetFileName).ToArray() : null;
        var acquired = false;
        try
        {
            var owners = await Transfers(db.DownloadTaskMovieFile, DownloadTaskType.MovieData)
                .Concat(Transfers(db.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData))
                .Concat(Transfers(db.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData))
                .Concat(Transfers(db.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset))
                .Concat(Transfers(db.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData))
                .ToListAsync(cancellationToken);
            foreach (var owner in owners)
            {
                // Paused siblings in the same cleanup batch can share a source. A resumed move still owns it.
                if (owner.Status == DownloadStatus.MovePaused && deleting?.Contains(owner.Key) == true)
                    continue;
                var directory = owner.Directory.GetDownloadDirectory(owner.Key.Type);
                if (PartialDownloadStatuses.Contains(owner.Status))
                {
                    // A released writer can leave saved ranges at a different path from today's clamped name.
                    if (owner.Snapshot is { Chunks.Count: > 0, FileName.Length: > 0 } snapshot)
                    {
                        if (Exists(snapshot.FileName + snapshot.DownloadingFileExtension))
                            return null;
                    }
                    else if (owner.HasProgress && HasRetainedFile(directory, owner.Name, partial: true))
                        return null;
                    if (!_retainedStatuses.Contains(owner.Status))
                        continue;
                }
                if (writer && HasRetainedFile(owner.Directory.GetDestinationDirectory(owner.Key.Type), owner.Name))
                    return null;
                if (_retainedStatuses.Contains(owner.Status))
                {
                    if (HasRetainedFile(directory, owner.Name))
                        return null;
                    continue;
                }
                if (string.IsNullOrEmpty(directory) || owner.Name.TryClampDownloadFileName(directory) is not { } name)
                    continue;
                var plain = GetIdentity(Path.Combine(directory, name));
                if (paths.Contains(plain) || paths.Contains(plain + FilePathExtensions.TempDownloadFileSuffix))
                    return null;
            }

            acquired = true;
            return reservation;
        }
        finally
        {
            if (!acquired)
                reservation.Dispose();
        }

        bool HasRetainedFile(string directory, string name, bool partial = false)
        {
            if (string.IsNullOrEmpty(directory))
                return false;
            var suffix = partial ? FilePathExtensions.TempDownloadFileSuffix : string.Empty;
            var original = Path.GetFileName(name);
            if (Exists(Path.Combine(directory, original + suffix)))
                return true;
            return name.TryClampDownloadFileName(directory) is { } clamped
                && clamped != original
                && Exists(Path.Combine(directory, clamped + suffix));
        }

        bool Exists(string path) =>
            (names is null || names.Contains(Path.GetFileName(path)))
            && paths.Contains(GetIdentity(path))
            && _file.Exists(path);

        IQueryable<TransferSource> Transfers<T>(IQueryable<T> files, DownloadTaskType type)
            where T : DownloadTaskFileBase =>
            files
                .IgnoreQueryFilters()
                .Where(x =>
                    x.Id != task.Id
                    && (
                        _transferStatuses.Contains(x.DownloadStatus)
                        || (
                            writer
                            && (
                                _retainedStatuses.Contains(x.DownloadStatus)
                                || (PartialDownloadStatuses.Contains(x.DownloadStatus) && x.DataReceived > 0)
                            )
                            // Longer UTF-8 filenames can clamp to a matching name.
                            && (
                                names == null
                                || names.Contains(x.FileName)
                                || names.Contains(x.FileName + FilePathExtensions.TempDownloadFileSuffix)
                                || x.FileName.Length > FilePathExtensions.MaxDownloadFileNameLength / 4
                            )
                        )
                        || (
                            writer
                            && PartialDownloadStatuses.Contains(x.DownloadStatus)
                            && x.DirectDownloadSnapshot != null
                        )
                    )
                )
                .Select(x => new TransferSource
                {
                    Key = new DownloadTaskKey
                    {
                        Id = x.Id,
                        Type = type,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                    },
                    Status = x.DownloadStatus,
                    Directory = x.DirectoryMeta,
                    Name = x.FileName,
                    HasProgress = x.DataReceived > 0,
                    Snapshot = PartialDownloadStatuses.Contains(x.DownloadStatus) ? x.DirectDownloadSnapshot : null,
                });
    }

    // Group Stop skips idle children. The path and progress checks still decide which files they own.
    internal static IReadOnlyCollection<DownloadStatus> IdlePartialStatuses { get; } =
    [
        DownloadStatus.Queued,
        DownloadStatus.Paused,
        DownloadStatus.AutoPaused,
        DownloadStatus.Error,
        DownloadStatus.ServerUnreachable,
        DownloadStatus.AuthError,
        DownloadStatus.PlexPassRequired,
        DownloadStatus.StorageError,
        DownloadStatus.SourceUnavailable,
        DownloadStatus.DownloadClientError,
        DownloadStatus.IntegrityError,
        DownloadStatus.DownloadFinished,
        DownloadStatus.MovePaused,
        DownloadStatus.AutoMovePaused,
        DownloadStatus.MoveError,
        DownloadStatus.Stopped,
    ];

    private static readonly DownloadStatus[] _retainedStatuses =
    [
        DownloadStatus.Completed,
        DownloadStatus.Stopped,
        DownloadStatus.SourceUnavailable,
        DownloadStatus.Restarting,
    ];

    private static readonly DownloadStatus[] _transferStatuses = Enum.GetValues<DownloadStatus>()
        .Where(status =>
            status != DownloadStatus.Unknown && status.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer
        )
        .ToArray();

    internal static IReadOnlyCollection<DownloadStatus> PartialDownloadStatuses { get; } =
    [.. IdlePartialStatuses.Except(_transferStatuses), DownloadStatus.Downloading, DownloadStatus.Restarting];

    private sealed record TransferSource
    {
        public required DownloadTaskKey Key { get; init; }
        public required DownloadStatus Status { get; init; }
        public required DownloadTaskDirectory Directory { get; init; }
        public required string Name { get; init; }
        public required bool HasProgress { get; init; }
        public required DirectDownloadSnapshot? Snapshot { get; init; }
    }

    // Keep an interrupted first copy separate from the existing replacement and legacy resume paths.
    internal static string GetMoveStagingPath(string directory, Guid id, bool overwrite) =>
        Path.Combine(
            directory,
            $".{id:N}{(overwrite ? string.Empty : ".new")}{FilePathExtensions.TempDownloadFileSuffix}"
        );

    // A filename alone is not ownership: an unstarted repeat can reuse a retained download's paths.
    internal async Task<Dictionary<string, DownloadTaskFileBase>> GetOwnedPartialsAsync(
        IReaparrDbContext db,
        List<DownloadTaskFileBase> files,
        CancellationToken token,
        IReadOnlySet<Guid>? firstCopyOnly = null
    )
    {
        var candidates = new Dictionary<string, DownloadTaskFileBase>(_active.Comparer);
        var pathsByIdentity = new Dictionary<string, string>(_active.Comparer);
        foreach (var fileTask in files)
        {
            var snapshot = fileTask.DirectDownloadSnapshot;
            if (
                !Path.IsPathFullyQualified(fileTask.DirectoryMeta.DownloadRootPath)
                || string.IsNullOrEmpty(fileTask.DownloadDirectory)
                || string.IsNullOrWhiteSpace(fileTask.FileName)
                || Path.GetFileName(fileTask.FileName) != fileTask.FileName
            )
                continue;
            var movePartial =
                fileTask.DownloadStatus
                is DownloadStatus.Moving
                    or DownloadStatus.MovePaused
                    or DownloadStatus.AutoMovePaused
                    or DownloadStatus.MoveError;
            var destinationRoot = fileTask.DirectoryMeta.DestinationRootPath;
            if (movePartial)
                AddStage(overwrite: false);
            if (firstCopyOnly?.Contains(fileTask.Id) == true)
                continue;
            var category = Path.GetFullPath(
                fileTask.DirectoryMeta.GetDownloadCategoryDirectory(fileTask.DownloadTaskType)
            );
            var saved = snapshot is { Chunks.Count: > 0 }
                ? Path.GetFullPath(snapshot.FileName + snapshot.DownloadingFileExtension)
                : null;
            if (
                fileTask.DataReceived > 0
                || saved is not null
                || fileTask.DownloadStatus == DownloadStatus.Downloading
                || fileTask.DownloadTaskPhase == DownloadTaskPhase.FileTransfer
            )
            {
                var current = Path.GetFullPath(fileTask.DownloadFilePath);
                var legacy = Path.GetFullPath(fileTask.GetLegacyPartialPath());
                AddCandidate(current);
                if (legacy != current)
                    AddCandidate(legacy);
            }

            // If cleanup lost the source before the stage failed, a retry sees a stopped row.
            if (movePartial || fileTask.DownloadStatus == DownloadStatus.Stopped)
                AddStage(overwrite: true);

            void AddStage(bool overwrite)
            {
                if (!Path.IsPathFullyQualified(destinationRoot) || string.IsNullOrEmpty(fileTask.DestinationDirectory))
                    return;
                var root = Path.GetFullPath(destinationRoot);
                if (!Path.EndsInDirectorySeparator(root))
                    root += Path.DirectorySeparatorChar;
                var stage = Path.GetFullPath(GetMoveStagingPath(fileTask.DestinationDirectory, fileTask.Id, overwrite));
                if (stage.StartsWith(root, StringComparison.Ordinal))
                    AddPath(stage);
            }

            void AddCandidate(string path)
            {
                if (
                    path.StartsWith(category + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && (saved is null || _active.Comparer.Equals(saved, path))
                )
                    AddPath(path);
            }

            void AddPath(string path)
            {
                if (pathsByIdentity.TryAdd(GetIdentity(path), path))
                    candidates.Add(path, fileTask);
            }
        }
        if (candidates.Count == 0)
            return candidates;

        // Photo cleanup reconciles every selected owner after an unlink. Grouped TV/music cleanup
        // can reset only one owner per path, so it must leave ambiguous partials alone.
        var names = candidates.Keys.Select(path => Path.GetFileName(path)).ToHashSet(_active.Comparer);
        var queryNames = OperatingSystem.IsWindows()
            ? null
            : names
                .SelectMany(name => new[] { name, name.RemoveReapTempSuffix() })
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        var selectedPhotos = files.OfType<DownloadTaskPhotoImageFile>().Select(x => x.Id).ToHashSet();
        if (firstCopyOnly is not null)
            selectedPhotos.ExceptWith(firstCopyOnly);
        await ProtectOwners(db.DownloadTaskTvShowEpisodeFile, DownloadTaskType.EpisodeData);
        await ProtectOwners(db.DownloadTaskMusicTrackFiles, DownloadTaskType.MusicTrackData);
        await ProtectOwners(db.DownloadTaskMovieFile, DownloadTaskType.MovieData);
        await ProtectOwners(db.DownloadTaskOtherVideoFiles, DownloadTaskType.OtherVideoData);
        await ProtectOwners(db.DownloadTaskPhotoImageFiles, DownloadTaskType.PhotoAsset);
        return candidates;

        async Task ProtectOwners<T>(IQueryable<T> query, DownloadTaskType type)
            where T : DownloadTaskFileBase
        {
            if (candidates.Count == 0)
                return;
            var filtered = query.IgnoreQueryFilters().Where(x => x.DownloadStatus != DownloadStatus.Deleted);
            if (queryNames is not null)
            {
                var alwaysFits = FilePathExtensions.MaxDownloadFileNameLength / 4;
                filtered = filtered.Where(x =>
                    EF.Parameter(queryNames).Contains(x.FileName)
                    || x.FileName.Length > alwaysFits
                    || x.FileName.Contains("/")
                    || x.FileName.Contains("\\")
                    || x.DirectDownloadSnapshot != null
                );
            }
            var owners = await filtered
                .Select(x => new
                {
                    x.Id,
                    x.DirectoryMeta,
                    x.FileName,
                    x.DownloadStatus,
                    x.DataReceived,
                    x.DirectDownloadSnapshot,
                })
                .ToListAsync(token);
            foreach (var owner in owners)
            {
                // Even a selected row's published name can itself end in .reaptemp.
                var sharedPhoto = type == DownloadTaskType.PhotoAsset && selectedPhotos.Contains(owner.Id);
                var canOwnPartial =
                    !sharedPhoto
                    && owner.DownloadStatus
                        is not (DownloadStatus.Completed or DownloadStatus.MoveFinished or DownloadStatus.Stopped)
                    && (
                        owner.DownloadStatus == DownloadStatus.Downloading
                        || owner.DownloadStatus.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer
                        || owner.DataReceived > 0
                        || owner.DirectDownloadSnapshot is { Chunks.Count: > 0 }
                    );
                var directory = owner.DirectoryMeta.GetDownloadDirectory(type);
                if (!string.IsNullOrEmpty(directory) && !string.IsNullOrEmpty(owner.FileName))
                {
                    var original = Path.Combine(directory, Path.GetFileName(owner.FileName));
                    Protect(original);
                    if (canOwnPartial)
                        Protect(original + FilePathExtensions.TempDownloadFileSuffix, owner.Id);
                    if (owner.FileName.TryClampDownloadFileName(directory) is { } name)
                    {
                        var plain = Path.Combine(directory, name);
                        Protect(plain);
                        if (canOwnPartial)
                            Protect(plain + FilePathExtensions.TempDownloadFileSuffix, owner.Id);
                    }
                }
                var destination = owner.DirectoryMeta.GetDestinationDirectory(type);
                if (!string.IsNullOrEmpty(destination) && !string.IsNullOrEmpty(owner.FileName))
                {
                    Protect(Path.Combine(destination, owner.FileName));
                    if (owner.FileName.TryClampDownloadFileName(destination) is { } destinationName)
                        Protect(Path.Combine(destination, destinationName));
                }
                if (owner.DirectDownloadSnapshot is { FileName.Length: > 0 } snapshot)
                {
                    Protect(snapshot.FileName);
                    if (
                        !sharedPhoto
                        && owner.DownloadStatus
                            is not (DownloadStatus.Completed or DownloadStatus.MoveFinished or DownloadStatus.Stopped)
                    )
                        Protect(snapshot.FileName + snapshot.DownloadingFileExtension, owner.Id);
                }
            }
        }

        void Protect(string path, Guid? partialOwner = null)
        {
            if (
                names.Contains(Path.GetFileName(path))
                && pathsByIdentity.TryGetValue(GetIdentity(path), out var original)
                && candidates.TryGetValue(original, out var candidate)
                && candidate.Id != partialOwner
            )
                candidates.Remove(original);
        }
    }

    internal IDisposable? TryReservePartial(string path) =>
        TryReserve(new HashSet<string>(_active.Comparer) { GetIdentity(path) }).Reservation;

    private (IDisposable? Reservation, bool Busy) TryReserve(
        HashSet<string> paths,
        DownloadTaskKey? writerKey = null,
        IReadOnlySet<DownloadTaskKey>? deleting = null
    )
    {
        DownloadWriter? writer;
        lock (_gate)
        {
            var shared = false;
            foreach (var path in paths)
            {
                if (!_active.TryGetValue(path, out var owner))
                    continue;
                if (owner is null || deleting is null || deleting.Contains(owner.Key))
                    return (null, true);

                // A rejected download shares another writer's output. Still check for a busy staging file.
                shared = true;
            }
            if (shared)
                return (null, false);

            writer = writerKey is null ? null : new DownloadWriter(writerKey);
            foreach (var path in paths)
                _active.Add(path, writer);
        }

        var reservation = System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (_gate)
            {
                foreach (var path in paths)
                    _active.Remove(path);
                writer?.Released?.SetResult();
            }
        });
        return (reservation, false);
    }
}
