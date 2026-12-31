namespace Reaparr.Application.UnitTests;

public class GetRadarrMediaEnrichmentCommandUnitTests : BaseCommandUnitTest<GetRadarrMediaEnrichmentCommand>
{
    [Test]
    public async Task ShouldReturnOnlyMatchingMovieWithSafeLink_WhenRadarrReturnsMovie()
    {
        // Arrange
        const string baseUrl = "https://radarr.example.com/proxy";
        using var handler = new JsonResponseHandler(
            "[{\"tmdbId\":9,\"titleSlug\":\"wrong\"},{\"tmdbId\":42,\"titleSlug\":\"the-movie\",\"status\":\"released\"}]"
        );
        using var client = new HttpClient(handler);
        client.BaseAddress = new Uri(baseUrl + "/");
        var factory = Mock.Mock<IRadarrHttpClientFactory>();
        factory.Setup(x => x.Create(baseUrl, "key")).Returns(Result.Ok(client)).Verifiable(Times.Once());
        var command = new GetRadarrMediaEnrichmentCommand("Films", baseUrl, "key", 42);

        // Act
        var result = await TestHandlerExecuteAsync<ManagedTitle>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Status.ShouldBeNull();
        result.Value.Link.ShouldBe(
            new PlexMediaLinkDTO { Label = "Radarr (Films)", Url = baseUrl + "/movie/the-movie" }
        );
        handler.Requests.ShouldBe([(HttpMethod.Get, "/proxy/api/v3/movie?tmdbId=42")]);
        factory.Verify();
    }

    private sealed class JsonResponseHandler : HttpMessageHandler
    {
        private readonly string _json;
        public List<(HttpMethod, string)> Requests { get; } = [];

        public JsonResponseHandler(string json) => _json = json;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Requests.Add((request.Method, request.RequestUri!.PathAndQuery));
            return Task.FromResult(
                new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(_json) }
            );
        }
    }
}
