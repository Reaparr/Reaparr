namespace Reaparr.PublicAPI;

public static class TorznabFeedItemQueryExtensions
{
    internal static IQueryable<PlexTvShowEpisode> ApplyEpisodeSelector(
        this IQueryable<PlexTvShowEpisode> episodes,
        TorznabRequest request
    )
    {
        if (request.AirDate is { } airDate)
            return episodes.Where(x =>
                x.OriginallyAvailableAt.HasValue && DateOnly.FromDateTime(x.OriginallyAvailableAt.Value) == airDate
            );

        if (request.Season is { } season)
            episodes = episodes.Where(x => x.TvShowSeason!.SeasonNumber == season);
        if (request.Episode > 0)
            episodes = episodes.Where(x => x.EpisodeNumber == request.Episode);
        return episodes;
    }

    internal static Task<(int Total, List<TorznabFeedItemProjection> Rows)> ReadPageAsync(
        this IQueryable<TorznabFeedItemProjection> query,
        IReaparrDbContext db,
        TorznabRequest request,
        IReadOnlySet<string>? requestedAttributes,
        string tag,
        CancellationToken ct
    ) =>
        db.ReadSnapshotAsync(
            async () =>
            {
                var total = await query.TagWith($"Torznab/{tag}/Count").CountAsync(ct);
                var rows = await query
                    .TagWith($"Torznab/{tag}/Page")
                    .OrderForTorznab()
                    .Skip(request.Offset)
                    .Take(request.Limit)
                    .ToListAsync(ct);
                return (total, await rows.EnrichFeedItemsAsync(db, requestedAttributes, ct));
            },
            ct
        );

    public static IOrderedQueryable<TorznabFeedItemProjection> OrderForTorznab(
        this IQueryable<TorznabFeedItemProjection> query
    ) =>
        query
            .OrderByDescending(x => x.AddedAt)
            .ThenBy(x => x.PlexServerMachineIdentifier)
            .ThenBy(x => x.PlexApiRatingKey)
            .ThenBy(x => x.PlexApiMediaId)
            .ThenBy(x => x.PlexApiPartId)
            .ThenBy(x => x.MediaType)
            .ThenBy(x => x.DataId);
}
