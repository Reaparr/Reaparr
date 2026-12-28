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
        CancellationToken cancellationToken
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
        if (!string.IsNullOrWhiteSpace(task.DestinationFilePath))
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
        CancellationToken cancellationToken
    )
    {
        var partial = GetIdentity(task.DownloadFilePath);
        var paths = new HashSet<string>(_active.Comparer) { partial, partial.RemoveReapTempSuffix() };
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

        bool HasRetainedFile(string directory, string name)
        {
            if (string.IsNullOrEmpty(directory))
                return false;
            var original = Path.GetFileName(name);
            if (Exists(original))
                return true;
            return name.TryClampDownloadFileName(directory) is { } clamped && clamped != original && Exists(clamped);

            bool Exists(string candidate)
            {
                var path = GetIdentity(Path.Combine(directory, candidate));
                return paths.Contains(path) && _file.Exists(path);
            }
        }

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
                            && _retainedStatuses.Contains(x.DownloadStatus)
                            // Longer UTF-8 filenames can clamp to a matching name.
                            && (
                                names == null
                                || names.Contains(x.FileName)
                                || x.FileName.Length > FilePathExtensions.MaxDownloadFileNameLength / 4
                            )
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
                });
    }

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

    private sealed record TransferSource
    {
        public required DownloadTaskKey Key { get; init; }
        public required DownloadStatus Status { get; init; }
        public required DownloadTaskDirectory Directory { get; init; }
        public required string Name { get; init; }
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
                // Even a selected row's published name can itself end in .reaptemp.
                var sharedPhoto = type == DownloadTaskType.PhotoAsset && selectedPhotos.Contains(owner.Id);
                var directory = owner.DirectoryMeta.GetDownloadDirectory(type);
                if (!string.IsNullOrEmpty(directory))
                {
                    var original = Path.Combine(directory, Path.GetFileName(owner.FileName));
                    Protect(original);
                    if (!sharedPhoto)
                        Protect(original + FilePathExtensions.TempDownloadFileSuffix, owner.Id);
                    if (owner.FileName.TryClampDownloadFileName(directory) is { } name)
                    {
                        var plain = Path.Combine(directory, name);
                        Protect(plain);
                        if (!sharedPhoto)
                            Protect(plain + FilePathExtensions.TempDownloadFileSuffix, owner.Id);
                    }
                }
                var destination = owner.DirectoryMeta.GetDestinationDirectory(type);
                if (!string.IsNullOrEmpty(destination))
                {
                    Protect(Path.Combine(destination, owner.FileName));
                    if (owner.FileName.TryClampDownloadFileName(destination) is { } destinationName)
                        Protect(Path.Combine(destination, destinationName));
                }
                if (owner.DirectDownloadSnapshot is { FileName.Length: > 0 } snapshot)
                {
                    Protect(snapshot.FileName);
                    if (!sharedPhoto)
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
