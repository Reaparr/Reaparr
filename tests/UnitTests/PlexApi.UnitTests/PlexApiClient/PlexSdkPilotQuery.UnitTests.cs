using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Moq.Protected;
using Reaparr.PlexSdkPilot.Api;
using Reaparr.PlexSdkPilot.Client;
using Reaparr.PlexSdkPilot.Extensions;

namespace Reaparr.PlexApi.UnitTests;

public class PlexSdkPilotQueryUnitTests
{
    [Test]
    public async Task ShouldEncodeComparisonOperatorsExactlyOnce()
    {
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        var send = transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            );
        Uri? uri = null;
        send.ReturnsAsync(
            (HttpRequestMessage request, CancellationToken _) =>
            {
                uri = request.RequestUri;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            }
        );
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApi(host =>
            host.AddTokens(new ApiKeyToken("synthetic", ClientUtils.ApiKeyHeader.X_Plex_Token, prefix: string.Empty))
                .AddApiHttpClients(
                    client => client.BaseAddress = new Uri("https://pms.example.test"),
                    builder => builder.ConfigurePrimaryHttpMessageHandler(() => transport.Object)
                )
        );
        await using var provider = services.BuildServiceProvider();
        var api = provider.GetRequiredService<IContentApi>();

        await api.ListContentAsync(7, updatedAt: 100L, updatedAt2: 200L, addedAt: 300L, addedAt2: 400L);

        uri.ShouldNotBeNull();
        uri.GetLeftPart(UriPartial.Path).ShouldBe("https://pms.example.test/library/sections/7/all");
        uri.Query.TrimStart('?')
            .Split('&')
            .Select(value => value.ToUpperInvariant())
            .Order(StringComparer.Ordinal)
            .ShouldBe(new[] { "ADDEDAT%3C%3C=400", "ADDEDAT%3E%3E=300", "UPDATEDAT%3C%3C=200", "UPDATEDAT%3E%3E=100" });
    }
}
