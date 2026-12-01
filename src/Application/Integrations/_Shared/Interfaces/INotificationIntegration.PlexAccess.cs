namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    void TrackPlexServerAccessChanged(
        RefreshPlexServerAccessRapport serverReport,
        PlexLibraryAccessRefreshResponse libraryReport
    );
    Task TrackPlexLibraryAccessChangedAsync(int accountId, PlexLibraryAccessRefreshResponse libraryReport);
}
