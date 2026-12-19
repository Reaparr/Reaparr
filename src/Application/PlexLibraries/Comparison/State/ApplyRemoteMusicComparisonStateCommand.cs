namespace Reaparr.Application;

public record ApplyRemoteMusicComparisonStateCommand(List<PlexMediaSlimDTO> Items, int RemoteLibraryId)
    : ICommand<Result>;

public class ApplyRemoteMusicComparisonStateCommandValidator : AbstractValidator<ApplyRemoteMusicComparisonStateCommand>
{
    public ApplyRemoteMusicComparisonStateCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Items).NotNull();
        RuleFor(x => x.RemoteLibraryId).GreaterThan(0);
    }
}

public class ApplyRemoteMusicComparisonStateCommandHandler
    : ICommandHandler<ApplyRemoteMusicComparisonStateCommand, Result>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;

    public ApplyRemoteMusicComparisonStateCommandHandler(IReaparrDbContext dbContext, IScheduler scheduler)
    {
        _dbContext = dbContext;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(ApplyRemoteMusicComparisonStateCommand command, CancellationToken ct)
    {
        var items = command.Items;
        foreach (var item in items)
            item.SetComparisonState(PlexMediaComparisonState.NotCompared);

        if (items.Count == 0)
            return Result.Ok();

        var remoteLibraryExists = await _dbContext
            .PlexLibraries.WhereIsNotOwned()
            .AnyAsync(x => x.Id == command.RemoteLibraryId && x.Type == PlexMediaType.MusicArtist, ct);

        if (!remoteLibraryExists)
            return Result.Ok();

        var currentOwnedLibraryIds = await _dbContext.GetCurrentOwnedLibraryIds(
            command.RemoteLibraryId,
            PlexMediaType.MusicArtist,
            ct
        );

        if (currentOwnedLibraryIds.Count == 0)
        {
            var fallbackState = await _dbContext.GetUncomparedComparisonStateAsync(
                _scheduler,
                command.RemoteLibraryId,
                isOwned: false,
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
                ? await ResolveRemoteArtistStatesAsync(command.RemoteLibraryId, currentOwnedLibraryIds, artistIds, ct)
                : new Dictionary<int, PlexMediaComparisonState>();

        var albumHitIdSet = new HashSet<int>();
        var albumTrackCountLookup = new Dictionary<int, int>();
        var albumTrackStats = new Dictionary<int, (int MatchedCount, bool HasHigherQuality)>();
        if (albumIds.Count > 0)
        {
            albumHitIdSet = await _dbContext.ToHashSetInIdBatchesAsync(
                albumIds,
                (db, batch) =>
                    db
                        .PlexMusicAlbumComparisons.Where(x =>
                            x.RemotePlexLibraryId == command.RemoteLibraryId
                            && currentOwnedLibraryIds.Contains(x.OwnedPlexLibraryId)
                            && batch.Contains(x.RemotePlexMediaId)
                        )
                        .Select(x => x.RemotePlexMediaId)
                        .Distinct(),
                ct
            );

            if (albumHitIdSet.Count > 0)
            {
                albumTrackCountLookup = await _dbContext.ToDictionaryInIdBatchesAsync(
                    albumHitIdSet,
                    (db, batch) =>
                        db
                            .PlexMusicAlbums.Where(x =>
                                x.PlexLibraryId == command.RemoteLibraryId && batch.Contains(x.Id)
                            )
                            .Select(x => new { x.Id, TrackCount = x.Tracks.Count }),
                    x => x.Id,
                    x => x.TrackCount,
                    ct
                );

                var albumTrackHits = await _dbContext.ToListInIdBatchesAsync(
                    albumHitIdSet,
                    (db, batch) =>
                        from track in db.PlexMusicTracks
                        join comparison in db.PlexMusicTrackComparisons
                            on new
                            {
                                RemotePlexLibraryId = track.PlexLibraryId,
                                RemotePlexMediaId = track.Id,
                            } equals new { comparison.RemotePlexLibraryId, comparison.RemotePlexMediaId }
                        where
                            track.PlexLibraryId == command.RemoteLibraryId
                            && batch.Contains(track.PlexAlbumId)
                            && currentOwnedLibraryIds.Contains(comparison.OwnedPlexLibraryId)
                        select new
                        {
                            track.PlexAlbumId,
                            comparison.RemotePlexMediaId,
                            comparison.HitState,
                        },
                    ct
                );

                albumTrackStats = albumTrackHits
                    .GroupBy(x => x.PlexAlbumId)
                    .ToDictionary(
                        g => g.Key,
                        g =>
                            (
                                MatchedCount: g.Select(x => x.RemotePlexMediaId).Distinct().Count(),
                                HasHigherQuality: g.Any(x => x.HitState == PlexMediaComparisonHitState.HigherQuality)
                            )
                    );
            }
        }

        var trackHitIdSet = new HashSet<int>();
        var higherTrackIdSet = new HashSet<int>();
        if (trackIds.Count > 0)
        {
            var trackHits = await _dbContext.ToListInIdBatchesAsync(
                trackIds,
                (db, batch) =>
                    db
                        .PlexMusicTrackComparisons.Where(x =>
                            x.RemotePlexLibraryId == command.RemoteLibraryId
                            && currentOwnedLibraryIds.Contains(x.OwnedPlexLibraryId)
                            && batch.Contains(x.RemotePlexMediaId)
                        )
                        .Select(x => new { x.RemotePlexMediaId, x.HitState }),
                ct
            );

            foreach (var hit in trackHits)
            {
                trackHitIdSet.Add(hit.RemotePlexMediaId);
                if (hit.HitState == PlexMediaComparisonHitState.HigherQuality)
                    higherTrackIdSet.Add(hit.RemotePlexMediaId);
            }
        }

        foreach (var item in items)
        {
            switch (item.Type)
            {
                case PlexMediaType.MusicArtist:
                    item.SetComparisonState(
                        artistStateLookup.GetValueOrDefault(item.Id, PlexMediaComparisonState.Missing)
                    );
                    break;

                case PlexMediaType.MusicAlbum:
                    if (
                        !albumHitIdSet.Contains(item.Id)
                        || !albumTrackCountLookup.TryGetValue(item.Id, out var trackCount)
                    )
                    {
                        item.SetComparisonState(PlexMediaComparisonState.Missing);
                        break;
                    }

                    albumTrackStats.TryGetValue(item.Id, out var albumStats);
                    var albumHasPartialChildren = albumStats.MatchedCount < trackCount;
                    item.SetComparisonState(GetState(albumHasPartialChildren, albumStats.HasHigherQuality));
                    break;

                case PlexMediaType.MusicTrack:
                    item.SetComparisonState(
                        !trackHitIdSet.Contains(item.Id) ? PlexMediaComparisonState.Missing
                        : higherTrackIdSet.Contains(item.Id) ? PlexMediaComparisonState.HigherQuality
                        : PlexMediaComparisonState.Owned
                    );
                    break;

                default:
                    item.SetComparisonState(PlexMediaComparisonState.Missing);
                    break;
            }
        }

        return Result.Ok();
    }

    private async Task<Dictionary<int, PlexMediaComparisonState>> ResolveRemoteArtistStatesAsync(
        int remoteLibraryId,
        HashSet<int> currentOwnedLibraryIds,
        HashSet<int> artistIds,
        CancellationToken ct
    )
    {
        var matchedArtistIds = await _dbContext.ToHashSetInIdBatchesAsync(
            artistIds,
            (db, batch) =>
                db
                    .PlexMusicArtistComparisons.Where(x =>
                        x.RemotePlexLibraryId == remoteLibraryId
                        && currentOwnedLibraryIds.Contains(x.OwnedPlexLibraryId)
                        && batch.Contains(x.RemotePlexMediaId)
                    )
                    .Select(x => x.RemotePlexMediaId)
                    .Distinct(),
            ct
        );

        if (matchedArtistIds.Count == 0)
            return new Dictionary<int, PlexMediaComparisonState>();

        var remoteAlbumCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
            matchedArtistIds,
            (db, batch) =>
                db
                    .PlexMusicAlbums.Where(x => x.PlexLibraryId == remoteLibraryId && batch.Contains(x.PlexArtistId))
                    .GroupBy(x => x.PlexArtistId)
                    .Select(g => new { ArtistId = g.Key, Count = g.Count() }),
            x => x.ArtistId,
            x => x.Count,
            ct
        );

        var remoteTrackCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
            matchedArtistIds,
            (db, batch) =>
                from album in db.PlexMusicAlbums
                join track in db.PlexMusicTracks on album.Id equals track.PlexAlbumId
                where album.PlexLibraryId == remoteLibraryId && batch.Contains(album.PlexArtistId)
                group track by album.PlexArtistId into g
                select new { ArtistId = g.Key, Count = g.Count() },
            x => x.ArtistId,
            x => x.Count,
            ct
        );

        var matchedAlbumCounts = await _dbContext.ToDictionaryInIdBatchesAsync(
            matchedArtistIds,
            (db, batch) =>
                from album in db.PlexMusicAlbums
                join comparison in db.PlexMusicAlbumComparisons
                    on new { RemotePlexLibraryId = album.PlexLibraryId, RemotePlexMediaId = album.Id } equals new
                    {
                        comparison.RemotePlexLibraryId,
                        comparison.RemotePlexMediaId,
                    }
                where
                    album.PlexLibraryId == remoteLibraryId
                    && batch.Contains(album.PlexArtistId)
                    && currentOwnedLibraryIds.Contains(comparison.OwnedPlexLibraryId)
                group comparison.RemotePlexMediaId by album.PlexArtistId into g
                select new { ArtistId = g.Key, Count = g.Distinct().Count() },
            x => x.ArtistId,
            x => x.Count,
            ct
        );

        var artistTrackStats = await _dbContext.ToDictionaryInIdBatchesAsync(
            matchedArtistIds,
            (db, batch) =>
                from album in db.PlexMusicAlbums
                join track in db.PlexMusicTracks on album.Id equals track.PlexAlbumId
                join comparison in db.PlexMusicTrackComparisons
                    on new { RemotePlexLibraryId = track.PlexLibraryId, RemotePlexMediaId = track.Id } equals new
                    {
                        comparison.RemotePlexLibraryId,
                        comparison.RemotePlexMediaId,
                    }
                where
                    album.PlexLibraryId == remoteLibraryId
                    && batch.Contains(album.PlexArtistId)
                    && currentOwnedLibraryIds.Contains(comparison.OwnedPlexLibraryId)
                group comparison by album.PlexArtistId into g
                select new
                {
                    ArtistId = g.Key,
                    MatchedTrackCount = g.Select(x => x.RemotePlexMediaId).Distinct().Count(),
                    HasHigherQuality = g.Any(x => x.HitState == PlexMediaComparisonHitState.HigherQuality),
                },
            x => x.ArtistId,
            x => x,
            ct
        );

        var states = new Dictionary<int, PlexMediaComparisonState>(matchedArtistIds.Count);
        foreach (var artistId in matchedArtistIds)
        {
            var hasPartialAlbums =
                remoteAlbumCounts.GetValueOrDefault(artistId) > matchedAlbumCounts.GetValueOrDefault(artistId);
            artistTrackStats.TryGetValue(artistId, out var trackStats);
            var hasPartialTracks = remoteTrackCounts.GetValueOrDefault(artistId) > (trackStats?.MatchedTrackCount ?? 0);
            var hasHigherQuality = trackStats?.HasHigherQuality == true;
            states[artistId] = GetState(hasPartialAlbums || hasPartialTracks, hasHigherQuality);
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
