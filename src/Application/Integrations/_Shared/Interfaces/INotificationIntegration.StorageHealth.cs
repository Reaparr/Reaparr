namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackStorageDestinationMissingAsync(int folderPathId);
    Task<bool> TrackStorageDestinationFoundAsync(
        int folderPathId,
        long? freeBytes,
        long? totalBytes,
        double? freePercent
    );
    Task<bool> TrackStorageSpaceLowAsync(int folderPathId, long? freeBytes, long? totalBytes, double? freePercent);
    Task<bool> TrackStorageSpaceRestoredAsync(int folderPathId, long? freeBytes, long? totalBytes, double? freePercent);
}
