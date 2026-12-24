namespace Reaparr.Application;

/// <summary>Coordinates staging paths for download writers and destructive cleanup.</summary>
public sealed class DownloadOutputPaths
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _active = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
    );

    internal async Task<IDisposable?> TryReserveAsync(
        IReaparrDbContext db,
        DownloadTaskFileBase task,
        CancellationToken cancellationToken,
        IReadOnlySet<DownloadTaskKey>? deleting = null
    )
    {
        var partial = Path.GetFullPath(task.DownloadFilePath);
        var paths = new HashSet<string>(_active.Comparer) { partial, partial.RemoveReapTempSuffix() };
        if (deleting is not null)
            paths.Add(Path.GetFullPath(task.GetLegacyPartialPath()));
        else if (task.DirectDownloadSnapshot is { FileName.Length: > 0 } snapshot)
        {
            paths.Add(Path.GetFullPath(snapshot.FileName));
            paths.Add(Path.GetFullPath(snapshot.FileName + snapshot.DownloadingFileExtension));
        }

        // Take the writer lock first: the previous writer commits DownloadFinished before releasing it.
        // The persisted transfer phase then protects both possible sources, even after process restart.
        var reservation = TryReserve(paths);
        if (reservation is null)
            return null;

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

        IQueryable<TransferSource> Transfers<T>(IQueryable<T> files, DownloadTaskType type)
            where T : DownloadTaskFileBase =>
            files
                .IgnoreQueryFilters()
                .Where(x => x.Id != task.Id && _transferStatuses.Contains(x.DownloadStatus))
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
        TryReserve(new HashSet<string>(_active.Comparer) { Path.GetFullPath(path) });

    private IDisposable? TryReserve(HashSet<string> paths)
    {
        lock (_gate)
        {
            if (_active.Overlaps(paths))
                return null;
            _active.UnionWith(paths);
        }

        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (_gate)
                _active.ExceptWith(paths);
        });
    }
}
