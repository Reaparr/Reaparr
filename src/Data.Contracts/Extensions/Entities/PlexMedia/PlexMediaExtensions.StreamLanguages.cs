namespace Reaparr.Data.Contracts;

public static partial class PlexMediaExtensions
{
    /// <summary>
    /// Keeps movies with at least one file that matches all selected languages and the requested quality.
    /// Returns the original query when no language filter is active.
    /// </summary>
    public static IQueryable<PlexMovie> WhereStreamLanguagesMatch(
        this IQueryable<PlexMovie> movies,
        IReaparrDbContext context,
        MediaQueryFilter filter
    )
    {
        if (!filter.HasLanguageFilter)
            return movies;

        var parts = MatchingParts(context.PlexMovieData, context.PlexMovieDataStreams, context.StreamLanguages, filter);
        return movies.Where(movie => parts.Any(part => part.PlexMovieId == movie.Id));
    }

    /// <summary>
    /// Keeps videos with at least one file that matches all selected languages and the requested quality.
    /// Returns the original query when no language filter is active.
    /// </summary>
    public static IQueryable<PlexOtherVideo> WhereStreamLanguagesMatch(
        this IQueryable<PlexOtherVideo> videos,
        IReaparrDbContext context,
        MediaQueryFilter filter
    )
    {
        if (!filter.HasLanguageFilter)
            return videos;

        var parts = MatchingParts(
            context.PlexOtherVideoData,
            context.PlexOtherVideoDataStreams,
            context.StreamLanguages,
            filter
        );
        return videos.Where(video => parts.Any(part => part.PlexOtherVideoId == video.Id));
    }

    /// <summary>
    /// With a language filter, a show must have at least one episode, and every episode must have
    /// a file that matches all selected languages and the requested quality.
    /// Returns the original query when no language filter is active.
    /// </summary>
    public static IQueryable<PlexTvShow> WhereStreamLanguagesMatch(
        this IQueryable<PlexTvShow> shows,
        IReaparrDbContext context,
        MediaQueryFilter filter
    )
    {
        if (!filter.HasLanguageFilter)
            return shows;

        var parts = MatchingParts(
            context.PlexTvShowEpisodeData,
            context.PlexTvShowEpisodeDataStreams,
            context.StreamLanguages,
            filter
        );
        var episodes = context.PlexTvShowEpisodes;
        return shows.Where(show =>
            episodes.Any(episode => episode.TvShowId == show.Id)
            && !episodes.Any(episode =>
                episode.TvShowId == show.Id && !parts.Any(part => part.PlexTvShowEpisodeId == episode.Id)
            )
        );
    }

    /// <summary>
    /// Keeps artists with at least one track matching the selected audio and lyrics languages.
    /// </summary>
    public static IQueryable<PlexMusicArtist> WhereStreamLanguagesMatch(
        this IQueryable<PlexMusicArtist> artists,
        IReaparrDbContext context,
        MediaQueryFilter filter
    )
    {
        if (!filter.HasLanguageFilter)
            return artists;

        var parts = MatchingParts(
            context.PlexMusicTrackData,
            context.PlexMusicTrackDataStreams,
            context.StreamLanguages,
            filter
        );
        return artists.Where(artist =>
            artist.Albums.Any(album => album.Tracks.Any(track => parts.Any(part => part.PlexTrackId == track.Id)))
        );
    }

    /// <summary>
    /// Applies quality and all requested stream languages to the same file.
    /// Different versions of a title cannot satisfy separate parts of the filter.
    /// </summary>
    private static IQueryable<TPart> MatchingParts<TPart, TStream>(
        IQueryable<TPart> parts,
        IQueryable<TStream> streams,
        IQueryable<StreamLanguage> languages,
        MediaQueryFilter filter
    )
        where TPart : BasePlexMediaData
        where TStream : BasePlexMediaDataStream
    {
        if (filter.StreamQuality is { } quality)
            parts = parts.Where(part => part.VideoQuality == quality);
        if (filter.AudioLanguage is { } audio)
            parts = WithStream(parts, streams, languages, StreamType.Audio, audio);
        if (filter.SubtitleLanguage is { } subtitle)
            parts = WithStream(parts, streams, languages, StreamType.Subtitle, subtitle);
        if (filter.LyricsLanguage is { } lyrics)
            parts = WithStream(parts, streams, languages, StreamType.Lyrics, lyrics);
        return parts;
    }

    /// <summary>
    /// Keeps files with a stream of the requested type whose language matches an equivalent identifier.
    /// Prefers a recognized regional language tag; otherwise falls back to the stored code or tag.
    /// </summary>
    private static IQueryable<TPart> WithStream<TPart, TStream>(
        IQueryable<TPart> parts,
        IQueryable<TStream> streams,
        IQueryable<StreamLanguage> languages,
        StreamType type,
        string language
    )
        where TPart : BasePlexMediaData
        where TStream : BasePlexMediaDataStream
    {
        // Resolve language IDs independently so the stream probe can use (LanguageId, StreamType, MediaDataId).
        var undetermined = StreamLanguageCode.Undetermined.ToCode();
        var equivalents =
            type == StreamType.Lyrics && language == undetermined
                ? ["", undetermined]
                : StreamLanguageMapper.GetEquivalentIdentifiers(language);
        var regionalIdentifiers = StreamLanguageMapper.GetRegionalIdentifiers();
        var languageIds = languages
            .Where(x =>
                equivalents.Contains(
                    regionalIdentifiers.Contains(x.LanguageTag)
                        ? x.LanguageTag
                        : x.LanguageCode == "" || x.LanguageCode == undetermined ? x.LanguageTag : x.LanguageCode
                )
            )
            .Select(x => x.Id);
        return parts.Where(part =>
            streams.Any(stream =>
                stream.MediaDataId == part.Id && stream.StreamType == type && languageIds.Contains(stream.LanguageId)
            )
        );
    }
}
