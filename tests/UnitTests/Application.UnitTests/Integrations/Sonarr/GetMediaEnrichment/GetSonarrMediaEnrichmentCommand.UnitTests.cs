namespace Reaparr.Application.UnitTests;

public class GetSonarrMediaEnrichmentCommandUnitTests : BaseCommandUnitTest<GetSonarrMediaEnrichmentCommand>
{
    [Test]
    public async Task ShouldReturnOnlyMatchingSeriesWithFactsAndSafeLink_WhenSonarrReturnsSeries()
    {
        // Arrange
        const string baseUrl = "https://sonarr.example.com/proxy";
        using var handler = new JsonResponseHandler(
            "[{\"tvdbId\":9,\"titleSlug\":\"wrong\"},{\"tvdbId\":88,\"titleSlug\":\"series-title\",\"network\":\"Network\",\"status\":\"ended\",\"runtime\":52,\"ended\":true,\"lastAired\":\"2024-02-03T12:00:00Z\"}]"
        );
        using var client = new HttpClient(handler);
        client.BaseAddress = new Uri(baseUrl + "/");
        var factory = Mock.Mock<ISonarrHttpClientFactory>();
        factory.Setup(x => x.Create(baseUrl, "key")).Returns(Result.Ok(client)).Verifiable(Times.Once());
        var command = new GetSonarrMediaEnrichmentCommand("Shows", baseUrl, "key", 88);

        // Act
        var result = await TestHandlerExecuteAsync<ManagedTitle>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Network.ShouldBe("Network");
        result.Value.Status.ShouldBe("ended");
        result.Value.EpisodeRuntimeMinutes.ShouldBe(52);
        result.Value.EndYear.ShouldBe(2024);
        result.Value.Link.ShouldBe(
            new PlexMediaLinkDTO { Label = "Sonarr (Shows)", Url = baseUrl + "/series/series-title" }
        );
        handler.Requests.ShouldBe([(HttpMethod.Get, "/proxy/api/v3/series?tvdbId=88")]);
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
