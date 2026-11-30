namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackLibrarySyncStartedAsync(int plexLibraryId);
    Task<bool> TrackLibrarySyncUpdateAsync(
        int plexLibraryId,
        int received,
        int? total,
        decimal? percentage,
        string timeRemaining,
        bool isComplete,
        (
            PlexMediaType MediaType,
            int Received,
            int? Total,
            decimal? Percentage,
            string TimeRemaining,
            bool IsComplete
        )[] items
    );
    Task<bool> TrackLibrarySyncCompletedAsync(int plexLibraryId);
    Task<bool> TrackLibrarySyncFailedAsync(int plexLibraryId);
}
