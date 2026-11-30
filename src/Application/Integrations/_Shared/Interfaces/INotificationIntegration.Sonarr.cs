namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackSonarrUnreachableAsync(Guid integrationId);
    Task<bool> TrackSonarrReachableAsync(Guid integrationId);
    Task<bool> TrackSonarrCredentialsRejectedAsync(Guid integrationId);
    Task<bool> TrackSonarrCredentialsRestoredAsync(Guid integrationId);
}
