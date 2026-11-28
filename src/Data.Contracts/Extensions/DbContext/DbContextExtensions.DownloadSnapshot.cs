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
        var seasons = dbContext.PlexTvShowSeason.Select(x => new CatalogItem
        {
            Id = x.Id, ServerId = x.PlexServerId, LibraryId = x.PlexLibraryId,
            RatingKey = x.PlexApiRatingKey, RootId = x.TvShowId,
        });
        var episodes = dbContext.PlexTvShowEpisodes.Select(x => new CatalogItem
        {
            Id = x.Id, ServerId = x.PlexServerId, LibraryId = x.PlexLibraryId,
            RatingKey = x.PlexApiRatingKey, RootId = x.TvShowId,
        });
        var albums = dbContext.PlexMusicAlbums.Select(x => new CatalogItem
        {
            Id = x.Id, ServerId = x.PlexServerId, LibraryId = x.PlexLibraryId,
            RatingKey = x.PlexApiRatingKey, RootId = x.PlexArtistId,
        });
        var tracks = dbContext.PlexMusicTracks.Select(x => new CatalogItem
        {
            Id = x.Id, ServerId = x.PlexServerId, LibraryId = x.PlexLibraryId,
            RatingKey = x.PlexApiRatingKey, RootId = x.PlexAlbum!.PlexArtistId,
        });

        var parents = Parents(Roots(dbContext.DownloadTaskMovie), CatalogRoots(dbContext.PlexMovies), PlexMediaType.Movie)
            .Concat(Parents(Roots(dbContext.DownloadTaskTvShow), CatalogRoots(dbContext.PlexTvShows), PlexMediaType.TvShow))
            .Concat(Parents(Link(dbContext.DownloadTaskTvShowSeason, x => new() { Task = x, ParentId = x.ParentId }), seasons, PlexMediaType.Season))
            .Concat(Parents(Link(dbContext.DownloadTaskTvShowEpisode, x => new() { Task = x, ParentId = x.ParentId }), episodes, PlexMediaType.Episode))
            .Concat(Parents(Roots(dbContext.DownloadTaskMusicArtists), CatalogRoots(dbContext.PlexMusicArtists), PlexMediaType.MusicArtist))
            .Concat(Parents(Link(dbContext.DownloadTaskMusicAlbums, x => new() { Task = x, ParentId = x.ParentId }), albums, PlexMediaType.MusicAlbum))
            .Concat(Parents(Link(dbContext.DownloadTaskMusicTracks, x => new() { Task = x, ParentId = x.ParentId }), tracks, PlexMediaType.MusicTrack))
            .Concat(Parents(Roots(dbContext.DownloadTaskOtherVideos), CatalogRoots(dbContext.PlexOtherVideos), PlexMediaType.OtherVideos))
            .Concat(Parents(Link(dbContext.DownloadTaskPhotoFolders, x => new() { Task = x, ParentId = x.ParentId }), CatalogRoots(dbContext.PlexMovies.Where(_ => false)), PlexMediaType.PhotoAlbum));
        var files = Files(Link(dbContext.DownloadTaskMovieFile, x => new() { Task = x, ParentId = x.ParentId }), PlexMediaType.Movie)
            .Concat(Files(Link(dbContext.DownloadTaskTvShowEpisodeFile, x => new() { Task = x, ParentId = x.ParentId }), PlexMediaType.Episode))
            .Concat(Files(Link(dbContext.DownloadTaskMusicTrackFiles, x => new() { Task = x, ParentId = x.ParentId }), PlexMediaType.MusicTrack))
            .Concat(Files(Link(dbContext.DownloadTaskOtherVideoFiles, x => new() { Task = x, ParentId = x.ParentId }), PlexMediaType.OtherVideos))
            .Concat(Files(Link(dbContext.DownloadTaskPhotoImageFiles, x => new() { Task = x, ParentId = x.ParentId }), PlexMediaType.PhotoImage));

        // Union the scalar projections before materializing. The parent lookup then attaches each row to its queue branch.
        var rows = await parents.Concat(files).OrderBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        var childrenByParent = rows.ToLookup(row => row.ParentId);
        return childrenByParent[null].GroupBy(row => row.ServerId)
            .Select(server => BuildServerSnapshot(server, childrenByParent))
            .ToList();

        IQueryable<SnapshotRow> Parents<T>(IQueryable<TaskLink<T>> query, IQueryable<CatalogItem> catalog, PlexMediaType type)
            where T : DownloadTaskParentBase
        {
            // A left join keeps queue rows whose catalog identity is missing or ambiguous; their own match stays null.
            var unique = catalog.GroupBy(x => new { x.ServerId, x.LibraryId, x.RatingKey })
                .Where(x => x.Count() == 1)
                .Select(x => new { x.Key, Id = (int?)x.Max(item => item.Id), RootId = x.Max(item => item.RootId) });
            return
            from link in query
            let task = link.Task
            where plexServerId <= 0 || task.PlexServerId == plexServerId
            // Photos remain visible when disabled, but their filesystem groupings have no album identity.
            where type == PlexMediaType.PhotoAlbum || dbContext.PlexLibraries.Any(library => library.Id == task.PlexLibraryId)
            where type == PlexMediaType.PhotoAlbum || dbContext.PlexServers.Any(server => server.Id == task.PlexServerId)
            join item in unique on new { ServerId = task.PlexServerId, LibraryId = task.PlexLibraryId, RatingKey = task.PlexApiRatingKey } equals item.Key into sources
            from item in sources.DefaultIfEmpty()
            select new SnapshotRow
            {
                ParentId = link.ParentId,
                ServerId = task.PlexServerId,
                CreatedAt = task.CreatedAt,
                IsFile = false,
                TransferBytes = 0,
                TransferSpeed = 0,
                CatalogRootId = item!.RootId,
                Id = task.Id, Title = task.Title, MediaType = type, Status = task.DownloadStatus,
                DataReceived = 0, DataTotal = 0, DownloadSpeed = 0, TimeRemaining = 0,
                MediaId = item!.Id, PlexLibraryId = task.PlexLibraryId,
            };
        }

        IQueryable<SnapshotRow> Files<T>(IQueryable<TaskLink<T>> query, PlexMediaType type)
            where T : DownloadTaskFileBase =>
            from link in query
            let task = link.Task
            where plexServerId <= 0 || task.PlexServerId == plexServerId
            where type == PlexMediaType.PhotoImage || dbContext.PlexLibraries.Any(library => library.Id == task.PlexLibraryId)
            where type == PlexMediaType.PhotoImage || dbContext.PlexServers.Any(server => server.Id == task.PlexServerId)
            select new SnapshotRow
            {
                ParentId = link.ParentId, ServerId = task.PlexServerId, CreatedAt = task.CreatedAt,
                IsFile = true, TransferBytes = task.FileDataTransferred, TransferSpeed = task.FileTransferSpeed,
                CatalogRootId = null,
                Id = task.Id, Title = task.Title, MediaType = type, Status = task.DownloadStatus,
                DataReceived = task.DataReceived, DataTotal = task.DataTotal, DownloadSpeed = task.DownloadSpeed,
                TimeRemaining = task.TimeRemaining, MediaId = null, PlexLibraryId = task.PlexLibraryId,
            };
    }

    private static ServerDownloadProgressDTO BuildServerSnapshot(
        IGrouping<int, SnapshotRow> roots,
        ILookup<Guid?, SnapshotRow> childrenByParent
    )
    {
        var fileCount = 0;
        var downloads = new List<DownloadProgressDTO>();
        foreach (var root in roots)
            downloads.Add(BuildNode(root, null).Dto);

        return new ServerDownloadProgressDTO { Id = roots.Key, Downloads = downloads, DownloadableTasksCount = fileCount };

        (DownloadProgressDTO Dto, long Speed, long TransferSpeed, long TransferBytes) BuildNode(
            SnapshotRow row,
            DownloadProgressDTO? parent
        )
        {
            // The detail URL uses the root ID. A child ID is only a reveal target within that root;
            // files inherit it from the media task that owns them.
            var mediaId = parent is null ? row.MediaId : null;
            int? childId = null;
            if (parent?.MediaId is int rootId && parent.PlexLibraryId == row.PlexLibraryId && row.ServerId == roots.Key)
            {
                mediaId = rootId;
                childId = row.IsFile ? parent.ChildId : row.CatalogRootId == rootId ? row.MediaId : null;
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

            var speed = row.DownloadSpeed;
            var transferSpeed = row.TransferSpeed;
            var transferBytes = row.TransferBytes;
            if (row.IsFile)
            {
                fileCount++;
                var phase = dto.Status.ToDownloadTaskPhase();
                dto.Percentage = phase switch
                {
                    DownloadTaskPhase.Completed => 100m,
                    DownloadTaskPhase.FileTransfer => DataFormat.GetPercentage(transferBytes, dto.DataTotal),
                    _ => DataFormat.GetPercentage(dto.DataReceived, dto.DataTotal),
                };
                if (phase is DownloadTaskPhase.Completed or DownloadTaskPhase.FileTransfer)
                    dto.TimeRemaining = Remaining(dto, phase, transferBytes, transferSpeed);
                dto.DownloadSpeed = CurrentSpeed(speed, transferSpeed, phase);
                return (dto, speed, transferSpeed, transferBytes);
            }

            // Containers have no stored progress totals. Roll them up once from the immediate children.
            List<DownloadStatus>? statuses = null;
            foreach (var child in childrenByParent[row.Id])
            {
                var progress = BuildNode(child, dto);
                speed = Math.Max(speed, progress.Speed);
                transferSpeed = Math.Max(transferSpeed, progress.TransferSpeed);
                transferBytes += progress.TransferBytes;
                dto.DataReceived += progress.Dto.DataReceived;
                dto.DataTotal += progress.Dto.DataTotal;
                dto.Percentage += progress.Dto.Percentage;
                (statuses ??= []).Add(progress.Dto.Status);
                dto.Children.Add(progress.Dto);
            }

            if (statuses is null)
                return (dto, speed, transferSpeed, transferBytes);

            dto.Percentage /= statuses.Count;
            dto.Status = DownloadTaskActions.Aggregate(statuses);
            var aggregatePhase = dto.Status.ToDownloadTaskPhase();
            // The UI gets the speed for the current phase, but ancestors still need both raw speeds to roll up their own phase.
            dto.DownloadSpeed = speed;
            dto.TimeRemaining = Remaining(dto, aggregatePhase, transferBytes, transferSpeed);
            dto.DownloadSpeed = CurrentSpeed(speed, transferSpeed, aggregatePhase);
            return (dto, speed, transferSpeed, transferBytes);
        }
    }

    private static IQueryable<TaskLink<T>> Roots<T>(IQueryable<T> tasks) where T : DownloadTaskParentBase =>
        tasks.Select(x => new TaskLink<T> { Task = x, ParentId = null });

    private static IQueryable<TaskLink<T>> Link<T>(IQueryable<T> tasks, System.Linq.Expressions.Expression<Func<T, TaskLink<T>>> select) =>
        tasks.Select(select);

    private static IQueryable<CatalogItem> CatalogRoots<T>(IQueryable<T> media) where T : BasePlexMedia =>
        media.Select(x => new CatalogItem { Id = x.Id, ServerId = x.PlexServerId, LibraryId = x.PlexLibraryId, RatingKey = x.PlexApiRatingKey, RootId = null });

    private static int Remaining(DownloadProgressDTO dto, DownloadTaskPhase phase, long transferBytes, long transferSpeed) => phase switch
    {
        DownloadTaskPhase.Completed => 0,
        DownloadTaskPhase.FileTransfer => DataFormat.GetTimeRemaining(dto.DataTotal - transferBytes, transferSpeed),
        _ => DataFormat.GetTimeRemaining(dto.DataTotal - dto.DataReceived, dto.DownloadSpeed),
    };

    private static long CurrentSpeed(long downloadSpeed, long transferSpeed, DownloadTaskPhase phase) => phase switch
    {
        DownloadTaskPhase.Completed => 0,
        DownloadTaskPhase.FileTransfer => transferSpeed,
        _ => downloadSpeed,
    };

    private sealed record TaskLink<T>
    {
        public required T Task { get; init; }
        public required Guid? ParentId { get; init; }
    }

    private sealed record CatalogItem
    {
        public required int Id { get; init; }
        public required int ServerId { get; init; }
        public required int LibraryId { get; init; }
        public required int RatingKey { get; init; }
        public required int? RootId { get; init; }
    }

    private sealed record SnapshotRow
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
        public long DownloadSpeed { get; init; }
        public int TimeRemaining { get; init; }
        public int? MediaId { get; init; }
        public int PlexLibraryId { get; init; }
        public int? CatalogRootId { get; init; }
        public bool IsFile { get; init; }
        public long TransferBytes { get; init; }
        public long TransferSpeed { get; init; }
    }
}
