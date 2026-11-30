namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackPlexConnectivityServerOfflineAsync(int plexServerId, DateTime lastSeenAt);
    Task<bool> TrackPlexConnectivityServerOnlineAsync(int plexServerId);
}
