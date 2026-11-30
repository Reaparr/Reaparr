namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackLibrarySyncStartedAsync(int plexLibraryId);
    Task<bool> TrackLibrarySyncUpdateAsync(LibraryProgress progress);
    Task<bool> TrackLibrarySyncCompletedAsync(int plexLibraryId);
    Task<bool> TrackLibrarySyncFailedAsync(int plexLibraryId);
}
