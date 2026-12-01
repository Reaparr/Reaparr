namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackStorageObservationAsync(FolderPathStorageObservation observation)
    {
        var folderPathId = observation.FolderPath.Id;
        var folderName = observation.FolderPath.DisplayName;
        if (!observation.DirectoryExists)
            return Task.FromResult(TryPublish(NotificationEvent.StorageDestinationMissing, new { FolderPathId = folderPathId, FolderName = folderName }));

        var freeBytes = observation.FreeBytes is >= 0 ? observation.FreeBytes : null;
        var totalBytes = observation.TotalBytes is > 0 ? observation.TotalBytes : null;
        var freePercent = freeBytes is { } free && totalBytes is { } total ? free * 100d / total : (double?)null;
        var published = TryPublish(NotificationEvent.StorageDestinationFound, new
        {
            FolderPathId = folderPathId,
            FolderName = folderName,
            FreeBytes = freeBytes,
            TotalBytes = totalBytes,
            FreePercent = freePercent,
        });
        if (freePercent is <= 10)
            published |= TryPublish(NotificationEvent.StorageSpaceLow, new
            {
                FolderPathId = folderPathId,
                FolderName = folderName,
                FreeBytes = freeBytes,
                TotalBytes = totalBytes,
                FreePercent = freePercent,
                ThresholdPercent = 10,
            });
        return Task.FromResult(published);
    }

}
