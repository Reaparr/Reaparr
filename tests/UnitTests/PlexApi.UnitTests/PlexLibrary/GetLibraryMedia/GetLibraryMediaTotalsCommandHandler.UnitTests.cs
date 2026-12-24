using System.Net;
using LukeHagar.PlexAPI.SDK.Models.Components;
using Moq.Protected;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetLibraryMediaTotalsCommandUnitTests : BaseUnitTest<GetLibraryMediaTotalsCommandHandler>
{
    private void SetupFactory(int serverId, HttpMessageHandler transport)
    {
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    serverId,
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<Action<HttpRequestRetryProgress>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    factory.CreateClient("test-token", new PlexApiClientOptions { ConnectionUrl = "http://plex.test" })
                )
            )
            .Verifiable(Times.Once());
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldPreflightEveryProgressLayerBeforeRetrieval(PlexMediaType libraryType)
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(9205), libraryType).Generate();
        var sectionId = long.Parse(library.Key);
        Dictionary<PlexMediaType, int> expectedTotals = libraryType switch
        {
            PlexMediaType.TvShow => new()
            {
                [PlexMediaType.TvShow] = 24958,
                [PlexMediaType.Season] = 60363,
                [PlexMediaType.Episode] = 817796,
            },
            PlexMediaType.MusicArtist => new()
            {
                [PlexMediaType.MusicArtist] = 208,
                [PlexMediaType.MusicAlbum] = 1088,
                [PlexMediaType.MusicTrack] = 17185,
            },
            PlexMediaType.PhotoAlbum => new() { [PlexMediaType.PhotoAlbum] = 42, [PlexMediaType.PhotoImage] = 2864 },
            _ => new() { [libraryType] = 123 },
        };
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        var requestedTypes = new List<int>();
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    request.RequestUri!.AbsolutePath.ShouldBe($"/library/sections/{sectionId}/all");
                    var query = request.ParseQueryToDictionary();
                    query["X-Plex-Container-Start"].ShouldBe("0");
                    query["X-Plex-Container-Size"].ShouldBe("0");
                    query["sort"].ShouldBe("titleSort:asc");
                    query.ContainsKey("includeMeta").ShouldBeFalse();
                    query.ContainsKey("includeGuids").ShouldBeFalse();
                    query.ContainsKey("includeOptionalElements").ShouldBeFalse();
                    request.Headers.Contains("X-Plex-Pms-Api-Version").ShouldBeFalse();
                    var type = int.Parse(query["type"]);
                    requestedTypes.Add(type);
                    var total = expectedTotals.Single(entry => entry.Key.ToPlexMetadataTypeId() == type).Value;
                    return CreateResponse(total).ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            );
        SetupFactory(library.PlexServerId, transport.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibraryMediaTotalsCommand(library), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(expectedTotals);
        requestedTypes.Order().ShouldBe(expectedTotals.Keys.Select(x => x.ToPlexMetadataTypeId()).Order());
    }

    [Test]
    public async Task ShouldContinueAndReturnRemainingTotals_WhenSingleLayerPreflightFails()
    {
        // Arrange
        await SetupDatabase(9206, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 0;
            config.PlexTvShowLibraryCount = 1;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    var type = int.Parse(request.ParseQueryToDictionary()["type"]);
                    if (type == PlexMediaType.Season.ToPlexMetadataTypeId())
                        return new HttpResponseMessage(HttpStatusCode.InternalServerError);

                    var total = type == PlexMediaType.TvShow.ToPlexMetadataTypeId() ? 12 : 120;
                    return CreateResponse(total).ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library.PlexServerId, transport.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibraryMediaTotalsCommand(library), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(
            new Dictionary<PlexMediaType, int> { [PlexMediaType.TvShow] = 12, [PlexMediaType.Episode] = 120 }
        );
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldReturnCancelledImmediately_WhenLayerPreflightIsCancelled()
    {
        // Arrange
        await SetupDatabase(9207, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 0;
            config.PlexTvShowLibraryCount = 1;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        using var cancellation = new CancellationTokenSource();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .Returns(CancelOnSend(cancellation))
            .Verifiable(Times.Once());
        SetupFactory(library.PlexServerId, transport.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibraryMediaTotalsCommand(library), cancellation.Token);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> CancelOnSend(
        CancellationTokenSource cancellation
    ) =>
        async (_, _) =>
        {
            await cancellation.CancelAsync();
            throw new OperationCanceledException(cancellation.Token);
        };

    private static MediaContainerWithMetadata CreateResponse(long total) =>
        new()
        {
            MediaContainer = new MediaContainerWithMetadataMediaContainer
            {
                TotalSize = total,
                Offset = 0,
                Size = 0,
                Metadata = [],
            },
        };
}
