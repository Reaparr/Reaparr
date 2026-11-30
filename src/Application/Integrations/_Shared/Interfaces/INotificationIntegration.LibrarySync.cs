namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackLibrarySyncStartedAsync(int plexLibraryId);
    Task<bool> TrackLibrarySyncUpdateAsync(LibraryProgress progress);
    Task<bool> TrackLibrarySyncCompletedAsync(int plexLibraryId);
    Task<bool> TrackLibrarySyncFailedAsync(int plexLibraryId);

    bool TrackLibraryMediaChanged(CrudMoviesReport report);
    bool TrackLibraryMediaChanged(BulkInsertTvShowsRapport report);
    bool TrackLibraryMediaChanged(CrudMusicReport report);
    bool TrackLibraryMediaChanged(CrudPhotosReport report);
    bool TrackLibraryMediaChanged(CrudOtherVideosReport report);
}
