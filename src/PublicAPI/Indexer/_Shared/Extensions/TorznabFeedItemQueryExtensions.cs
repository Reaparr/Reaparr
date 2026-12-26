namespace Reaparr.PublicAPI;

public static class TorznabFeedItemQueryExtensions
{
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
