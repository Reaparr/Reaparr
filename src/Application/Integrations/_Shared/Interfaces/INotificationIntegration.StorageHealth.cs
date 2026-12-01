namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackStorageObservationAsync(FolderPathStorageObservation observation);
}
