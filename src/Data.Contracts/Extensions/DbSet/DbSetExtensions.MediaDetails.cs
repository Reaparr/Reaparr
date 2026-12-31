namespace Reaparr.Data.Contracts;

public static class DbSetExtensionsMediaDetails
{
    public static IQueryable<PlexMovie> IncludeMediaDetails(this IQueryable<PlexMovie> movies) =>
        movies
            .Include(x => x.MediaDataList)
                .ThenInclude(x => x.Streams.OrderBy(s => s.Id))
                    .ThenInclude(x => x.Language)
            .Include(x => x.Genres)
            .Include(x => x.Actors)
            .Include(x => x.Countries)
            .AsSplitQuery();

    public static IQueryable<PlexOtherVideo> IncludeMediaDetails(this IQueryable<PlexOtherVideo> videos) =>
        videos
            .Include(x => x.MediaDataList)
                .ThenInclude(x => x.Streams.OrderBy(s => s.Id))
                    .ThenInclude(x => x.Language)
            .Include(x => x.Genres)
            .Include(x => x.Actors)
            .Include(x => x.Countries)
            .AsSplitQuery();

    public static IQueryable<PlexTvShow> IncludeMediaDetails(this IQueryable<PlexTvShow> shows) =>
        shows
            .Include(x => x.Genres)
            .Include(x => x.Actors)
            .Include(x => x.Countries)
            .Include(x => x.Qualities)
            .Include(x => x.Seasons.OrderBy(s => s.SortIndex).ThenBy(s => s.Id))
                .ThenInclude(x => x.Qualities)
            .Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes.OrderBy(e => e.SortIndex).ThenBy(e => e.Id))
                    .ThenInclude(x => x.MediaDataList)
                        .ThenInclude(x => x.Streams.OrderBy(s => s.Id))
                            .ThenInclude(x => x.Language)
            .AsSplitQuery();

    public static IQueryable<PlexMusicArtist> IncludeMediaDetails(this IQueryable<PlexMusicArtist> artists) =>
        artists.Include(x => x.Qualities).Include(x => x.Genres).Include(x => x.Countries).AsSplitQuery();

    public static IQueryable<PlexMusicAlbum> IncludeMediaDetails(this IQueryable<PlexMusicAlbum> albums) =>
        albums.Include(x => x.Qualities);

    public static IQueryable<PlexMusicTrack> IncludeMediaDetails(this IQueryable<PlexMusicTrack> tracks) =>
        tracks
            .Include(x => x.MediaDataList)
                .ThenInclude(x => x.Streams.OrderBy(s => s.Id))
                    .ThenInclude(x => x.Language)
            .AsSplitQuery();

    public static IQueryable<PlexPhotoAlbum> IncludeMediaDetails(this IQueryable<PlexPhotoAlbum> albums) =>
        albums.Include(x => x.Memberships).ThenInclude(x => x.PlexPhotoMediaData);
}
