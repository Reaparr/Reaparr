namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public bool TrackDownloadStarted(
        Guid taskId,
        int serverId,
        string serverName,
        int libraryId,
        string libraryName,
        string libraryType,
        string mediaTitle,
        string? category,
        string? fileName,
        string? filePath,
        long? dataTotal
    ) =>
        PublishDownload(
            NotificationEvent.DownloadStarted,
            taskId,
            serverId,
            serverName,
            libraryId,
            libraryName,
            libraryType,
            mediaTitle,
            DownloadStatus.Downloading,
            fileName,
            filePath,
            dataTotal,
            null,
            null,
            category
        );

    public bool TrackDownloadPaused(
        Guid taskId,
        int serverId,
        string serverName,
        int libraryId,
        string libraryName,
        string libraryType,
        string mediaTitle,
        string? category,
        string? fileName,
        string? filePath,
        long? dataReceived,
        DownloadStatus status
    ) =>
        PublishDownload(
            NotificationEvent.DownloadPaused,
            taskId,
            serverId,
            serverName,
            libraryId,
            libraryName,
            libraryType,
            mediaTitle,
            status,
            fileName,
            filePath,
            null,
            dataReceived,
            null,
            category
        );

    public bool TrackDownloadResumed(
        Guid taskId,
        int serverId,
        string serverName,
        int libraryId,
        string libraryName,
        string libraryType,
        string mediaTitle,
        string? category,
        string? fileName,
        string? filePath,
        long? dataReceived,
        DownloadStatus status
    ) =>
        PublishDownload(
            NotificationEvent.DownloadResumed,
            taskId,
            serverId,
            serverName,
            libraryId,
            libraryName,
            libraryType,
            mediaTitle,
            status,
            fileName,
            filePath,
            null,
            dataReceived,
            null,
            category
        );

    public Task<bool> TrackDownloadStartedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        string filePath,
        long? dataTotal
    ) =>
        PublishDownloadAsync(
            NotificationEvent.DownloadStarted,
            taskId,
            taskType,
            DownloadStatus.Downloading,
            Path.GetFileName(filePath),
            filePath,
            dataTotal: dataTotal
        );

    public Task<bool> TrackDownloadPausedAsync(Guid taskId, DownloadTaskType taskType, DownloadStatus status) =>
        PublishDownloadAsync(NotificationEvent.DownloadPaused, taskId, taskType, status);

    public Task<bool> TrackDownloadResumedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        DownloadStatus status,
        string filePath,
        long? dataReceived
    ) =>
        PublishDownloadAsync(
            NotificationEvent.DownloadResumed,
            taskId,
            taskType,
            status,
            Path.GetFileName(filePath),
            filePath,
            dataReceived: dataReceived
        );

    public Task<bool> TrackDownloadFinishedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        long? dataReceived,
        string? fileName,
        string? filePath
    ) =>
        PublishDownloadAsync(
            NotificationEvent.DownloadFinished,
            taskId,
            taskType,
            DownloadStatus.DownloadFinished,
            fileName,
            filePath,
            dataReceived: dataReceived
        );

    public Task<bool> TrackDownloadCompletedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        long? dataReceived,
        string? fileName,
        string? filePath,
        long? finalBytes
    ) =>
        PublishDownloadAsync(
            NotificationEvent.DownloadCompleted,
            taskId,
            taskType,
            DownloadStatus.Completed,
            fileName,
            filePath,
            dataReceived: dataReceived,
            finalBytes: finalBytes
        );

    public Task<bool> TrackDownloadFailedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        DownloadStatus status,
        long? dataTotal,
        long? dataReceived,
        string? fileName,
        string? filePath,
        DownloadNotificationReason reason
    ) =>
        PublishDownloadAsync(
            NotificationEvent.DownloadFailed,
            taskId,
            taskType,
            status,
            fileName,
            filePath,
            dataTotal,
            dataReceived,
            reason: reason
        );

    private async Task<bool> PublishDownloadAsync(
        NotificationEvent eventType,
        Guid taskId,
        DownloadTaskType taskType,
        DownloadStatus status,
        string? fileName = null,
        string? filePath = null,
        long? dataTotal = null,
        long? dataReceived = null,
        long? finalBytes = null,
        DownloadNotificationReason? reason = null
    )
    {
        var result = await Result.Try(async Task<object?> () =>
        {
            using var dbContext = await _dbContextFactory.CreateAsync();
            DownloadTaskFileBase? task = taskType switch
            {
                DownloadTaskType.MovieData => await dbContext
                    .DownloadTaskMovieFile.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .Include(x => x.SonarrIntegration)
                    .Include(x => x.RadarrIntegration)
                    .FirstOrDefaultAsync(x => x.Id == taskId, CancellationToken.None),
                DownloadTaskType.EpisodeData => await dbContext
                    .DownloadTaskTvShowEpisodeFile.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .Include(x => x.SonarrIntegration)
                    .Include(x => x.RadarrIntegration)
                    .FirstOrDefaultAsync(x => x.Id == taskId, CancellationToken.None),
                DownloadTaskType.PhotoImage => await dbContext
                    .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
                    .Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .Include(x => x.SonarrIntegration)
                    .Include(x => x.RadarrIntegration)
                    .FirstOrDefaultAsync(x => x.Id == taskId, CancellationToken.None),
                DownloadTaskType.MusicTrackData => await dbContext
                    .DownloadTaskMusicTrackFiles.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .Include(x => x.SonarrIntegration)
                    .Include(x => x.RadarrIntegration)
                    .FirstOrDefaultAsync(x => x.Id == taskId, CancellationToken.None),
                DownloadTaskType.OtherVideoData => await dbContext
                    .DownloadTaskOtherVideoFiles.Include(x => x.PlexServer)
                    .Include(x => x.PlexLibrary)
                    .Include(x => x.SonarrIntegration)
                    .Include(x => x.RadarrIntegration)
                    .FirstOrDefaultAsync(x => x.Id == taskId, CancellationToken.None),
                _ => null,
            };
            if (task is null || task.PlexServer is null || task.PlexLibrary is null)
                return null;
            if (eventType == NotificationEvent.DownloadPaused)
            {
                fileName = task.FileName;
                filePath = status == DownloadStatus.AutoMovePaused ? task.DestinationFilePath : task.DownloadFilePath;
                dataReceived = task.DataReceived > 0 ? task.DataReceived : null;
            }
            return BuildDownloadData(
                task.Id,
                task.PlexServerId,
                task.PlexServer.Name,
                task.PlexLibraryId,
                task.PlexLibrary.Title,
                task.PlexLibrary.Type.ToString(),
                task.FullTitle,
                status.ToString(),
                fileName,
                filePath,
                dataTotal,
                dataReceived,
                finalBytes,
                task.SonarrIntegration?.Category ?? task.RadarrIntegration?.Category,
                reason
            );
        });
        if (result.IsCancelledOrFailed)
        {
            result.LogIfFailed();
            return false;
        }
        return result.Value is { } data && TryPublish(eventType, data);
    }

    private bool PublishDownload(
        NotificationEvent eventType,
        Guid taskId,
        int serverId,
        string serverName,
        int libraryId,
        string libraryName,
        string libraryType,
        string mediaTitle,
        DownloadStatus status,
        string? fileName,
        string? filePath,
        long? dataTotal,
        long? dataReceived,
        long? finalBytes,
        string? category,
        DownloadNotificationReason? reason = null
    ) =>
        TryPublish(
            eventType,
            BuildDownloadData(
                taskId,
                serverId,
                serverName,
                libraryId,
                libraryName,
                libraryType,
                mediaTitle,
                status.ToString(),
                fileName,
                filePath,
                dataTotal,
                dataReceived,
                finalBytes,
                category,
                reason
            )
        );

    private static object BuildDownloadData(
        Guid taskId,
        int serverId,
        string serverName,
        int libraryId,
        string libraryName,
        string libraryType,
        string mediaTitle,
        string status,
        string? fileName,
        string? filePath,
        long? dataTotal,
        long? dataReceived,
        long? finalBytes,
        string? category,
        DownloadNotificationReason? reason
    ) =>
        new
        {
            DownloadTaskId = taskId,
            PlexServerId = serverId,
            PlexServerDisplayName = serverName,
            PlexLibraryId = libraryId,
            PlexLibraryDisplayName = libraryName,
            PlexLibraryType = libraryType,
            MediaDisplayName = mediaTitle,
            DownloadStatus = status,
            FileName = fileName,
            FilePath = filePath,
            DataTotal = dataTotal,
            DataReceived = dataReceived,
            FinalBytes = finalBytes,
            TorrentCategory = category,
            Reason = reason,
        };
}
