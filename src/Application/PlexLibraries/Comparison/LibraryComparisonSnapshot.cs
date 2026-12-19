namespace Reaparr.Application;

// Plex's content counter can stay unchanged through a forced refresh. Processing covers the
// multi-write reconciliation window; SyncedAt distinguishes completed refreshes afterwards.
internal sealed record LibraryComparisonSnapshot(
    long ContentChangedAt,
    long? SyncedContentChangedAt,
    DateTime? SyncedAt,
    bool Outdated,
    bool Syncing
)
{
    internal static async Task<(LibraryComparisonSnapshot? Remote, LibraryComparisonSnapshot? Owned)> LoadAsync(
        IReaparrDbContext context,
        PlexMediaType type,
        int remoteId,
        int ownedId,
        CancellationToken ct
    )
    {
        var libraries =
            type == PlexMediaType.MusicArtist
                ? context.QueryComparableMusicLibraries()
                : context.PlexLibraries.Where(x => x.Type == type);
        var pair = libraries
            .WhereIsNotOwned()
            .Where(x => x.Id == remoteId)
            .Concat(libraries.WhereIsOwned().Where(x => x.Id == ownedId));
        var snapshots = await pair.Select(x => new
            {
                x.Id,
                Snapshot = new LibraryComparisonSnapshot(
                    x.ContentChangedAt,
                    x.SyncedContentChangedAt,
                    x.SyncedAt,
                    x.Outdated,
                    context.LibrarySyncJobQueues.Any(job =>
                        job.PlexLibraryId == x.Id && job.Status == LibrarySyncJobStatus.Processing
                    )
                ),
            })
            .ToListAsync(ct);
        return (
            snapshots.SingleOrDefault(x => x.Id == remoteId)?.Snapshot,
            snapshots.SingleOrDefault(x => x.Id == ownedId)?.Snapshot
        );
    }
}
