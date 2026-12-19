using Quartz;

namespace Reaparr.Application.UnitTests;

public class ApplyOwnedMusicComparisonStateCommandUnitTests : BaseCommandUnitTest<ApplyOwnedMusicComparisonStateCommand>
{
    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    public async Task ShouldProjectMissingRemoteDescendants_WhenOwnedMusicHasMatchedArtistAndEdition(
        bool matchArtist,
        bool matchTrack,
        bool matchEmptyAlbum
    )
    {
        // Arrange
        await SetupDatabase(87401, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await SetOwnedOverrideAsync(libraries[0].PlexServerId, false);
        await SetOwnedOverrideAsync(libraries[1].PlexServerId, true);
        await AddCurrentScopeAsync(libraries[0], libraries[1]);
        var artists = await dbContext.PlexMusicArtists.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var albums = await dbContext.PlexMusicAlbums.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var tracks = await dbContext.PlexMusicTracks.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var remoteArtist = artists.Single(x => x.PlexLibraryId == libraries[0].Id);
        var ownedArtist = artists.Single(x => x.PlexLibraryId == libraries[1].Id);
        var remoteAlbum = albums.First(x => x.PlexArtistId == remoteArtist.Id);
        var ownedAlbum = albums.First(x => x.PlexArtistId == ownedArtist.Id);
        var ownedExtraAlbum = albums.Last(x => x.PlexArtistId == ownedArtist.Id);
        var remoteTrack = tracks.Single(x => x.PlexAlbumId == remoteAlbum.Id);
        var ownedTrack = tracks.Single(x => x.PlexAlbumId == ownedAlbum.Id);
        // Unmatched empty remote albums still make the artist Partial even if all tracks match.
        var emptyRemoteAlbumId = albums.Last(y => y.PlexArtistId == remoteArtist.Id).Id;
        await dbContext
            .PlexMusicTracks.Where(x => x.PlexAlbumId == emptyRemoteAlbumId)
            .ExecuteDeleteAsync(CancellationToken);
        if (matchArtist)
        {
            dbContext.PlexMusicArtistComparisons.Add(
                new PlexMusicArtistComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = remoteArtist.Id,
                    OwnedPlexMediaId = ownedArtist.Id,
                    MatchType = PlexMediaComparisonMatchType.NormalizedTitleAndYear,
                    ComparedAt = DateTime.UtcNow,
                }
            );
            dbContext.PlexMusicAlbumComparisons.Add(
                new PlexMusicAlbumComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = remoteAlbum.Id,
                    OwnedPlexMediaId = ownedAlbum.Id,
                    MatchType = PlexMediaComparisonMatchType.NormalizedTitleAndYear,
                    ComparedAt = DateTime.UtcNow,
                }
            );
        }
        if (matchTrack)
            dbContext.PlexMusicTrackComparisons.Add(
                new PlexMusicTrackComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = remoteTrack.Id,
                    OwnedPlexMediaId = ownedTrack.Id,
                    MatchType = PlexMediaComparisonMatchType.ParentAndChildNumbers,
                    ComparedAt = DateTime.UtcNow,
                }
            );
        if (matchEmptyAlbum)
            dbContext.PlexMusicAlbumComparisons.Add(
                new PlexMusicAlbumComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = emptyRemoteAlbumId,
                    OwnedPlexMediaId = ownedExtraAlbum.Id,
                    MatchType = PlexMediaComparisonMatchType.NormalizedTitleAndYear,
                    ComparedAt = DateTime.UtcNow,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        var items = new List<PlexMediaSlimDTO>
        {
            ownedArtist.ToSlimDTOMapper(),
            ownedAlbum.ToSlimDTOMapper(),
            ownedExtraAlbum.ToSlimDTOMapper(),
            ownedTrack.ToSlimDTOMapper(),
        };

        // Act
        var result = await TestHandlerExecuteAsync(new ApplyOwnedMusicComparisonStateCommand(items, libraries[1].Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        items
            .Select(x => x.ComparisonId)
            .ShouldBe(
                new[]
                {
                    (
                        matchArtist && (!matchTrack || !matchEmptyAlbum)
                            ? PlexMediaComparisonState.Partial
                            : PlexMediaComparisonState.Owned
                    ).ToComparisonId(),
                    (
                        matchArtist && !matchTrack ? PlexMediaComparisonState.Partial : PlexMediaComparisonState.Owned
                    ).ToComparisonId(),
                    PlexMediaComparisonState.Owned.ToComparisonId(),
                    PlexMediaComparisonState.Owned.ToComparisonId(),
                }
            );
        Mock.Mock<IScheduler>()
            .Verify(x => x.QueryJobs(It.IsAny<JobQuery>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCountDistinctRemoteTracksWithinMatchedParents_WhenArtistHasMultipleOwnedAlbumMatches(
        bool matchSecondTrack
    )
    {
        // Arrange
        await SetupDatabase(87403, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 2;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await SetOwnedOverrideAsync(libraries[0].PlexServerId, false);
        await SetOwnedOverrideAsync(libraries[1].PlexServerId, true);
        await AddCurrentScopeAsync(libraries[0], libraries[1]);
        var artists = await dbContext.PlexMusicArtists.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var albums = await dbContext.PlexMusicAlbums.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var tracks = await dbContext.PlexMusicTracks.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var remoteArtist = artists.First(x => x.PlexLibraryId == libraries[0].Id);
        var ownedArtist = artists.First(x => x.PlexLibraryId == libraries[1].Id);
        var otherOwnedArtist = artists.Last(x => x.PlexLibraryId == libraries[1].Id);
        var remoteAlbum = albums.First(x => x.PlexArtistId == remoteArtist.Id);
        var ownedAlbums = albums.Where(x => x.PlexArtistId == ownedArtist.Id).ToList();
        var remoteTracks = tracks.Where(x => x.PlexAlbumId == remoteAlbum.Id).ToList();
        var firstOwnedTrack = tracks.First(x => x.PlexAlbumId == ownedAlbums[0].Id);
        var duplicateOwnedTrack = tracks.Last(x => x.PlexAlbumId == ownedAlbums[0].Id);
        var secondOwnedTrack = tracks.First(x => x.PlexAlbumId == ownedAlbums[1].Id);
        var unrelatedOwnedTrack = tracks.First(x =>
            albums.Single(y => y.Id == x.PlexAlbumId).PlexArtistId == otherOwnedArtist.Id
        );
        remoteTracks.Count.ShouldBe(2);
        ownedAlbums.Count.ShouldBe(2);
        await dbContext
            .PlexMusicAlbums.Where(x => x.PlexArtistId == remoteArtist.Id && x.Id != remoteAlbum.Id)
            .ExecuteDeleteAsync(CancellationToken);

        dbContext.PlexMusicArtistComparisons.Add(
            new PlexMusicArtistComparison
            {
                RemotePlexLibraryId = libraries[0].Id,
                OwnedPlexLibraryId = libraries[1].Id,
                RemotePlexMediaId = remoteArtist.Id,
                OwnedPlexMediaId = ownedArtist.Id,
                MatchType = PlexMediaComparisonMatchType.NormalizedTitleAndYear,
                ComparedAt = DateTime.UtcNow,
            }
        );
        foreach (var ownedAlbum in ownedAlbums)
        {
            dbContext.PlexMusicAlbumComparisons.Add(
                new PlexMusicAlbumComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = remoteAlbum.Id,
                    OwnedPlexMediaId = ownedAlbum.Id,
                    MatchType = PlexMediaComparisonMatchType.NormalizedTitleAndYear,
                    ComparedAt = DateTime.UtcNow,
                }
            );
        }
        var trackMatches = new[]
        {
            (RemoteId: remoteTracks[0].Id, OwnedId: firstOwnedTrack.Id),
            (RemoteId: remoteTracks[0].Id, OwnedId: duplicateOwnedTrack.Id),
            (RemoteId: remoteTracks[1].Id, OwnedId: matchSecondTrack ? secondOwnedTrack.Id : unrelatedOwnedTrack.Id),
        };
        foreach (var match in trackMatches)
        {
            dbContext.PlexMusicTrackComparisons.Add(
                new PlexMusicTrackComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = match.RemoteId,
                    OwnedPlexMediaId = match.OwnedId,
                    MatchType = PlexMediaComparisonMatchType.ParentAndChildNumbers,
                    ComparedAt = DateTime.UtcNow,
                }
            );
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        var items = new List<PlexMediaSlimDTO>
        {
            ownedArtist.ToSlimDTOMapper(),
            ownedAlbums[0].ToSlimDTOMapper(),
            ownedAlbums[1].ToSlimDTOMapper(),
            firstOwnedTrack.ToSlimDTOMapper(),
        };

        // Act
        var result = await TestHandlerExecuteAsync(new ApplyOwnedMusicComparisonStateCommand(items, libraries[1].Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        items
            .Select(x => x.ComparisonId)
            .ShouldBe(
                new[]
                {
                    (
                        matchSecondTrack ? PlexMediaComparisonState.Owned : PlexMediaComparisonState.Partial
                    ).ToComparisonId(),
                    PlexMediaComparisonState.Partial.ToComparisonId(),
                    PlexMediaComparisonState.Partial.ToComparisonId(),
                    PlexMediaComparisonState.Owned.ToComparisonId(),
                }
            );
        Mock.Mock<IScheduler>()
            .Verify(x => x.QueryJobs(It.IsAny<JobQuery>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(
                x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldProjectStoredHit_WhenEitherLibraryIsOutdated(bool staleRemoteLibrary)
    {
        // Arrange
        await SetupDatabase(87402, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await SetOwnedOverrideAsync(libraries[0].PlexServerId, false);
        await SetOwnedOverrideAsync(libraries[1].PlexServerId, true);
        await AddCurrentScopeAsync(libraries[0], libraries[1]);
        var remoteArtist = await dbContext.PlexMusicArtists.SingleAsync(x => x.PlexLibraryId == libraries[0].Id);
        var ownedArtist = await dbContext.PlexMusicArtists.SingleAsync(x => x.PlexLibraryId == libraries[1].Id);
        var remoteAlbum = await dbContext.PlexMusicAlbums.SingleAsync(x => x.PlexArtistId == remoteArtist.Id);
        var ownedAlbum = await dbContext.PlexMusicAlbums.SingleAsync(x => x.PlexArtistId == ownedArtist.Id);
        var remoteTrack = await dbContext.PlexMusicTracks.SingleAsync(x => x.PlexAlbumId == remoteAlbum.Id);
        var ownedTrack = await dbContext.PlexMusicTracks.SingleAsync(x => x.PlexAlbumId == ownedAlbum.Id);
        dbContext.PlexMusicArtistComparisons.Add(
            new PlexMusicArtistComparison
            {
                RemotePlexLibraryId = libraries[0].Id,
                OwnedPlexLibraryId = libraries[1].Id,
                RemotePlexMediaId = remoteArtist.Id,
                OwnedPlexMediaId = ownedArtist.Id,
                MatchType = PlexMediaComparisonMatchType.PlexArtistGuid,
                ComparedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicAlbumComparisons.Add(
            new PlexMusicAlbumComparison
            {
                RemotePlexLibraryId = libraries[0].Id,
                OwnedPlexLibraryId = libraries[1].Id,
                RemotePlexMediaId = remoteAlbum.Id,
                OwnedPlexMediaId = ownedAlbum.Id,
                MatchType = PlexMediaComparisonMatchType.PlexAlbumGuid,
                ComparedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicTrackComparisons.Add(
            new PlexMusicTrackComparison
            {
                RemotePlexLibraryId = libraries[0].Id,
                OwnedPlexLibraryId = libraries[1].Id,
                RemotePlexMediaId = remoteTrack.Id,
                OwnedPlexMediaId = ownedTrack.Id,
                HitState = PlexMediaComparisonHitState.HigherQuality,
                MatchType = PlexMediaComparisonMatchType.PlexTrackGuid,
                ComparedAt = DateTime.UtcNow,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        if (staleRemoteLibrary)
            await dbContext
                .PlexLibraries.Where(x => x.Id == libraries[0].Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.Outdated, true), CancellationToken);
        else
            await dbContext
                .PlexLibraries.Where(x => x.Id == libraries[1].Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.Outdated, true), CancellationToken);
        var items = new List<PlexMediaSlimDTO>
        {
            ownedArtist.ToSlimDTOMapper(),
            ownedAlbum.ToSlimDTOMapper(),
            ownedTrack.ToSlimDTOMapper(),
        };

        // Act
        var result = await TestHandlerExecuteAsync(new ApplyOwnedMusicComparisonStateCommand(items, libraries[1].Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        items
            .Select(x => (x.Id, x.ComparisonId))
            .ShouldBe([
                (ownedArtist.Id, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
                (ownedAlbum.Id, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
                (ownedTrack.Id, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
            ]);
        Mock.Mock<IScheduler>()
            .Verify(x => x.QueryJobs(It.IsAny<JobQuery>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    public async Task ShouldKeepAnyHigherQualityHitAcrossRemoteScopes_WhenAnotherCopyIsEqualOrBetter(
        int higherQualityIndex
    )
    {
        // Arrange
        await SetupDatabase(87404, config =>
        {
            config.PlexServerCount = 3;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await SetOwnedOverrideAsync(libraries[0].PlexServerId, false);
        await SetOwnedOverrideAsync(libraries[1].PlexServerId, false);
        await SetOwnedOverrideAsync(libraries[2].PlexServerId, true);
        var artists = await dbContext.PlexMusicArtists.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        var albums = await dbContext.PlexMusicAlbums.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        var tracks = await dbContext.PlexMusicTracks.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        var ownedArtist = artists.Single(x => x.PlexLibraryId == libraries[2].Id);
        var ownedAlbum = albums.Single(x => x.PlexArtistId == ownedArtist.Id);
        var ownedTrack = tracks.Single(x => x.PlexAlbumId == ownedAlbum.Id);
        for (var index = 0; index < 2; index++)
        {
            var remoteLibrary = libraries[index];
            var remoteArtist = artists.Single(x => x.PlexLibraryId == remoteLibrary.Id);
            var remoteAlbum = albums.Single(x => x.PlexArtistId == remoteArtist.Id);
            var remoteTrack = tracks.Single(x => x.PlexAlbumId == remoteAlbum.Id);
            await AddCurrentScopeAsync(remoteLibrary, libraries[2]);
            dbContext.PlexMusicArtistComparisons.Add(
                new PlexMusicArtistComparison
                {
                    RemotePlexLibraryId = remoteLibrary.Id,
                    OwnedPlexLibraryId = libraries[2].Id,
                    RemotePlexMediaId = remoteArtist.Id,
                    OwnedPlexMediaId = ownedArtist.Id,
                    MatchType = PlexMediaComparisonMatchType.PlexArtistGuid,
                    ComparedAt = DateTime.UtcNow,
                }
            );
            dbContext.PlexMusicAlbumComparisons.Add(
                new PlexMusicAlbumComparison
                {
                    RemotePlexLibraryId = remoteLibrary.Id,
                    OwnedPlexLibraryId = libraries[2].Id,
                    RemotePlexMediaId = remoteAlbum.Id,
                    OwnedPlexMediaId = ownedAlbum.Id,
                    MatchType = PlexMediaComparisonMatchType.PlexAlbumGuid,
                    ComparedAt = DateTime.UtcNow,
                }
            );
            dbContext.PlexMusicTrackComparisons.Add(
                new PlexMusicTrackComparison
                {
                    RemotePlexLibraryId = remoteLibrary.Id,
                    OwnedPlexLibraryId = libraries[2].Id,
                    RemotePlexMediaId = remoteTrack.Id,
                    OwnedPlexMediaId = ownedTrack.Id,
                    HitState =
                        index == higherQualityIndex
                            ? PlexMediaComparisonHitState.HigherQuality
                            : PlexMediaComparisonHitState.Matched,
                    MatchType = PlexMediaComparisonMatchType.PlexTrackGuid,
                    ComparedAt = DateTime.UtcNow,
                }
            );
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        var hits = await dbContext
            .PlexMusicTrackComparisons.OrderBy(x => x.RemotePlexLibraryId)
            .ToListAsync(CancellationToken);
        hits.Select(x => (x.RemotePlexLibraryId, x.OwnedPlexMediaId, x.HitState))
            .ShouldBe([
                (
                    libraries[0].Id,
                    ownedTrack.Id,
                    higherQualityIndex == 0
                        ? PlexMediaComparisonHitState.HigherQuality
                        : PlexMediaComparisonHitState.Matched
                ),
                (
                    libraries[1].Id,
                    ownedTrack.Id,
                    higherQualityIndex == 1
                        ? PlexMediaComparisonHitState.HigherQuality
                        : PlexMediaComparisonHitState.Matched
                ),
            ]);
        var items = new List<PlexMediaSlimDTO>
        {
            ownedArtist.ToSlimDTOMapper() with
            {
                ComparisonId = PlexMediaComparisonState.Owned.ToComparisonId(),
            },
            ownedAlbum.ToSlimDTOMapper() with
            {
                ComparisonId = PlexMediaComparisonState.Owned.ToComparisonId(),
            },
            ownedTrack.ToSlimDTOMapper() with
            {
                ComparisonId = PlexMediaComparisonState.Owned.ToComparisonId(),
            },
        };

        // Act
        var result = await TestHandlerExecuteAsync(new ApplyOwnedMusicComparisonStateCommand(items, libraries[2].Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        items
            .Select(x => (x.Id, x.Type, x.ComparisonId))
            .ShouldBe([
                (ownedArtist.Id, PlexMediaType.MusicArtist, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
                (ownedAlbum.Id, PlexMediaType.MusicAlbum, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
                (ownedTrack.Id, PlexMediaType.MusicTrack, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
            ]);
        Mock.Mock<IScheduler>()
            .Verify(
                x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IScheduler>()
            .Verify(x => x.QueryJobs(It.IsAny<JobQuery>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldProjectAllArtistStates_WhenOnlyArtistItemsAreRequested()
    {
        // Arrange
        await SetupDatabase(87405, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 4;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await SetOwnedOverrideAsync(libraries[0].PlexServerId, false);
        await SetOwnedOverrideAsync(libraries[1].PlexServerId, true);
        await AddCurrentScopeAsync(libraries[0], libraries[1]);
        var remoteArtists = await dbContext
            .PlexMusicArtists.Where(x => x.PlexLibraryId == libraries[0].Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var ownedArtists = await dbContext
            .PlexMusicArtists.Where(x => x.PlexLibraryId == libraries[1].Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var albums = await dbContext.PlexMusicAlbums.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var tracks = await dbContext.PlexMusicTracks.OrderBy(x => x.Id).ToListAsync(CancellationToken);

        // Artist 0: Owned (all remote albums & tracks covered, no higher quality)
        // Artist 1: Partial (1 remote track missing)
        // Artist 2: HigherQuality (all covered, 1 track HigherQuality)
        // Artist 3: PartialAndHigherQuality (1 remote album missing, 1 track HigherQuality)
        for (var i = 0; i < 4; i++)
        {
            dbContext.PlexMusicArtistComparisons.Add(
                new PlexMusicArtistComparison
                {
                    RemotePlexLibraryId = libraries[0].Id,
                    OwnedPlexLibraryId = libraries[1].Id,
                    RemotePlexMediaId = remoteArtists[i].Id,
                    OwnedPlexMediaId = ownedArtists[i].Id,
                    MatchType = PlexMediaComparisonMatchType.PlexArtistGuid,
                    ComparedAt = DateTime.UtcNow,
                }
            );
            var remoteAlbums = albums.Where(x => x.PlexArtistId == remoteArtists[i].Id).ToList();
            var ownedAlbums = albums.Where(x => x.PlexArtistId == ownedArtists[i].Id).ToList();
            var albumLimit = i == 3 ? 1 : remoteAlbums.Count;
            for (var a = 0; a < albumLimit; a++)
            {
                dbContext.PlexMusicAlbumComparisons.Add(
                    new PlexMusicAlbumComparison
                    {
                        RemotePlexLibraryId = libraries[0].Id,
                        OwnedPlexLibraryId = libraries[1].Id,
                        RemotePlexMediaId = remoteAlbums[a].Id,
                        OwnedPlexMediaId = ownedAlbums[a].Id,
                        MatchType = PlexMediaComparisonMatchType.PlexAlbumGuid,
                        ComparedAt = DateTime.UtcNow,
                    }
                );
                var remoteTracks = tracks.Where(x => x.PlexAlbumId == remoteAlbums[a].Id).ToList();
                var ownedTracks = tracks.Where(x => x.PlexAlbumId == ownedAlbums[a].Id).ToList();
                var trackLimit = i == 1 && a == 1 ? 1 : remoteTracks.Count;
                for (var t = 0; t < trackLimit; t++)
                {
                    var isHigher = (i is 2 or 3) && a == 0 && t == 0;
                    dbContext.PlexMusicTrackComparisons.Add(
                        new PlexMusicTrackComparison
                        {
                            RemotePlexLibraryId = libraries[0].Id,
                            OwnedPlexLibraryId = libraries[1].Id,
                            RemotePlexMediaId = remoteTracks[t].Id,
                            OwnedPlexMediaId = ownedTracks[t].Id,
                            HitState = isHigher
                                ? PlexMediaComparisonHitState.HigherQuality
                                : PlexMediaComparisonHitState.Matched,
                            MatchType = PlexMediaComparisonMatchType.PlexTrackGuid,
                            ComparedAt = DateTime.UtcNow,
                        }
                    );
                }
            }
        }
        await dbContext.SaveChangesAsync(CancellationToken);

        var items = ownedArtists.Select(x => x.ToSlimDTOMapper()).ToList();

        // Act
        var result = await TestHandlerExecuteAsync(new ApplyOwnedMusicComparisonStateCommand(items, libraries[1].Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        items
            .Select(x => x.ComparisonId)
            .ShouldBe([
                PlexMediaComparisonState.Owned.ToComparisonId(),
                PlexMediaComparisonState.Partial.ToComparisonId(),
                PlexMediaComparisonState.HigherQuality.ToComparisonId(),
                PlexMediaComparisonState.PartialAndHigherQuality.ToComparisonId(),
            ]);
    }

    [Test]
    public async Task ShouldProjectStateForLargeItemBatch_WhenItemsExceedSqliteVariableLimit()
    {
        // Arrange
        await SetupDatabase(86, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.PlexAccountCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });

        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var remoteLibrary = libraries[0];
        var ownedLibrary = libraries[1];
        await SetOwnedOverrideAsync(remoteLibrary.PlexServerId, false);
        await SetOwnedOverrideAsync(ownedLibrary.PlexServerId, true);
        await AddCurrentScopeAsync(remoteLibrary, ownedLibrary);

        var remoteArtist = await dbContext.PlexMusicArtists.SingleAsync(
            x => x.PlexLibraryId == remoteLibrary.Id,
            CancellationToken
        );
        var ownedArtist = await dbContext.PlexMusicArtists.SingleAsync(
            x => x.PlexLibraryId == ownedLibrary.Id,
            CancellationToken
        );
        var remoteAlbum = await dbContext.PlexMusicAlbums.SingleAsync(
            x => x.PlexLibraryId == remoteLibrary.Id,
            CancellationToken
        );
        var ownedAlbum = await dbContext.PlexMusicAlbums.SingleAsync(
            x => x.PlexLibraryId == ownedLibrary.Id,
            CancellationToken
        );
        var remoteTrack = await dbContext.PlexMusicTracks.SingleAsync(
            x => x.PlexLibraryId == remoteLibrary.Id,
            CancellationToken
        );
        var ownedTrack = await dbContext.PlexMusicTracks.SingleAsync(
            x => x.PlexLibraryId == ownedLibrary.Id,
            CancellationToken
        );

        dbContext.PlexMusicArtistComparisons.Add(
            new PlexMusicArtistComparison
            {
                RemotePlexLibraryId = remoteLibrary.Id,
                OwnedPlexLibraryId = ownedLibrary.Id,
                RemotePlexMediaId = remoteArtist.Id,
                OwnedPlexMediaId = ownedArtist.Id,
                MatchType = PlexMediaComparisonMatchType.PlexArtistGuid,
                ComparedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicAlbumComparisons.Add(
            new PlexMusicAlbumComparison
            {
                RemotePlexLibraryId = remoteLibrary.Id,
                OwnedPlexLibraryId = ownedLibrary.Id,
                RemotePlexMediaId = remoteAlbum.Id,
                OwnedPlexMediaId = ownedAlbum.Id,
                MatchType = PlexMediaComparisonMatchType.PlexAlbumGuid,
                ComparedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicTrackComparisons.Add(
            new PlexMusicTrackComparison
            {
                RemotePlexLibraryId = remoteLibrary.Id,
                OwnedPlexLibraryId = ownedLibrary.Id,
                RemotePlexMediaId = remoteTrack.Id,
                OwnedPlexMediaId = ownedTrack.Id,
                HitState = PlexMediaComparisonHitState.HigherQuality,
                MatchType = PlexMediaComparisonMatchType.PlexTrackGuid,
                ComparedAt = DateTime.UtcNow,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        var items = new List<PlexMediaSlimDTO>(120_003);
        for (var i = 0; i < 40_000; i++)
        {
            items.Add(CreateSyntheticItem(PlexMediaType.MusicArtist, 1_000_000 + i, ownedLibrary));
            items.Add(CreateSyntheticItem(PlexMediaType.MusicAlbum, 2_000_000 + i, ownedLibrary));
            items.Add(CreateSyntheticItem(PlexMediaType.MusicTrack, 3_000_000 + i, ownedLibrary));
        }
        items.Add(ownedArtist.ToSlimDTOMapper());
        items.Add(ownedAlbum.ToSlimDTOMapper());
        items.Add(ownedTrack.ToSlimDTOMapper());

        // Act
        var result = await TestHandlerExecuteAsync(new ApplyOwnedMusicComparisonStateCommand(items, ownedLibrary.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        items.Take(120_000).ShouldAllBe(x => x.ComparisonId == PlexMediaComparisonState.Owned.ToComparisonId());
        items[^3].ComparisonId.ShouldBe(PlexMediaComparisonState.HigherQuality.ToComparisonId());
        items[^2].ComparisonId.ShouldBe(PlexMediaComparisonState.HigherQuality.ToComparisonId());
        items[^1].ComparisonId.ShouldBe(PlexMediaComparisonState.HigherQuality.ToComparisonId());
    }

    private static PlexMediaSlimDTO CreateSyntheticItem(PlexMediaType mediaType, int id, PlexLibrary library) =>
        new()
        {
            Id = id,
            PlexApiRatingKey = id,
            PlexApiMetaDataKey = id,
            Title = $"Owned {id}",
            SortIndex = id,
            Year = 2020,
            Duration = 0,
            MediaSize = 0,
            ChildCount = 0,
            GrandChildCount = 0,
            AddedAt = DateTime.UtcNow,
            UpdatedAt = null,
            PlexLibraryId = library.Id,
            PlexServerId = library.PlexServerId,
            Type = mediaType,
            HasThumb = false,
            Qualities = [],
        };
}
