namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackPlexServerAccessChanged(RefreshPlexServerAccessRapport report);
    Task<bool> TrackPlexAccessLibraryGrantedAsync(int accountId, int plexLibraryId);
    Task<bool> TrackPlexAccessLibraryRevokedAsync(int accountId, int plexLibraryId);
}
