namespace Reaparr.Application;

/// <summary>Coordinates source and output paths for download writers, moves and destructive cleanup.</summary>
public sealed class DownloadOutputPaths(IFile file)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DownloadWriter?> _active = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
    );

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
            var partial = Path.GetFullPath(task.DownloadFilePath);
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
            paths.Add(Path.GetFullPath(task.DestinationFilePath));
        if (stagingPath is not null)
            paths.Add(Path.GetFullPath(stagingPath));
        return await TryReserveAsync(db, task, paths, cancellationToken, null, TryReserve(paths).Reservation);
    }

    internal Task<IDisposable?> TryReserveAsync(
        IReaparrDbContext db,
        DownloadTaskFileBase task,
        CancellationToken cancellationToken
    )
    {
        var partial = Path.GetFullPath(task.DownloadFilePath);
        var paths = new HashSet<string>(_active.Comparer) { partial, partial.RemoveReapTempSuffix() };
        if (task.DirectDownloadSnapshot is { FileName.Length: > 0 } snapshot)
        {
            paths.Add(Path.GetFullPath(snapshot.FileName));
            paths.Add(Path.GetFullPath(snapshot.FileName + snapshot.DownloadingFileExtension));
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
        var partial = Path.GetFullPath(task.DownloadFilePath);
        var paths = new HashSet<string>(_active.Comparer)
        {
            partial,
            partial.RemoveReapTempSuffix(),
            Path.GetFullPath(task.GetLegacyPartialPath()),
        };
        if (stagingPath is not null)
            paths.Add(Path.GetFullPath(stagingPath));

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
                var plain = Path.GetFullPath(Path.Combine(directory, name));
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
                var path = Path.GetFullPath(Path.Combine(directory, candidate));
                return paths.Contains(path) && file.Exists(path);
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

    internal IDisposable? TryReservePartial(string path) =>
        TryReserve(new HashSet<string>(_active.Comparer) { Path.GetFullPath(path) }).Reservation;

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
