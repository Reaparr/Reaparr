namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    void TrackPlexServerAccessChanged(
        RefreshPlexServerAccessRapport serverReport,
        PlexLibraryAccessRefreshResponse libraryReport
    );
    Task<bool> TrackPlexAccessLibraryGrantedAsync(int accountId, int plexLibraryId);
    Task<bool> TrackPlexAccessLibraryRevokedAsync(int accountId, int plexLibraryId);
}
