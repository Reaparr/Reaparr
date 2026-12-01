namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackPlexConnectivityServerOfflineAsync(int plexServerId);
    Task<bool> TrackPlexConnectivityServerOnlineAsync(int plexServerId);
}
