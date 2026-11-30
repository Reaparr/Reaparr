namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public async Task<bool> TrackPlexLibraryDiscoveredAsync(int plexLibraryId)
    {
        var identity = await LoadLibraryIdentityAsync(plexLibraryId);
        if (identity is not { } library)
            return false;

        return TryPublish(
            NotificationEvent.PlexLibraryDiscovered,
            new
            {
                library.PlexServerId,
                library.PlexServerDisplayName,
                PlexLibraryId = library.PlexLibraryId,
                library.PlexLibraryDisplayName,
                PlexLibraryType = library.PlexLibraryType.ToString(),
            }
        );
    }
}
