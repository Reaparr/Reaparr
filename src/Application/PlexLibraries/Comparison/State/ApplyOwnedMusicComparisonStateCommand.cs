namespace Reaparr.Application;

public record ApplyOwnedMusicComparisonStateCommand(List<PlexMediaSlimDTO> Items, int OwnedLibraryId)
    : ICommand<Result>;

public class ApplyOwnedMusicComparisonStateCommandValidator : AbstractValidator<ApplyOwnedMusicComparisonStateCommand>
{
    public ApplyOwnedMusicComparisonStateCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Items).NotNull();
        RuleFor(x => x.OwnedLibraryId).GreaterThan(0);
    }
}

public class ApplyOwnedMusicComparisonStateCommandHandler
    : ICommandHandler<ApplyOwnedMusicComparisonStateCommand, Result>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;

    public ApplyOwnedMusicComparisonStateCommandHandler(IReaparrDbContext dbContext, IScheduler scheduler)
    {
        _dbContext = dbContext;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(ApplyOwnedMusicComparisonStateCommand command, CancellationToken ct)
    {
        var items = command.Items;
        foreach (var item in items)
            item.SetComparisonState(PlexMediaComparisonState.NotCompared);

        if (items.Count == 0)
            return Result.Ok();

        var ownedLibraryExists = await _dbContext
            .PlexLibraries.WhereIsOwned()
            .AnyAsync(x => x.Id == command.OwnedLibraryId && x.Type == PlexMediaType.MusicArtist, ct);

        if (!ownedLibraryExists)
            return Result.Ok();

        var currentRemoteLibraryIds = await _dbContext.GetCurrentRemoteLibraryIds(
            command.OwnedLibraryId,
            PlexMediaType.MusicArtist,
            ct
        );

        if (currentRemoteLibraryIds.Count == 0)
        {
            var fallbackState = await _dbContext.GetUncomparedComparisonStateAsync(
                _scheduler,
                command.OwnedLibraryId,
                isOwned: true,
                PlexMediaType.MusicArtist,
                ct
            );
            if (fallbackState == PlexMediaComparisonState.Pending)
            {
                foreach (var item in items)
                    item.SetComparisonState(PlexMediaComparisonState.Pending);
            }
            return Result.Ok();
        }

        var artistIds = items.Where(x => x.Type == PlexMediaType.MusicArtist).Select(x => x.Id).ToHashSet();
        var albumIds = items.Where(x => x.Type == PlexMediaType.MusicAlbum).Select(x => x.Id).ToHashSet();
        var trackIds = items.Where(x => x.Type == PlexMediaType.MusicTrack).Select(x => x.Id).ToHashSet();

        var artistStateLookup =
            artistIds.Count > 0
                ? await ResolveOwnedArtistStatesAsync(command.OwnedLibraryId, currentRemoteLibraryIds, artistIds, ct)
                : new Dictionary<int, PlexMediaComparisonState>();

        var partialAlbumIds = new HashSet<int>();
        var higherAlbumIds = new HashSet<int>();
        if (albumIds.Count > 0)
        {
            var albumHits = await _dbContext.ToListInIdBatchesAsync(
                albumIds,
                (db, batch) =>
                    from comparison in db.PlexMusicAlbumComparisons
                    join ownedAlbum in db.PlexMusicAlbums on comparison.OwnedPlexMediaId equals ownedAlbum.Id
                    join remoteAlbum in db.PlexMusicAlbums on comparison.RemotePlexMediaId equals remoteAlbum.Id
                    where
                        comparison.OwnedPlexLibraryId == command.OwnedLibraryId
                        && currentRemoteLibraryIds.Contains(comparison.RemotePlexLibraryId)
                        && batch.Contains(ownedAlbum.Id)
                        && ownedAlbum.PlexLibraryId == command.OwnedLibraryId
                    select new
                    {
                        OwnedAlbumId = ownedAlbum.Id,
                        comparison.RemotePlexLibraryId,
                        RemoteAlbumId = remoteAlbum.Id,
                        TrackCount = remoteAlbum.Tracks.Count,
                    },
                ct
            );

            if (albumHits.Count > 0)
            {
                var matchedOwnedAlbumIds = albumHits.Select(x => x.OwnedAlbumId).ToHashSet();
                var albumTrackHits = await _dbContext.ToListInIdBatchesAsync(
                    matchedOwnedAlbumIds,
                    (db, batch) =>
                        from ownedTrack in db.PlexMusicTracks
                        join comparison in db.PlexMusicTrackComparisons
                            on new
                            {
                                OwnedPlexLibraryId = ownedTrack.PlexLibraryId,
                                OwnedPlexMediaId = ownedTrack.Id,
                            } equals new { comparison.OwnedPlexLibraryId, comparison.OwnedPlexMediaId }
                        join remoteTrack in db.PlexMusicTracks on comparison.RemotePlexMediaId equals remoteTrack.Id
                        join albumComparison in db.PlexMusicAlbumComparisons
                            on new
                            {
                                comparison.OwnedPlexLibraryId,
                                comparison.RemotePlexLibraryId,
                                OwnedPlexMediaId = ownedTrack.PlexAlbumId,
                                RemotePlexMediaId = remoteTrack.PlexAlbumId,
                            } equals new
                            {
                                albumComparison.OwnedPlexLibraryId,
                                albumComparison.RemotePlexLibraryId,
                                albumComparison.OwnedPlexMediaId,
                                albumComparison.RemotePlexMediaId,
                            }
                        where
                            ownedTrack.PlexLibraryId == command.OwnedLibraryId
                            && batch.Contains(ownedTrack.PlexAlbumId)
                            && currentRemoteLibraryIds.Contains(comparison.RemotePlexLibraryId)
                        select new
                        {
                            OwnedAlbumId = ownedTrack.PlexAlbumId,
                            comparison.RemotePlexLibraryId,
                            RemoteAlbumId = remoteTrack.PlexAlbumId,
                            RemoteTrackId = remoteTrack.Id,
                            comparison.HitState,
                        },
                    ct
                );

                var albumTrackHitLookup = albumTrackHits
                    .GroupBy(x => (x.OwnedAlbumId, x.RemotePlexLibraryId, x.RemoteAlbumId))
                    .ToDictionary(g => g.Key, g => g.Select(x => x.RemoteTrackId).Distinct().Count());

                partialAlbumIds = albumHits
                    .Where(x =>
                        albumTrackHitLookup.GetValueOrDefault((x.OwnedAlbumId, x.RemotePlexLibraryId, x.RemoteAlbumId))
                        < x.TrackCount
                    )
                    .Select(x => x.OwnedAlbumId)
                    .ToHashSet();

                higherAlbumIds = albumTrackHits
                    .Where(x => x.HitState == PlexMediaComparisonHitState.HigherQuality)
                    .Select(x => x.OwnedAlbumId)
                    .ToHashSet();
            }
        }

        var higherTrackIds = new HashSet<int>();
        if (trackIds.Count > 0)
        {
            higherTrackIds = await _dbContext.ToHashSetInIdBatchesAsync(
                trackIds,
                (db, batch) =>
                    (
                        from comparison in db.PlexMusicTrackComparisons
                        join ownedTrack in db.PlexMusicTracks on comparison.OwnedPlexMediaId equals ownedTrack.Id
                        join remoteTrack in db.PlexMusicTracks on comparison.RemotePlexMediaId equals remoteTrack.Id
                        join albumComparison in db.PlexMusicAlbumComparisons
                            on new
                            {
                                comparison.OwnedPlexLibraryId,
                                comparison.RemotePlexLibraryId,
                                OwnedPlexMediaId = ownedTrack.PlexAlbumId,
                                RemotePlexMediaId = remoteTrack.PlexAlbumId,
                            } equals new
                            {
                                albumComparison.OwnedPlexLibraryId,
                                albumComparison.RemotePlexLibraryId,
                                albumComparison.OwnedPlexMediaId,
                                albumComparison.RemotePlexMediaId,
                            }
                        where
                            comparison.OwnedPlexLibraryId == command.OwnedLibraryId
                            && comparison.HitState == PlexMediaComparisonHitState.HigherQuality
                            && currentRemoteLibraryIds.Contains(comparison.RemotePlexLibraryId)
                            && batch.Contains(comparison.OwnedPlexMediaId)
                            && ownedTrack.PlexLibraryId == command.OwnedLibraryId
                        select comparison.OwnedPlexMediaId
                    ).Distinct(),
                ct
            );
        }

        foreach (var item in items)
        {
            if (item.Type == PlexMediaType.MusicArtist)
            {
                item.SetComparisonState(artistStateLookup.GetValueOrDefault(item.Id, PlexMediaComparisonState.Owned));
                continue;
            }

            var hasPartialMissingChildren = item.Type == PlexMediaType.MusicAlbum && partialAlbumIds.Contains(item.Id);
            var hasHigherQuality = item.Type switch
            {
                PlexMediaType.MusicAlbum => higherAlbumIds.Contains(item.Id),
                PlexMediaType.MusicTrack => higherTrackIds.Contains(item.Id),
                _ => false,
            };

            item.SetComparisonState(GetState(hasPartialMissingChildren, hasHigherQuality));
        }

        return Result.Ok();
    }

    private async Task<Dictionary<int, PlexMediaComparisonState>> ResolveOwnedArtistStatesAsync(
        int ownedLibraryId,
        HashSet<int> currentRemoteLibraryIds,
        HashSet<int> artistIds,
        CancellationToken ct
    )
    {
        var artistPairs = await _dbContext.ToListInIdBatchesAsync(
            artistIds,
            (db, batch) =>
                db
                    .PlexMusicArtistComparisons.Where(x =>
                        x.OwnedPlexLibraryId == ownedLibraryId
                        && currentRemoteLibraryIds.Contains(x.RemotePlexLibraryId)
                        && batch.Contains(x.OwnedPlexMediaId)
                    )
                    .Select(x => new
                    {
                        OwnedArtistId = x.OwnedPlexMediaId,
                        x.RemotePlexLibraryId,
                        RemoteArtistId = x.RemotePlexMediaId,
                    }),
            ct
        );

        var partialArtistIds = new HashSet<int>();
        if (artistPairs.Count > 0)
        {
            var matchedOwnedArtistIds = artistPairs.Select(x => x.OwnedArtistId).ToHashSet();
            var matchedRemoteArtistIds = artistPairs.Select(x => x.RemoteArtistId).ToHashSet();
            var matchedRemoteLibraryIds = artistPairs.Select(x => x.RemotePlexLibraryId).ToHashSet();

            var remoteAlbumCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
                matchedRemoteArtistIds,
                (db, batch) =>
                    db
                        .PlexMusicAlbums.Where(x =>
                            matchedRemoteLibraryIds.Contains(x.PlexLibraryId) && batch.Contains(x.PlexArtistId)
                        )
                        .GroupBy(x => new { x.PlexLibraryId, x.PlexArtistId })
                        .Select(g => new
                        {
                            g.Key.PlexLibraryId,
                            g.Key.PlexArtistId,
                            Count = g.Count(),
                        }),
                x => (x.PlexLibraryId, x.PlexArtistId),
                x => x.Count,
                ct
            );

            var remoteTrackCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
                matchedRemoteArtistIds,
                (db, batch) =>
                    from album in db.PlexMusicAlbums
                    join track in db.PlexMusicTracks on album.Id equals track.PlexAlbumId
                    where matchedRemoteLibraryIds.Contains(album.PlexLibraryId) && batch.Contains(album.PlexArtistId)
                    group track by new { album.PlexLibraryId, album.PlexArtistId } into g
                    select new
                    {
                        g.Key.PlexLibraryId,
                        g.Key.PlexArtistId,
                        Count = g.Count(),
                    },
                x => (x.PlexLibraryId, x.PlexArtistId),
                x => x.Count,
                ct
            );

            var matchedAlbumCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
                matchedOwnedArtistIds,
                (db, batch) =>
                    from ownedAlbum in db.PlexMusicAlbums
                    join comparison in db.PlexMusicAlbumComparisons
                        on new
                        {
                            OwnedPlexLibraryId = ownedAlbum.PlexLibraryId,
                            OwnedPlexMediaId = ownedAlbum.Id,
                        } equals new { comparison.OwnedPlexLibraryId, comparison.OwnedPlexMediaId }
                    join remoteAlbum in db.PlexMusicAlbums on comparison.RemotePlexMediaId equals remoteAlbum.Id
                    where
                        ownedAlbum.PlexLibraryId == ownedLibraryId
                        && batch.Contains(ownedAlbum.PlexArtistId)
                        && matchedRemoteLibraryIds.Contains(comparison.RemotePlexLibraryId)
                    group comparison.RemotePlexMediaId by new
                    {
                        OwnedArtistId = ownedAlbum.PlexArtistId,
                        comparison.RemotePlexLibraryId,
                        RemoteArtistId = remoteAlbum.PlexArtistId,
                    } into g
                    select new
                    {
                        g.Key.OwnedArtistId,
                        g.Key.RemotePlexLibraryId,
                        g.Key.RemoteArtistId,
                        Count = g.Distinct().Count(),
                    },
                x => (x.OwnedArtistId, x.RemotePlexLibraryId, x.RemoteArtistId),
                x => x.Count,
                ct
            );

            var matchedTrackCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
                matchedOwnedArtistIds,
                (db, batch) =>
                    from ownedAlbum in db.PlexMusicAlbums
                    join ownedTrack in db.PlexMusicTracks on ownedAlbum.Id equals ownedTrack.PlexAlbumId
                    join comparison in db.PlexMusicTrackComparisons
                        on new
                        {
                            OwnedPlexLibraryId = ownedTrack.PlexLibraryId,
                            OwnedPlexMediaId = ownedTrack.Id,
                        } equals new { comparison.OwnedPlexLibraryId, comparison.OwnedPlexMediaId }
                    join remoteTrack in db.PlexMusicTracks on comparison.RemotePlexMediaId equals remoteTrack.Id
                    join remoteAlbum in db.PlexMusicAlbums on remoteTrack.PlexAlbumId equals remoteAlbum.Id
                    join albumComparison in db.PlexMusicAlbumComparisons
                        on new
                        {
                            comparison.OwnedPlexLibraryId,
                            comparison.RemotePlexLibraryId,
                            OwnedPlexMediaId = ownedAlbum.Id,
                            RemotePlexMediaId = remoteAlbum.Id,
                        } equals new
                        {
                            albumComparison.OwnedPlexLibraryId,
                            albumComparison.RemotePlexLibraryId,
                            albumComparison.OwnedPlexMediaId,
                            albumComparison.RemotePlexMediaId,
                        }
                    where
                        ownedAlbum.PlexLibraryId == ownedLibraryId
                        && batch.Contains(ownedAlbum.PlexArtistId)
                        && matchedRemoteLibraryIds.Contains(comparison.RemotePlexLibraryId)
                    group comparison.RemotePlexMediaId by new
                    {
                        OwnedArtistId = ownedAlbum.PlexArtistId,
                        comparison.RemotePlexLibraryId,
                        RemoteArtistId = remoteAlbum.PlexArtistId,
                    } into g
                    select new
                    {
                        g.Key.OwnedArtistId,
                        g.Key.RemotePlexLibraryId,
                        g.Key.RemoteArtistId,
                        Count = g.Distinct().Count(),
                    },
                x => (x.OwnedArtistId, x.RemotePlexLibraryId, x.RemoteArtistId),
                x => x.Count,
                ct
            );

            foreach (var pair in artistPairs)
            {
                var remoteKey = (pair.RemotePlexLibraryId, pair.RemoteArtistId);
                var pairKey = (pair.OwnedArtistId, pair.RemotePlexLibraryId, pair.RemoteArtistId);
                if (
                    remoteAlbumCounts.GetValueOrDefault(remoteKey) > matchedAlbumCounts.GetValueOrDefault(pairKey)
                    || remoteTrackCounts.GetValueOrDefault(remoteKey) > matchedTrackCounts.GetValueOrDefault(pairKey)
                )
                {
                    partialArtistIds.Add(pair.OwnedArtistId);
                }
            }
        }

        var higherQualityArtistIds = await _dbContext.ToHashSetInIdBatchesAsync(
            artistIds,
            (db, batch) =>
                (
                    from ownedAlbum in db.PlexMusicAlbums
                    join ownedTrack in db.PlexMusicTracks on ownedAlbum.Id equals ownedTrack.PlexAlbumId
                    join comparison in db.PlexMusicTrackComparisons
                        on new
                        {
                            OwnedPlexLibraryId = ownedTrack.PlexLibraryId,
                            OwnedPlexMediaId = ownedTrack.Id,
                        } equals new { comparison.OwnedPlexLibraryId, comparison.OwnedPlexMediaId }
                    join remoteTrack in db.PlexMusicTracks on comparison.RemotePlexMediaId equals remoteTrack.Id
                    join albumComparison in db.PlexMusicAlbumComparisons
                        on new
                        {
                            comparison.OwnedPlexLibraryId,
                            comparison.RemotePlexLibraryId,
                            OwnedPlexMediaId = ownedAlbum.Id,
                            RemotePlexMediaId = remoteTrack.PlexAlbumId,
                        } equals new
                        {
                            albumComparison.OwnedPlexLibraryId,
                            albumComparison.RemotePlexLibraryId,
                            albumComparison.OwnedPlexMediaId,
                            albumComparison.RemotePlexMediaId,
                        }
                    where
                        ownedAlbum.PlexLibraryId == ownedLibraryId
                        && batch.Contains(ownedAlbum.PlexArtistId)
                        && comparison.HitState == PlexMediaComparisonHitState.HigherQuality
                        && currentRemoteLibraryIds.Contains(comparison.RemotePlexLibraryId)
                    select ownedAlbum.PlexArtistId
                ).Distinct(),
            ct
        );

        var states = new Dictionary<int, PlexMediaComparisonState>(artistIds.Count);
        foreach (var artistId in artistIds)
        {
            states[artistId] = GetState(partialArtistIds.Contains(artistId), higherQualityArtistIds.Contains(artistId));
        }

        return states;
    }

    private static PlexMediaComparisonState GetState(bool hasPartialChildren, bool hasHigherQuality) =>
        (hasPartialChildren, hasHigherQuality) switch
        {
            (true, true) => PlexMediaComparisonState.PartialAndHigherQuality,
            (true, false) => PlexMediaComparisonState.Partial,
            (false, true) => PlexMediaComparisonState.HigherQuality,
            _ => PlexMediaComparisonState.Owned,
        };
}
