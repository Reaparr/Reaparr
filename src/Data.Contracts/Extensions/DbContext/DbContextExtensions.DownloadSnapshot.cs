namespace Reaparr.Data.Contracts;

public static partial class DbContextExtensions
{
    /// <summary>
    /// Builds the full Downloads HTTP snapshot for one server or, when no server is specified, all servers.
    /// </summary>
    /// <remarks>
    /// Reads only queue progress and source IDs, without loading full download task entities.
    /// Source IDs let the browser open media details directly; they are not part of the SignalR progress patches.
    /// </remarks>
    public static async Task<List<ServerDownloadProgressDTO>> GetDownloadSnapshotByServerAsync(
        this IReaparrDbContext dbContext,
        int plexServerId = 0,
        CancellationToken cancellationToken = default
    )
    {
        var queue = MediaRows(dbContext.DownloadTaskMovie, PlexMediaType.Movie, CatalogSources(dbContext.PlexMovies))
            .Concat(
                MediaRows(dbContext.DownloadTaskTvShow, PlexMediaType.TvShow, CatalogSources(dbContext.PlexTvShows))
            )
            .Concat(MediaRows(dbContext.DownloadTaskTvShowSeason, PlexMediaType.Season, catalog: null, hasParent: true))
            .Concat(
                MediaRows(dbContext.DownloadTaskTvShowEpisode, PlexMediaType.Episode, catalog: null, hasParent: true)
            )
            .Concat(
                MediaRows(
                    dbContext.DownloadTaskMusicArtists,
                    PlexMediaType.MusicArtist,
                    CatalogSources(dbContext.PlexMusicArtists)
                )
            )
            .Concat(
                MediaRows(dbContext.DownloadTaskMusicAlbums, PlexMediaType.MusicAlbum, catalog: null, hasParent: true)
            )
            .Concat(
                MediaRows(dbContext.DownloadTaskMusicTracks, PlexMediaType.MusicTrack, catalog: null, hasParent: true)
            )
            .Concat(
                MediaRows(
                    dbContext.DownloadTaskOtherVideos,
                    PlexMediaType.OtherVideos,
                    CatalogSources(dbContext.PlexOtherVideos)
                )
            )
            .Concat(
                MediaRows(dbContext.DownloadTaskPhotoFolders, PlexMediaType.PhotoAlbum, catalog: null, hasParent: true)
            )
            .Concat(FileRows(dbContext.DownloadTaskMovieFile, PlexMediaType.Movie))
            .Concat(FileRows(dbContext.DownloadTaskTvShowEpisodeFile, PlexMediaType.Episode))
            .Concat(FileRows(dbContext.DownloadTaskMusicTrackFiles, PlexMediaType.MusicTrack))
            .Concat(FileRows(dbContext.DownloadTaskOtherVideoFiles, PlexMediaType.OtherVideos))
            .Concat(FileRows(dbContext.DownloadTaskPhotoImageFiles, PlexMediaType.PhotoImage));

        if (plexServerId > 0)
            queue = queue.Where(x => x.ServerId == plexServerId);

        // Photos remain visible when disabled, but no queue rows survive a pending server deletion.
        var rows = await queue
            .IgnoreQueryFilters(["IsEnabled"])
            .Where(x =>
                dbContext.PlexServers.Any(server =>
                    server.Id == x.ServerId
                    && (
                        x.MediaType == PlexMediaType.PhotoAlbum
                        || x.MediaType == PlexMediaType.PhotoImage
                        || (
                            server.IsEnabled
                            && dbContext.PlexLibraries.Any(library =>
                                library.Id == x.PlexLibraryId && library.IsEnabled
                            )
                        )
                    )
                )
            )
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
        var childrenByParent = rows.ToLookup(row => row.ParentId);
        return childrenByParent[null]
            .GroupBy(row => row.ServerId)
            .Select(server => BuildServerSnapshot(server, childrenByParent))
            .ToList();
    }

    private static IQueryable<SnapshotRow> MediaRows<T>(
        IQueryable<T> tasks,
        PlexMediaType type,
        IQueryable<CatalogItem>? catalog,
        bool hasParent = false
    )
        where T : DownloadTaskParentBase
    {
        var media = tasks.Select(task => new { Task = task, MediaId = (int?)null });
        if (catalog is not null)
        {
            // Probe the indexed key for each queued root, not every item in every Plex library.
            // Missing and ambiguous identities must both leave the queue row without a link.
            media = tasks.Select(task => new
            {
                Task = task,
                MediaId = catalog
                    .Where(item =>
                        item.PlexApiRatingKey == task.PlexApiRatingKey
                        && item.PlexServerId == task.PlexServerId
                        && item.PlexLibraryId == task.PlexLibraryId
                    )
                    .GroupBy(item => item.PlexApiRatingKey)
                    .Where(matches => matches.Count() == 1)
                    .Select(matches => (int?)matches.Max(item => item.Id))
                    .FirstOrDefault(),
            });
        }

        return from match in media
            let task = match.Task
            select new SnapshotRow
            {
                ParentId = hasParent ? EF.Property<Guid?>(task, nameof(DownloadTaskPhotoFolder.ParentId)) : null,
                ServerId = task.PlexServerId,
                CreatedAt = task.CreatedAt,
                IsFile = false,
                TransferBytes = 0,
                TransferSpeed = 0,
                Id = task.Id,
                Title = task.Title,
                MediaType = type,
                Status = task.DownloadStatus,
                DataReceived = 0,
                DataTotal = 0,
                DownloadSpeed = 0,
                TimeRemaining = 0,
                MediaId = match.MediaId,
                PlexLibraryId = task.PlexLibraryId,
            };
    }

    private static IQueryable<SnapshotRow> FileRows<T>(IQueryable<T> files, PlexMediaType type)
        where T : DownloadTaskFileBase =>
        from task in files
        select new SnapshotRow
        {
            ParentId = EF.Property<Guid>(task, nameof(DownloadTaskMovieFile.ParentId)),
            ServerId = task.PlexServerId,
            CreatedAt = task.CreatedAt,
            IsFile = true,
            TransferBytes = task.FileDataTransferred,
            TransferSpeed = task.FileTransferSpeed,
            Id = task.Id,
            Title = task.Title,
            MediaType = type,
            Status = task.DownloadStatus,
            DataReceived = task.DataReceived,
            DataTotal = task.DataTotal,
            DownloadSpeed = task.DownloadSpeed,
            TimeRemaining = task.TimeRemaining,
            MediaId = null,
            PlexLibraryId = task.PlexLibraryId,
        };

    private static ServerDownloadProgressDTO BuildServerSnapshot(
        IGrouping<int, SnapshotRow> roots,
        ILookup<Guid?, SnapshotRow> childrenByParent
    )
    {
        var fileCount = 0;
        var downloads = roots.Select(root => BuildNode(root, null)).ToList();

        return new ServerDownloadProgressDTO
        {
            Id = roots.Key,
            Downloads = downloads,
            DownloadableTasksCount = fileCount,
        };

        DownloadProgressDTO BuildNode(SnapshotRow row, DownloadProgressDTO? parent)
        {
            var mediaId =
                parent is null ? row.MediaId
                : parent.PlexLibraryId == row.PlexLibraryId && row.ServerId == roots.Key ? parent.MediaId
                : null;
            var dto = new DownloadProgressDTO
            {
                Id = row.Id,
                Title = row.Title,
                MediaType = row.MediaType,
                Status = row.Status,
                DataReceived = row.DataReceived,
                DataTotal = row.DataTotal,
                DownloadSpeed = row.DownloadSpeed,
                TimeRemaining = row.TimeRemaining,
                Percentage = 0,
                MediaId = mediaId,
                PlexLibraryId = mediaId.HasValue ? row.PlexLibraryId : null,
                Children = [],
            };

            if (row.IsFile)
                fileCount++;
            else
            {
                // Roll up each child once. Keep the raw speeds on the rows: a parent's phase
                // can differ from the phase displayed for its child.
                List<DownloadStatus> statuses = [];
                foreach (var child in childrenByParent[row.Id])
                {
                    var progress = BuildNode(child, dto);
                    dto.Children.Add(progress);
                    statuses.Add(progress.Status);
                    dto.DataReceived += progress.DataReceived;
                    dto.DataTotal += progress.DataTotal;
                    row.DownloadSpeed = Math.Max(row.DownloadSpeed, child.DownloadSpeed);
                    row.TransferSpeed = Math.Max(row.TransferSpeed, child.TransferSpeed);
                    row.TransferBytes += child.TransferBytes;
                }

                if (statuses.Count == 0)
                    return dto;

                dto.Status = DownloadTaskActions.Aggregate(statuses);
            }

            var phase = dto.Status.ToDownloadTaskPhase();
            var transferring = phase == DownloadTaskPhase.FileTransfer;
            var bytes = transferring ? row.TransferBytes : dto.DataReceived;
            dto.DownloadSpeed = phase switch
            {
                DownloadTaskPhase.Completed => 0,
                DownloadTaskPhase.FileTransfer => row.TransferSpeed,
                _ => row.DownloadSpeed,
            };
            dto.Percentage =
                phase == DownloadTaskPhase.Completed ? 100m : DataFormat.GetPercentage(bytes, dto.DataTotal);
            if (phase == DownloadTaskPhase.Completed)
                dto.TimeRemaining = 0;
            else if (transferring || !row.IsFile)
                dto.TimeRemaining = DataFormat.GetTimeRemaining(dto.DataTotal - bytes, dto.DownloadSpeed);
            return dto;
        }
    }

    private static IQueryable<CatalogItem> CatalogSources<T>(IQueryable<T> catalog)
        where T : BasePlexMedia
    {
        return catalog.Select(item => new CatalogItem
        {
            PlexServerId = item.PlexServerId,
            PlexLibraryId = item.PlexLibraryId,
            PlexApiRatingKey = item.PlexApiRatingKey,
            Id = item.Id,
        });
    }

    private sealed record CatalogItem
    {
        public required int Id { get; init; }
        public required int PlexServerId { get; init; }
        public required int PlexLibraryId { get; init; }
        public required int PlexApiRatingKey { get; init; }
    }

    private sealed class SnapshotRow
    {
        public required Guid? ParentId { get; init; }
        public required int ServerId { get; init; }
        public required DateTime CreatedAt { get; init; }
        public Guid Id { get; init; }
        public required string Title { get; init; }
        public PlexMediaType MediaType { get; init; }
        public DownloadStatus Status { get; init; }
        public long DataReceived { get; init; }
        public long DataTotal { get; init; }
        public long DownloadSpeed { get; set; }
        public int TimeRemaining { get; init; }
        public int? MediaId { get; init; }
        public int PlexLibraryId { get; init; }
        public bool IsFile { get; init; }
        public long TransferBytes { get; set; }
        public long TransferSpeed { get; set; }
    }
}
