namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackPlexAccessServerGrantedAsync(int accountId, int plexServerId);
    Task<bool> TrackPlexAccessServerRevokedAsync(
        int accountId,
        int plexServerId,
        IReadOnlyList<(int PlexLibraryId, string PlexLibraryDisplayName, string PlexLibraryType)> lostPlexLibraries
    );
    Task<bool> TrackPlexAccessLibraryGrantedAsync(int accountId, int plexLibraryId);
    Task<bool> TrackPlexAccessLibraryRevokedAsync(int accountId, int plexLibraryId);
}
