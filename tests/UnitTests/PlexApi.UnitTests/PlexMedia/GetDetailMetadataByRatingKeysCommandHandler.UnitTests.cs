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
                            """{"MediaContainer":{"Metadata":[{"title":"Example Movie","type":"movie","ratingKey":"123","key":"/library/metadata/123","summary":"A plot","year":2024,"Media":[{"id":10,"duration":5400000,"Part":[{"id":11,"key":"/library/parts/11/file.mkv","file":"/media/movie.mkv","size":1200,"Stream":[{"id":12,"streamType":1,"codec":"h264","language":"English"}]}]}]}]}}""",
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
                    30,
                    It.IsAny<int>(),
                    It.IsAny<Action<HttpRequestRetryProgress>?>(),
                    CancellationToken
                )
            )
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
            .ShouldBe([(123, PlexMediaType.Movie, "Example Movie", "A plot", 2024)]);
        result
            .Value.Single()
            .Media.Single()
            .Parts.Single()
            .Stream.Select(x => (x.Id, x.Codec, x.Language))
            .ShouldBe([(12, "h264", "English")]);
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
}
