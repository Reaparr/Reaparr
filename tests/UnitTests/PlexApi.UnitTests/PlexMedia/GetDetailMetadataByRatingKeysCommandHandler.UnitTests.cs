using System.Net;
using System.Text;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetDetailMetadataByRatingKeysCommandHandlerUnitTests
    : BaseUnitTest<GetDetailMetadataByRatingKeysCommandHandler>
{
    [Test]
    public async Task ShouldRequestAllRatingKeysAndMapDetailedMetadata_WhenPlexReturnsItems()
    {
        // Arrange
        var requests = new List<HttpRequestMessage>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                requests.Add(request);
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"MediaContainer":{"Metadata":[{"title":"Bad Gateway","type":"movie","ratingKey":"123","key":"/library/metadata/123","summary":"A Bad Gateway plot","year":2024,"Media":[{"id":10,"duration":5400000,"Part":[{"id":11,"key":"/library/parts/11/file.mkv","file":"/media/movie.mkv","size":1200,"Stream":[{"id":12,"streamType":1,"codec":"h264","language":"English","bitrateMode":"cbr"},{"id":13,"streamType":4,"codec":"lrc","bitrateMode":"vbr"}]}]}]}]}}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClientAsync(7, 30, 3, It.IsAny<Action<HttpRequestRetryProgress>?>(), CancellationToken))
            .ReturnsAsync(
                Result.Ok(
                    factory.CreateClient(
                        "FAKE_AUTH_TOKEN",
                        new PlexApiClientOptions
                        {
                            ConnectionUrl = "http://plex.test",
                            Timeout = 30,
                            ClientId = "test-client-id",
                        }
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(
            new GetDetailMetadataByRatingKeysCommand(7, ["123", "456"]),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result
            .Value.Select(x => (x.RatingKey, x.Type, x.Title, x.Summary, x.Year))
            .ShouldBe([(123, PlexMediaType.Movie, "Bad Gateway", "A Bad Gateway plot", 2024)]);
        result
            .Value.Single()
            .Media.Single()
            .Parts.Single()
            .Stream.Select(x => (x.Id, x.StreamType, x.Codec, x.Language, x.BitrateMode))
            .ShouldBe([(12, StreamType.Video, "h264", "English", "cbr"), (13, StreamType.Lyrics, "lrc", "", "vbr")]);
        requests.Count.ShouldBe(1);
        var request = requests.Single();
        request.Method.ShouldBe(HttpMethod.Get);
        Uri.UnescapeDataString(request.RequestUri!.AbsolutePath).ShouldBe("/library/metadata/123,456");
        request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("FAKE_AUTH_TOKEN");
        request.Headers.GetValues("X-Plex-Client-Identifier").Single().ShouldBe("test-client-id");
        request.RequestUri.Query.ShouldContain("includeGuids=true");
        request.RequestUri.Query.ShouldContain("includeChapters=true");
        request.RequestUri.Query.ShouldContain("includeMarkers=true");
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldUseLibraryGrantAndLeanQuery_WhenMusicLibraryIsSpecified()
    {
        // Arrange
        var requests = new List<HttpRequestMessage>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                requests.Add(request);
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"MediaContainer":{"Metadata":[{"title":"Track","type":"track","ratingKey":"123","key":"/library/metadata/123","Media":[{"id":10,"Part":[{"id":11,"key":"/library/parts/11/file.flac","file":"/music/track.flac","Stream":[{"id":12,"streamType":2,"codec":"flac","bitrateMode":"vbr","channels":2,"samplingRate":44100}]}]}]}]}}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    7,
                    It.Is<PlexApiClientOptions>(options =>
                        options.PlexLibraryId == 19 && options.Timeout == 30 && options.RetryCount == 3
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (int _, PlexApiClientOptions options, CancellationToken _) =>
                    Result.Ok(
                        factory.CreateClient(
                            "LIBRARY_TOKEN",
                            options with
                            {
                                ConnectionUrl = "http://plex.test",
                                ClientId = "library-client",
                            }
                        )
                    )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(
            new GetDetailMetadataByRatingKeysCommand(7, ["123"]) { MusicSyncLibraryId = 19 },
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var stream = result.Value.Single().Media.Single().Parts.Single().Stream.Single();
        (stream.StreamType, stream.Codec, stream.BitrateMode, stream.Channels, stream.SamplingRate).ShouldBe(
            (StreamType.Audio, "flac", "vbr", 2, 44100)
        );
        requests.Count.ShouldBe(1);
        var request = requests.Single();
        request.Method.ShouldBe(HttpMethod.Get);
        Uri.UnescapeDataString(request.RequestUri!.AbsolutePath).ShouldBe("/library/metadata/123");
        request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("LIBRARY_TOKEN");
        request.Headers.GetValues("X-Plex-Client-Identifier").Single().ShouldBe("library-client");
        var query = request.ParseQueryToDictionary();
        query["skipRefresh"].ShouldBe("1");
        query["excludeElements"]
            .ShouldBe("Role,Director,Writer,Producer,Genre,Country,Collection,Guid,Rating,Image,Sort,Filter");
        query.Keys.ShouldNotContain("includeMarkers");
        query.Keys.ShouldNotContain("includeGuids");
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }
}
