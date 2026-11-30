namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public async Task<bool> TrackLibraryInventoryChangedAsync(
        int plexLibraryId,
        int added,
        int removed,
        bool initialDiscovery
    )
    {
        var data = await LoadLibraryIdentityAsync(plexLibraryId);
        if (data is not { } library)
            return false;
        var type = library.PlexLibraryType;
        return TryPublish(
            NotificationEvent.LibraryInventoryChanged,
            new
            {
                library.PlexServerId,
                library.PlexServerDisplayName,
                library.PlexLibraryId,
                library.PlexLibraryDisplayName,
                PlexLibraryType = type.ToString(),
                initialDiscovery,
                CreatedMovies = type == PlexMediaType.Movie ? added : (int?)null,
                DeletedMovies = type == PlexMediaType.Movie ? removed : (int?)null,
                CreatedTvShows = type == PlexMediaType.TvShow ? added : (int?)null,
                DeletedTvShows = type == PlexMediaType.TvShow ? removed : (int?)null,
                CreatedArtists = type == PlexMediaType.MusicArtist ? added : (int?)null,
                DeletedArtists = type == PlexMediaType.MusicArtist ? removed : (int?)null,
                CreatedOtherVideos = type == PlexMediaType.OtherVideos ? added : (int?)null,
                DeletedOtherVideos = type == PlexMediaType.OtherVideos ? removed : (int?)null,
                CreatedPhotoAlbums = type == PlexMediaType.PhotoAlbum ? added : (int?)null,
                DeletedPhotoAlbums = type == PlexMediaType.PhotoAlbum ? removed : (int?)null,
            }
        );
    }
}
