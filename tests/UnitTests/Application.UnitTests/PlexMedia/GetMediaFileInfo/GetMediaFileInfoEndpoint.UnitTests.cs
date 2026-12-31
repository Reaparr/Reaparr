namespace Reaparr.Application.UnitTests;

public class GetMediaFileInfoEndpointUnitTests
    : BaseEndpointUnitTest<
        GetMediaFileInfoEndpoint,
        GetMediaFileInfoEndpointRequest,
        ResultDTO<List<PlexMediaFileInfoDTO>>
    >
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldInspectOnlyTheRequestedEpisodeAndHideUpstreamErrors_WhenOpeningItsRow(bool available)
    {
        // Arrange
        await SetupDatabase(80301, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 2;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var db = IDbContext;
        var episode = await db
            .PlexTvShowEpisodes.Include(x => x.PlexLibrary)
            .OrderByDescending(x => x.Id)
            .FirstAsync(CancellationToken);
        var section = episode.PlexLibrary.ShouldNotBeNull().Key;
        var file = new PlexMediaFileInfoDTO
        {
            PlexApiMediaId = 27,
            PlexApiPartId = 15,
            PartIndex = 0,
            IsAccessible = null,
            IsAvailable = null,
            IsOptimizedVersion = null,
            BitrateKbps = null,
            AspectRatio = null,
            Width = null,
            Height = null,
            VideoProfile = null,
            VideoFrameRate = null,
            Streams =
            [
                new PlexMediaStreamDTO
                {
                    StreamType = StreamType.Audio,
                    Language = "Dutch",
                    LanguageCode = null,
                    LanguageFilter = null,
                    Codec = null,
                    Format = null,
                    Title = null,
                    Profile = null,
                    BitrateKbps = null,
                    BitDepth = null,
                    SampleRateHz = null,
                    Channels = null,
                    ChannelLayout = null,
                    Width = null,
                    Height = null,
                    FrameRate = null,
                    Level = null,
                    ChromaSubsampling = null,
                    ScanType = null,
                    ColorSpace = null,
                    ColorPrimaries = null,
                    ColorTransfer = null,
                    DolbyVisionProfile = null,
                    HdrFormat = null,
                    IsDefault = null,
                    IsSelected = null,
                    Forced = null,
                    Original = null,
                    Dub = null,
                    HearingImpaired = null,
                    VisualImpaired = null,
                    ClosedCaptions = null,
                    IsExternal = null,
                },
            ],
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaInspectionCommand>(c =>
                        c.PlexServerId == episode.PlexServerId
                        && c.PlexLibraryId == episode.PlexLibraryId
                        && c.LibrarySectionKey == section
                        && c.IncludeStreams
                        && c.RatingKeys.SequenceEqual(new[] { episode.PlexApiRatingKey })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                available
                    ? Result.Ok(new MediaInspection(null, new() { [episode.PlexApiRatingKey] = [file] }))
                    : Result.Fail<MediaInspection>("private upstream error")
            )
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaFileInfoEndpointRequest(episode.Id, PlexMediaType.Episode)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(available ? 200 : 502);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBe(available);
        result.Errors.Count.ShouldBe(available ? 0 : 1);
        if (available)
        {
            var part = result.Value.ShouldNotBeNull().ShouldHaveSingleItem();
            (part.PlexApiMediaId, part.PlexApiPartId, part.PartIndex).ShouldBe((27L, 15L, 0));
            part.Streams.Select(x => (x.StreamType, x.Language)).ShouldBe([(StreamType.Audio, "Dutch")]);
        }
        else
        {
            result.Value.ShouldBeNull();
            result.Errors.Single().Message.ShouldNotContain("private upstream error");
            result.Errors.Single().Reasons.ShouldBeEmpty();
        }
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldNotContactPlex_WhenTheFileOwnerIsMissing(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(80302, _ => { });

        // Act
        var response = await TestEndpointHandleAsync(new GetMediaFileInfoEndpointRequest(int.MaxValue, type));

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(404);
        response.Response.ShouldNotBeNull().IsSuccess.ShouldBeFalse();
        response.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetMediaInspectionCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(1, PlexMediaType.TvShow)]
    [Arguments(1, PlexMediaType.MusicAlbum)]
    [Arguments(1, PlexMediaType.PhotoImage)]
    [Arguments(0, PlexMediaType.Movie)]
    public async Task ShouldNotDispatch_WhenTheRowIsNotPlayableOrTheIdIsInvalid(int id, PlexMediaType type)
    {
        // Arrange
        var request = new GetMediaFileInfoEndpointRequest(id, type);

        // Act
        var response = await TestEndpointHandleAsync(request);

        // Assert
        response.IsValid.ShouldBeFalse();
        response
            .ValidationResult.ShouldNotBeNull()
            .Errors.Select(x => x.PropertyName)
            .ShouldBe([id == 0 ? nameof(request.PlexMediaId) : nameof(request.Type)]);
        response.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetMediaInspectionCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
