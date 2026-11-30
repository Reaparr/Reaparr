namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public bool TrackPlexServerDiscovered(int plexServerId, string plexServerDisplayName) =>
        TryPublish(
            NotificationEvent.PlexServerDiscovered,
            new { PlexServerId = plexServerId, PlexServerDisplayName = plexServerDisplayName }
        );
}
