namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackLibraryInventoryChangedAsync(int plexLibraryId, int added, int removed, bool initialDiscovery);
}
