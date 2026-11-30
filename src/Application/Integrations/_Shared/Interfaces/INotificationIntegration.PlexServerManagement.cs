namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackPlexServerDiscovered(int plexServerId, string plexServerDisplayName);
}
