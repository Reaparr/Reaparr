namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackStorageDestinationMissingAsync(int folderPathId) =>
        TrackStorageAsync(NotificationEvent.StorageDestinationMissing, folderPathId);

    public Task<bool> TrackStorageDestinationFoundAsync(
        int folderPathId,
        long? freeBytes,
        long? totalBytes,
        double? freePercent
    ) => TrackStorageAsync(NotificationEvent.StorageDestinationFound, folderPathId, freeBytes, totalBytes, freePercent);

    public Task<bool> TrackStorageSpaceLowAsync(
        int folderPathId,
        long? freeBytes,
        long? totalBytes,
        double? freePercent
    ) => TrackStorageAsync(NotificationEvent.StorageSpaceLow, folderPathId, freeBytes, totalBytes, freePercent);

    public Task<bool> TrackStorageSpaceRestoredAsync(
        int folderPathId,
        long? freeBytes,
        long? totalBytes,
        double? freePercent
    ) => TrackStorageAsync(NotificationEvent.StorageSpaceRestored, folderPathId, freeBytes, totalBytes, freePercent);

    private async Task<bool> TrackStorageAsync(
        NotificationEvent eventType,
        int folderPathId,
        long? freeBytes = null,
        long? totalBytes = null,
        double? freePercent = null
    )
    {
        var result = await Result.Try(async Task<string?> () =>
        {
            using var db = await _dbContextFactory.CreateAsync();
            return await db
                .FolderPaths.Where(x => x.Id == folderPathId)
                .Select(x => x.DisplayName)
                .SingleOrDefaultAsync(CancellationToken.None);
        });
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return false;
        }
        if (result.Value is not { } name)
            return false;
        return eventType switch
        {
            NotificationEvent.StorageDestinationMissing => TryPublish(
                eventType,
                new { FolderPathId = folderPathId, FolderName = name }
            ),
            NotificationEvent.StorageDestinationFound => TryPublish(
                eventType,
                new
                {
                    FolderPathId = folderPathId,
                    FolderName = name,
                    FreeBytes = freeBytes,
                    TotalBytes = totalBytes,
                    FreePercent = freePercent,
                }
            ),
            _ => TryPublish(
                eventType,
                new
                {
                    FolderPathId = folderPathId,
                    FolderName = name,
                    FreeBytes = freeBytes,
                    TotalBytes = totalBytes,
                    FreePercent = freePercent,
                    ThresholdPercent = 10,
                }
            ),
        };
    }
}
