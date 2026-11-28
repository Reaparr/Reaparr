using System.Linq.Expressions;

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
        // A child catalog match must belong to the show or artist represented by the queue root.
        var seasons = UniqueSources(dbContext.PlexTvShowSeason, season => season.TvShowId);
        var episodes = UniqueSources(dbContext.PlexTvShowEpisodes, episode => episode.TvShowId);
        var albums = UniqueSources(dbContext.PlexMusicAlbums, album => album.PlexArtistId);
        var tracks = UniqueSources(dbContext.PlexMusicTracks, track => track.PlexAlbum!.PlexArtistId);

        var queue = MediaRows(dbContext.DownloadTaskMovie, PlexMediaType.Movie, UniqueSources(dbContext.PlexMovies))
            .Concat(MediaRows(dbContext.DownloadTaskTvShow, PlexMediaType.TvShow, UniqueSources(dbContext.PlexTvShows)))
            .Concat(MediaRows(dbContext.DownloadTaskTvShowSeason, PlexMediaType.Season, seasons, hasParent: true))
            .Concat(MediaRows(dbContext.DownloadTaskTvShowEpisode, PlexMediaType.Episode, episodes, hasParent: true))
            .Concat(
                MediaRows(
                    dbContext.DownloadTaskMusicArtists,
                    PlexMediaType.MusicArtist,
                    UniqueSources(dbContext.PlexMusicArtists)
                )
            )
            .Concat(MediaRows(dbContext.DownloadTaskMusicAlbums, PlexMediaType.MusicAlbum, albums, hasParent: true))
            .Concat(MediaRows(dbContext.DownloadTaskMusicTracks, PlexMediaType.MusicTrack, tracks, hasParent: true))
            .Concat(
                MediaRows(
                    dbContext.DownloadTaskOtherVideos,
                    PlexMediaType.OtherVideos,
                    UniqueSources(dbContext.PlexOtherVideos)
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

        // Photos remain visible when disabled; their filesystem folders have no album identity.
        var rows = await queue
            .Where(x =>
                x.MediaType == PlexMediaType.PhotoAlbum
                || x.MediaType == PlexMediaType.PhotoImage
                || (
                    dbContext.PlexLibraries.Any(library => library.Id == x.PlexLibraryId)
                    && dbContext.PlexServers.Any(server => server.Id == x.ServerId)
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
        var media = tasks.Select(task => new
        {
            Task = task,
            MediaId = (int?)null,
            RootId = (int?)null,
        });
        if (catalog is not null)
        {
            // A left join keeps queue rows whose catalog identity is missing or ambiguous.
            media =
                from task in tasks
                join item in catalog
                    on new
                    {
                        task.PlexServerId,
                        task.PlexLibraryId,
                        task.PlexApiRatingKey,
                    } equals new
                    {
                        item.PlexServerId,
                        item.PlexLibraryId,
                        item.PlexApiRatingKey,
                    }
                    into matches
                from item in matches.DefaultIfEmpty()
                select new
                {
                    Task = task,
                    MediaId = (int?)item!.Id,
                    item.RootId,
                };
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
                CatalogRootId = match.RootId,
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
            CatalogRootId = null,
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
            // The detail URL uses the root ID. A child ID is only a reveal target within that root;
            // files inherit it from the media task that owns them.
            var mediaId = parent is null ? row.MediaId : null;
            int? childId = null;
            if (parent?.MediaId is int rootId && parent.PlexLibraryId == row.PlexLibraryId && row.ServerId == roots.Key)
            {
                mediaId = rootId;
                childId =
                    row.IsFile ? parent.ChildId
                    : row.CatalogRootId == rootId ? row.MediaId
                    : null;
            }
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
                ChildId = childId,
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
                    dto.Percentage += progress.Percentage;
                    row.DownloadSpeed = Math.Max(row.DownloadSpeed, child.DownloadSpeed);
                    row.TransferSpeed = Math.Max(row.TransferSpeed, child.TransferSpeed);
                    row.TransferBytes += child.TransferBytes;
                }

                if (statuses.Count == 0)
                    return dto;

                dto.Status = DownloadTaskActions.Aggregate(statuses);
                dto.Percentage /= statuses.Count;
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
            if (row.IsFile)
                dto.Percentage =
                    phase == DownloadTaskPhase.Completed ? 100m : DataFormat.GetPercentage(bytes, dto.DataTotal);
            if (phase == DownloadTaskPhase.Completed)
                dto.TimeRemaining = 0;
            else if (transferring || !row.IsFile)
                dto.TimeRemaining = DataFormat.GetTimeRemaining(dto.DataTotal - bytes, dto.DownloadSpeed);
            return dto;
        }
    }

    private static IQueryable<CatalogItem> UniqueSources<T>(
        IQueryable<T> catalog,
        Expression<Func<T, int?>>? rootId = null
    )
        where T : BasePlexMedia
    {
        rootId ??= _ => null;
        return from item in catalog
            group item by new
            {
                item.PlexServerId,
                item.PlexLibraryId,
                item.PlexApiRatingKey,
            } into matches
            where matches.Count() == 1
            select new CatalogItem
            {
                PlexServerId = matches.Key.PlexServerId,
                PlexLibraryId = matches.Key.PlexLibraryId,
                PlexApiRatingKey = matches.Key.PlexApiRatingKey,
                Id = matches.Max(x => x.Id),
                RootId = matches.AsQueryable().Max(rootId),
            };
    }

    private sealed record CatalogItem
    {
        public required int Id { get; init; }
        public required int PlexServerId { get; init; }
        public required int PlexLibraryId { get; init; }
        public required int PlexApiRatingKey { get; init; }
        public required int? RootId { get; init; }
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
        public int? CatalogRootId { get; init; }
        public bool IsFile { get; init; }
        public long TransferBytes { get; set; }
        public long TransferSpeed { get; set; }
    }
}
