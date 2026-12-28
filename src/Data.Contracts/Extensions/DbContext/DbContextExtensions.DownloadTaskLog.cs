using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Reaparr.Data.Contracts;

public static partial class DbContextExtensions
{
    public static async Task<Result<List<DownloadTaskLogBase>>> GetDownloadTaskLogsAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey downloadTaskKey,
        int? sinceId,
        int? take,
        CancellationToken ct
    )
    {
        var logs = QueryDownloadTaskLogs(dbContext, downloadTaskKey);
        if (logs is null)
            return Result
                .Fail("DownloadTaskLog of type {DownloadTaskType} not implemented", downloadTaskKey.Type)
                .LogError();

        return await Result.Try(() =>
            logs.ApplyWhere(sinceId != null, x => x.Id > sinceId)
                .OrderBy(x => x.Id)
                .ApplyTake(take ?? 0)
                .ToListAsync(ct)
        );
    }

    public static async Task<Result<int>> DeleteDownloadTaskLogsAsync(
        this IReaparrDbContext dbContext,
        DownloadTaskKey downloadTaskKey,
        CancellationToken ct
    )
    {
        var logs = QueryDownloadTaskLogs(dbContext, downloadTaskKey);
        if (logs is null)
            return Result
                .Fail("DownloadTaskLog of type {DownloadTaskType} not implemented", downloadTaskKey.Type)
                .LogError();

        return await Result.Try(() => logs.ExecuteDeleteAsync(ct));
    }

    private static IQueryable<DownloadTaskLogBase>? QueryDownloadTaskLogs(IReaparrDbContext db, DownloadTaskKey key) =>
        key.Type switch
        {
            DownloadTaskType.Movie or DownloadTaskType.MovieData => db.DownloadTaskMovieFileLogs.Where(x =>
                (key.Type == DownloadTaskType.Movie ? x.DownloadTaskMovieId : x.DownloadTaskFileId) == key.Id
                && x.DownloadTaskFile!.PlexServerId == key.PlexServerId
                && x.DownloadTaskFile.PlexLibraryId == key.PlexLibraryId
            ),
            DownloadTaskType.TvShow
            or DownloadTaskType.Season
            or DownloadTaskType.Episode
            or DownloadTaskType.EpisodeData => db.DownloadTaskTvShowEpisodeFileLogs.Where(x =>
                (
                    key.Type == DownloadTaskType.TvShow ? x.DownloadTaskTvShowId
                    : key.Type == DownloadTaskType.Season ? x.DownloadTaskTvShowSeasonId
                    : key.Type == DownloadTaskType.Episode ? x.DownloadTaskTvShowEpisodeId
                    : x.DownloadTaskFileId
                ) == key.Id
                && x.DownloadTaskFile!.PlexServerId == key.PlexServerId
                && x.DownloadTaskFile.PlexLibraryId == key.PlexLibraryId
            ),
            DownloadTaskType.MusicArtist
            or DownloadTaskType.MusicAlbum
            or DownloadTaskType.MusicTrack
            or DownloadTaskType.MusicTrackData => db.DownloadTaskTrackFileLogs.Where(x =>
                (
                    key.Type == DownloadTaskType.MusicArtist ? x.DownloadTaskArtistId
                    : key.Type == DownloadTaskType.MusicAlbum ? x.DownloadTaskAlbumId
                    : key.Type == DownloadTaskType.MusicTrack ? x.DownloadTaskTrackId
                    : x.DownloadTaskFileId
                ) == key.Id
                && x.DownloadTaskFile!.PlexServerId == key.PlexServerId
                && x.DownloadTaskFile.PlexLibraryId == key.PlexLibraryId
            ),
            DownloadTaskType.PhotoFolder => QueryPhotoFolderLogs(db, key),
            DownloadTaskType.PhotoAsset => db.DownloadTaskPhotoImageFileLogs.Where(x =>
                x.DownloadTaskFileId == key.Id
                && x.DownloadTaskFile!.PlexServerId == key.PlexServerId
                && x.DownloadTaskFile.PlexLibraryId == key.PlexLibraryId
            ),
            DownloadTaskType.OtherVideo or DownloadTaskType.OtherVideoData => db.DownloadTaskOtherVideoFileLogs.Where(
                x =>
                    (key.Type == DownloadTaskType.OtherVideo ? x.DownloadTaskOtherVideoId : x.DownloadTaskFileId)
                        == key.Id
                    && x.DownloadTaskFile!.PlexServerId == key.PlexServerId
                    && x.DownloadTaskFile.PlexLibraryId == key.PlexLibraryId
            ),
            _ => null,
        };

    public static async Task CreateDownloadClientLog(
        this IReaparrDbContext dbContext,
        DownloadTaskKey downloadTaskKey,
        NotificationLevel logLevel,
        DownloadStatus status,
        string message
    )
    {
        EntityEntry? entry = null;
        if (downloadTaskKey.Type is DownloadTaskType.MovieData)
        {
            var parentId = await dbContext
                .DownloadTaskMovieFile.Where(x => x.Id == downloadTaskKey.Id)
                .Select(x => x.ParentId)
                .FirstOrDefaultAsync(CancellationToken.None);
            entry = dbContext.DownloadTaskMovieFileLogs.Add(
                new DownloadTaskMovieFileLog
                {
                    Message = message,
                    LogLevel = logLevel,
                    Status = status,
                    DownloadTaskFileId = downloadTaskKey.Id,
                    DownloadTaskMovieId = parentId,
                    CreatedAt = DateTime.UtcNow,
                }
            );
        }

        if (downloadTaskKey.Type is DownloadTaskType.EpisodeData)
        {
            var ids = await dbContext
                .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == downloadTaskKey.Id)
                .Select(x => new
                {
                    EpisodeId = x.ParentId,
                    SeasonId = x.Parent!.ParentId,
                    TvShowId = x.Parent.Parent!.ParentId,
                })
                .FirstOrDefaultAsync(CancellationToken.None);

            entry = dbContext.DownloadTaskTvShowEpisodeFileLogs.Add(
                new DownloadTaskTvShowEpisodeFileLog
                {
                    Message = message,
                    LogLevel = logLevel,
                    Status = status,
                    DownloadTaskFileId = downloadTaskKey.Id,
                    DownloadTaskTvShowEpisodeId = ids?.EpisodeId ?? Guid.Empty,
                    DownloadTaskTvShowSeasonId = ids?.SeasonId ?? Guid.Empty,
                    DownloadTaskTvShowId = ids?.TvShowId ?? Guid.Empty,
                    CreatedAt = DateTime.UtcNow,
                }
            );
        }

        if (downloadTaskKey.Type is DownloadTaskType.MusicTrackData)
        {
            var ids = await dbContext
                .DownloadTaskMusicTrackFiles.Where(x => x.Id == downloadTaskKey.Id)
                .Select(x => new
                {
                    TrackId = x.ParentId,
                    AlbumId = x.Parent!.ParentId,
                    ArtistId = x.Parent.Parent!.ParentId,
                })
                .FirstOrDefaultAsync(CancellationToken.None);

            entry = await dbContext.DownloadTaskTrackFileLogs.AddAsync(
                new DownloadTaskTrackFileLog
                {
                    Message = message,
                    LogLevel = logLevel,
                    Status = status,
                    DownloadTaskFileId = downloadTaskKey.Id,
                    DownloadTaskTrackId = ids?.TrackId ?? Guid.Empty,
                    DownloadTaskAlbumId = ids?.AlbumId ?? Guid.Empty,
                    DownloadTaskArtistId = ids?.ArtistId ?? Guid.Empty,
                    CreatedAt = DateTime.UtcNow,
                }
            );
        }

        if (downloadTaskKey.Type is DownloadTaskType.PhotoAsset)
        {
            entry = await dbContext.DownloadTaskPhotoImageFileLogs.AddAsync(
                new DownloadTaskPhotoImageFileLog
                {
                    Message = message,
                    LogLevel = logLevel,
                    Status = status,
                    DownloadTaskFileId = downloadTaskKey.Id,
                    CreatedAt = DateTime.UtcNow,
                }
            );
        }

        if (downloadTaskKey.Type is DownloadTaskType.OtherVideoData)
        {
            var parentId = await dbContext
                .DownloadTaskOtherVideoFiles.Where(x => x.Id == downloadTaskKey.Id)
                .Select(x => x.ParentId)
                .FirstOrDefaultAsync(CancellationToken.None);
            entry = await dbContext.DownloadTaskOtherVideoFileLogs.AddAsync(
                new DownloadTaskOtherVideoFileLog
                {
                    Message = message,
                    LogLevel = logLevel,
                    Status = status,
                    DownloadTaskFileId = downloadTaskKey.Id,
                    DownloadTaskOtherVideoId = parentId,
                    CreatedAt = DateTime.UtcNow,
                }
            );
        }

        await dbContext.SaveChangesAsync(CancellationToken.None);

        // The next media table can generate the same ID in the shared log identity map.
        if (entry is not null)
            entry.State = EntityState.Detached;
    }

    public static Task CreateDownloadClientLogs(
        this IReaparrDbContext dbContext,
        IEnumerable<DownloadTaskLogBase> logs,
        CancellationToken cancellationToken = default
    )
    {
        // Separate log tables can generate the same ID, so mixed batches cannot share EF's identity map.
        return logs switch
        {
            IList<DownloadTaskMovieFileLog> movies => dbContext.BulkInsertAsync(
                movies,
                cancellationToken: cancellationToken
            ),
            IList<DownloadTaskTvShowEpisodeFileLog> episodes => dbContext.BulkInsertAsync(
                episodes,
                cancellationToken: cancellationToken
            ),
            IList<DownloadTaskTrackFileLog> tracks => dbContext.BulkInsertAsync(
                tracks,
                cancellationToken: cancellationToken
            ),
            IList<DownloadTaskPhotoImageFileLog> photos => dbContext.BulkInsertAsync(
                photos,
                cancellationToken: cancellationToken
            ),
            IList<DownloadTaskOtherVideoFileLog> videos => dbContext.BulkInsertAsync(
                videos,
                cancellationToken: cancellationToken
            ),
            _ => InsertMixedLogsAsync(dbContext, logs, cancellationToken),
        };
    }

    private static async Task InsertMixedLogsAsync(
        IReaparrDbContext dbContext,
        IEnumerable<DownloadTaskLogBase> logs,
        CancellationToken cancellationToken
    )
    {
        List<DownloadTaskMovieFileLog>? movies = null;
        List<DownloadTaskTvShowEpisodeFileLog>? episodes = null;
        List<DownloadTaskTrackFileLog>? tracks = null;
        List<DownloadTaskPhotoImageFileLog>? photos = null;
        List<DownloadTaskOtherVideoFileLog>? videos = null;
        foreach (var log in logs)
        {
            switch (log)
            {
                case DownloadTaskMovieFileLog movie:
                    (movies ??= []).Add(movie);
                    break;
                case DownloadTaskTvShowEpisodeFileLog episode:
                    (episodes ??= []).Add(episode);
                    break;
                case DownloadTaskTrackFileLog track:
                    (tracks ??= []).Add(track);
                    break;
                case DownloadTaskPhotoImageFileLog photo:
                    (photos ??= []).Add(photo);
                    break;
                case DownloadTaskOtherVideoFileLog video:
                    (videos ??= []).Add(video);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(logs));
            }
        }

        if (movies is not null)
            await dbContext.BulkInsertAsync(movies, cancellationToken: cancellationToken);
        if (episodes is not null)
            await dbContext.BulkInsertAsync(episodes, cancellationToken: cancellationToken);
        if (tracks is not null)
            await dbContext.BulkInsertAsync(tracks, cancellationToken: cancellationToken);
        if (photos is not null)
            await dbContext.BulkInsertAsync(photos, cancellationToken: cancellationToken);
        if (videos is not null)
            await dbContext.BulkInsertAsync(videos, cancellationToken: cancellationToken);
    }

    private static IQueryable<DownloadTaskPhotoImageFileLog> QueryPhotoFolderLogs(
        IReaparrDbContext dbContext,
        DownloadTaskKey key
    )
    {
        // EF cannot express recursive traversal. Keep the subtree as the outer loop so SQLite
        // seeks its children and files by parent ID instead of scanning sibling folders.
        var format = $$"""
            SELECT * FROM (
            WITH RECURSIVE subtree AS (
                SELECT "{{nameof(DownloadTaskPhotoFolder.Id)}}", "{{nameof(
                DownloadTaskPhotoFolder.PlexServerId
            )}}", "{{nameof(DownloadTaskPhotoFolder.PlexLibraryId)}}"
                FROM "{{nameof(IReaparrDbContext.DownloadTaskPhotoFolders)}}"
                WHERE "{{nameof(DownloadTaskPhotoFolder.Id)}}" = {0}
                  AND "{{nameof(DownloadTaskPhotoFolder.PlexServerId)}}" = {1}
                  AND "{{nameof(DownloadTaskPhotoFolder.PlexLibraryId)}}" = {2}
                UNION
                SELECT child."{{nameof(DownloadTaskPhotoFolder.Id)}}", subtree."{{nameof(
                DownloadTaskPhotoFolder.PlexServerId
            )}}", subtree."{{nameof(DownloadTaskPhotoFolder.PlexLibraryId)}}"
                FROM subtree
                CROSS JOIN "{{nameof(IReaparrDbContext.DownloadTaskPhotoFolders)}}" AS child
                  INDEXED BY "IX_{{nameof(IReaparrDbContext.DownloadTaskPhotoFolders)}}_{{nameof(DownloadTaskPhotoFolder.ParentId)}}"
                  ON child."{{nameof(DownloadTaskPhotoFolder.ParentId)}}" = subtree."{{nameof(
                DownloadTaskPhotoFolder.Id
            )}}"
                 AND child."{{nameof(DownloadTaskPhotoFolder.PlexServerId)}}" = subtree."{{nameof(
                DownloadTaskPhotoFolder.PlexServerId
            )}}"
                 AND child."{{nameof(DownloadTaskPhotoFolder.PlexLibraryId)}}" = subtree."{{nameof(
                DownloadTaskPhotoFolder.PlexLibraryId
            )}}"
            )
            SELECT file."{{nameof(DownloadTaskPhotoImageFile.Id)}}" AS "Value"
            FROM subtree
            CROSS JOIN "{{nameof(IReaparrDbContext.DownloadTaskPhotoImageFiles)}}" AS file
              INDEXED BY "IX_{{nameof(IReaparrDbContext.DownloadTaskPhotoImageFiles)}}_{{nameof(DownloadTaskPhotoImageFile.ParentId)}}"
              ON file."{{nameof(DownloadTaskPhotoImageFile.ParentId)}}" = subtree."{{nameof(
                DownloadTaskPhotoFolder.Id
            )}}"
             AND file."{{nameof(DownloadTaskPhotoImageFile.PlexServerId)}}" = {1}
             AND file."{{nameof(DownloadTaskPhotoImageFile.PlexLibraryId)}}" = {2}
            )
            """;
        var fileIds = dbContext.SqlQuery<Guid>(
            System.Runtime.CompilerServices.FormattableStringFactory.Create(
                format,
                key.Id,
                key.PlexServerId,
                key.PlexLibraryId
            )
        );
        return dbContext.DownloadTaskPhotoImageFileLogs.Where(log => fileIds.Contains(log.DownloadTaskFileId));
    }
}
