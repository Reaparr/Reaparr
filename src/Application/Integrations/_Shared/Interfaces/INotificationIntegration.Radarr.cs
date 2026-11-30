namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackRadarrUnreachableAsync(Guid integrationId);
    Task<bool> TrackRadarrReachableAsync(Guid integrationId);
    Task<bool> TrackRadarrCredentialsRejectedAsync(Guid integrationId);
    Task<bool> TrackRadarrCredentialsRestoredAsync(Guid integrationId);
}
