namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    private readonly Lock _storageGate = new();
    private readonly HashSet<(int FolderId, string Path, NotificationEvent Event)> _recentStorageEvents = [];
    private long _storageWindowStart;

    public Task<bool> TrackStorageObservationAsync(FolderPathStorageObservation observation)
    {
        var folderPathId = observation.FolderPath.Id;
        var folderName = observation.FolderPath.DisplayName;
        var path = observation.FolderPath.DirectoryPath;
        var freeBytes = observation.FreeBytes is >= 0 ? observation.FreeBytes : null;
        var totalBytes = observation.TotalBytes is > 0 ? observation.TotalBytes : null;
        var freePercent = freeBytes is { } free && totalBytes is { } total ? free * 100d / total : (double?)null;

        lock (_storageGate)
        {
            var now = _clock.GetTimestamp();
            if (_clock.GetElapsedTime(_storageWindowStart, now) >= TimeSpan.FromMinutes(1))
            {
                _recentStorageEvents.Clear();
                _storageWindowStart = now;
            }

            var observed = observation.DirectoryExists
                ? NotificationEvent.StorageDestinationFound
                : NotificationEvent.StorageDestinationMissing;
            var admitted =
                observed == NotificationEvent.StorageDestinationMissing
                    ? PublishObservation(observed, new { FolderPathId = folderPathId, FolderName = folderName })
                    : PublishObservation(
                        observed,
                        new
                        {
                            FolderPathId = folderPathId,
                            FolderName = folderName,
                            FreeBytes = freeBytes,
                            TotalBytes = totalBytes,
                            FreePercent = freePercent,
                        }
                    );

            if (observation.DirectoryExists && freePercent is <= 10)
                admitted |= PublishObservation(
                    NotificationEvent.StorageSpaceLow,
                    new
                    {
                        FolderPathId = folderPathId,
                        FolderName = folderName,
                        FreeBytes = freeBytes,
                        TotalBytes = totalBytes,
                        FreePercent = freePercent,
                        ThresholdPercent = 10,
                    }
                );

            return Task.FromResult(admitted);

            bool PublishObservation<T>(NotificationEvent eventType, T data)
            {
                var key = (folderPathId, path, eventType);
                if (_recentStorageEvents.Contains(key) || !TryPublish(eventType, data))
                    return false;

                _recentStorageEvents.Add(key);
                return true;
            }
        }
    }
}
