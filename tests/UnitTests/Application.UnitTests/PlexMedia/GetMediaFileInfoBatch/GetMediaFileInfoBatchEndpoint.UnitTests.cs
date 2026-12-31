namespace Reaparr.Application.UnitTests;

public class GetMediaFileInfoBatchEndpointUnitTests
    : BaseEndpointUnitTest<
        GetMediaFileInfoBatchEndpoint,
        GetMediaFileInfoBatchEndpointRequest,
        ResultDTO<List<PlexMediaFileInfoBatchItemDTO>>
    >
{
    private static PlexMediaFileInfoDTO CreateFile(long mediaId, long partId) =>
        new()
        {
            PlexApiMediaId = mediaId,
            PlexApiPartId = partId,
            PartIndex = 0,
            Streams = [],
            IsAccessible = null,
            IsAvailable = null,
            IsOptimizedVersion = null,
            BitrateKbps = null,
            AspectRatio = null,
            Width = null,
            Height = null,
            VideoProfile = null,
            VideoFrameRate = null,
        };

    [Test]
    public async Task ShouldInspectOnlyRequestedEpisodesOfOneShowAndMapPartialResultsBackToLocalIds()
    {
        // Arrange
        await SetupDatabase(80303, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 2;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 3;
        });
        var episodes = await IDbContext
            .PlexTvShowEpisodes.Include(x => x.PlexLibrary)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var first = episodes.First();
        var second = episodes.First(x => x.TvShowId == first.TvShowId && x.Id != first.Id);
        var foreign = episodes.First(x => x.PlexLibraryId != first.PlexLibraryId);
        var section = first.PlexLibrary.ShouldNotBeNull().Key;
        var keys = new[] { first.PlexApiRatingKey, second.PlexApiRatingKey };
        var file = CreateFile(35, 74);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaInspectionCommand>(c =>
                        c.PlexServerId == first.PlexServerId
                        && c.PlexLibraryId == first.PlexLibraryId
                        && c.LibrarySectionKey == section
                        && c.IncludeStreams
                        && c.RatingKeys.Length == 2
                        && c.RatingKeys.Order().SequenceEqual(keys.Order())
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new MediaInspection(null, new() { [second.PlexApiRatingKey] = [file] })))
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaFileInfoBatchEndpointRequest
            {
                RootType = PlexMediaType.TvShow,
                RootId = first.TvShowId,
                MediaIds = [second.Id, first.Id, foreign.Id, second.Id, int.MaxValue],
            }
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var match = result.Value.ShouldNotBeNull().ShouldHaveSingleItem();
        match.MediaId.ShouldBe(second.Id);
        match.Files.ShouldHaveSingleItem().PlexApiPartId.ShouldBe(74L);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldInspectTracksAcrossAlbumsOfOneArtistWithoutIncludingAnotherArtistsTracks()
    {
        // Arrange
        await SetupDatabase(80304, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 2;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 2;
        });
        var tracks = await IDbContext
            .PlexMusicTracks.Select(x => new
            {
                x.Id,
                x.PlexAlbumId,
                x.PlexAlbum!.PlexArtistId,
                x.PlexApiRatingKey,
                x.PlexServerId,
                x.PlexLibraryId,
                x.PlexLibrary!.Key,
            })
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var first = tracks.First();
        var second = tracks.First(x => x.PlexArtistId == first.PlexArtistId && x.PlexAlbumId != first.PlexAlbumId);
        var foreign = tracks.First(x => x.PlexArtistId != first.PlexArtistId);
        var keys = new[] { first.PlexApiRatingKey, second.PlexApiRatingKey };
        var file = CreateFile(51, 52);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaInspectionCommand>(c =>
                        c.PlexServerId == first.PlexServerId
                        && c.PlexLibraryId == first.PlexLibraryId
                        && c.LibrarySectionKey == first.Key
                        && c.IncludeStreams
                        && c.RatingKeys.Order().SequenceEqual(keys.Order())
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new MediaInspection(null, new() { [first.PlexApiRatingKey] = [file] })))
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaFileInfoBatchEndpointRequest
            {
                RootType = PlexMediaType.MusicArtist,
                RootId = first.PlexArtistId,
                MediaIds = [foreign.Id, second.Id, first.Id, first.Id],
            }
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var match = result.Value.ShouldNotBeNull().ShouldHaveSingleItem();
        match.MediaId.ShouldBe(first.Id);
        match.Files.ShouldHaveSingleItem().PlexApiPartId.ShouldBe(52L);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRejectAnUnsupportedRootInsteadOfQueryingTracks()
    {
        var response = await TestEndpointHandleAsync(
            new GetMediaFileInfoBatchEndpointRequest
            {
                RootType = PlexMediaType.Movie,
                RootId = 1,
                MediaIds = [1],
            }
        );

        response.IsValid.ShouldBeFalse();
        response
            .ValidationResult.ShouldNotBeNull()
            .Errors.Select(x => x.PropertyName)
            .ShouldBe([nameof(GetMediaFileInfoBatchEndpointRequest.RootType)]);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0)]
    [Arguments(26)]
    public async Task ShouldRejectEmptyOrOversizedBatchesBeforeContactingPlex(int count)
    {
        // Arrange
        var request = new GetMediaFileInfoBatchEndpointRequest
        {
            RootType = PlexMediaType.TvShow,
            RootId = 1,
            MediaIds = Enumerable.Range(1, count).ToArray(),
        };

        // Act
        var response = await TestEndpointHandleAsync(request);

        // Assert
        response.IsValid.ShouldBeFalse();
        response
            .ValidationResult.ShouldNotBeNull()
            .Errors.Select(x => x.PropertyName)
            .ShouldBe([nameof(request.MediaIds)]);
        response.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }
}
