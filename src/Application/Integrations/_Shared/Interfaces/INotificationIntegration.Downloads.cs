namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackDownloadStarted(
        Guid taskId,
        int plexServerId,
        string plexServerName,
        int plexLibraryId,
        string plexLibraryName,
        string plexLibraryType,
        string mediaTitle,
        string? torrentCategory,
        string? fileName,
        string? filePath,
        long? dataTotal
    );
    bool TrackDownloadPaused(
        Guid taskId,
        int plexServerId,
        string plexServerName,
        int plexLibraryId,
        string plexLibraryName,
        string plexLibraryType,
        string mediaTitle,
        string? torrentCategory,
        string? fileName,
        string? filePath,
        long? dataReceived,
        DownloadStatus status
    );
    bool TrackDownloadResumed(
        Guid taskId,
        int plexServerId,
        string plexServerName,
        int plexLibraryId,
        string plexLibraryName,
        string plexLibraryType,
        string mediaTitle,
        string? torrentCategory,
        string? fileName,
        string? filePath,
        long? dataReceived,
        DownloadStatus status
    );
    Task<bool> TrackDownloadStartedAsync(Guid taskId, DownloadTaskType taskType, string filePath, long? dataTotal);
    Task<bool> TrackDownloadPausedAsync(Guid taskId, DownloadTaskType taskType, DownloadStatus status);
    Task<bool> TrackDownloadResumedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        DownloadStatus status,
        string filePath,
        long? dataReceived
    );
    Task<bool> TrackDownloadFinishedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        long? dataReceived,
        string? fileName,
        string? filePath
    );
    Task<bool> TrackDownloadCompletedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        long? dataReceived,
        string? fileName,
        string? filePath,
        long? finalBytes
    );
    Task<bool> TrackDownloadFailedAsync(
        Guid taskId,
        DownloadTaskType taskType,
        DownloadStatus status,
        long? dataTotal,
        long? dataReceived,
        string? fileName,
        string? filePath,
        DownloadNotificationReason reason
    );
}
