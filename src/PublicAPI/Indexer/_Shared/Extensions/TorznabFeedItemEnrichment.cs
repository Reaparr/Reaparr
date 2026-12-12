namespace Reaparr.PublicAPI;

public static class TorznabFeedItemEnrichment
{
    public static async Task<List<TorznabFeedItemProjection>> EnrichFeedItemsAsync(
        this IReadOnlyList<TorznabFeedItemProjection> items,
        IReaparrDbContext dbContext,
        IReadOnlySet<string>? requestedAttributes,
        CancellationToken cancellationToken
    )
    {
        if (items.Count == 0)
            return [];

        var movieIds = items
            .Where(x => x.MediaType == PlexMediaType.Movie)
            .Select(x => x.GenreOwnerId)
            .Distinct()
            .ToList();
        var tvShowIds = items
            .Where(x => x.MediaType == PlexMediaType.Episode)
            .Select(x => x.GenreOwnerId)
            .Distinct()
            .ToList();
        var genresByMediaId = new Dictionary<
            (PlexMediaType MediaType, int MediaId),
            IReadOnlyCollection<PlexGenreType>
        >(movieIds.Count + tvShowIds.Count);

        if (movieIds.Count > 0)
        {
            var movieGenres = await (
                from movieGenre in dbContext.PlexMovieGenres
                join genre in dbContext.PlexGenresVideo on movieGenre.GenresId equals genre.Id
                where movieIds.Contains(movieGenre.PlexMovieId)
                select new { movieGenre.PlexMovieId, genre.Type }
            ).ToListAsync(cancellationToken);

            foreach (var group in movieGenres.GroupBy(x => x.PlexMovieId))
                genresByMediaId[(PlexMediaType.Movie, group.Key)] = [.. group.Select(x => x.Type).Distinct()];
        }

        if (tvShowIds.Count > 0)
        {
            var tvShowGenres = await (
                from tvShowGenre in dbContext.PlexTvShowGenres
                join genre in dbContext.PlexGenresVideo on tvShowGenre.GenresId equals genre.Id
                where tvShowIds.Contains(tvShowGenre.PlexTvShowId)
                select new { tvShowGenre.PlexTvShowId, genre.Type }
            ).ToListAsync(cancellationToken);

            foreach (var group in tvShowGenres.GroupBy(x => x.PlexTvShowId))
                genresByMediaId[(PlexMediaType.Episode, group.Key)] = [.. group.Select(x => x.Type).Distinct()];
        }

        var includeLanguages = requestedAttributes is null || requestedAttributes.Contains("language");
        var movieLanguages =
            includeLanguages && movieIds.Count > 0
                ? await LoadAudioLanguagesAsync(
                    dbContext.PlexMovieDataStreams,
                    items,
                    PlexMediaType.Movie,
                    cancellationToken
                )
                : null;
        var episodeLanguages =
            includeLanguages && tvShowIds.Count > 0
                ? await LoadAudioLanguagesAsync(
                    dbContext.PlexTvShowEpisodeDataStreams,
                    items,
                    PlexMediaType.Episode,
                    cancellationToken
                )
                : null;

        var enrichedItems = new List<TorznabFeedItemProjection>(items.Count);
        foreach (var item in items)
        {
            genresByMediaId.TryGetValue((item.MediaType, item.GenreOwnerId), out var genreTypes);
            var languages = item.MediaType == PlexMediaType.Movie ? movieLanguages : episodeLanguages;
            enrichedItems.Add(
                item with
                {
                    GenreTypes = genreTypes ?? [],
                    AudioLanguages = languages?.GetValueOrDefault(item.DataId) ?? [],
                }
            );
        }

        return enrichedItems;
    }

    private static async Task<Dictionary<int, string[]>> LoadAudioLanguagesAsync<TStream>(
        IQueryable<TStream> streams,
        IReadOnlyList<TorznabFeedItemProjection> items,
        PlexMediaType mediaType,
        CancellationToken cancellationToken
    )
        where TStream : BasePlexMediaDataStream
    {
        var dataIds = items.Where(x => x.MediaType == mediaType).Select(x => x.DataId).ToArray();
        var audio = await streams
            .Where(x => x.StreamType == StreamType.Audio && dataIds.Contains(x.MediaDataId))
            .Select(x => new { x.MediaDataId, x.Language })
            .Distinct()
            .ToListAsync(cancellationToken);

        return audio
            .GroupBy(x => x.MediaDataId)
            .ToDictionary(
                group => group.Key,
                group =>
                    group
                        .Select(x => x.Language.ToTorznabLanguage())
                        .OfType<string>()
                        .Distinct()
                        .Order(StringComparer.Ordinal)
                        .ToArray()
            );
    }
}
