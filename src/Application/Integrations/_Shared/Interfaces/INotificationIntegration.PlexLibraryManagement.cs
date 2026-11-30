namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackPlexLibraryDiscoveredAsync(int plexLibraryId);
}
