using Reaparr.AppHost;

namespace Reaparr.IntegrationTests;

public class CorsPipelineIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(null, false)]
    [Arguments("null", false)]
    [Arguments("not-an-origin", false)]
    [Arguments("http://localhost:invalid", false)]
    [Arguments("https://localhost.example", false)]
    [Arguments("http://localhost:3000", true)]
    public async Task ShouldApplyLocalhostPolicy_WhenProcessingApiRequest(string? origin, bool allowed)
    {
        // Arrange
        using var container = await CreateContainer(17022);
        using var client = container.GetApiClient();
        await client.SignIn();
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiRoutes.SettingsController + "/");
        if (origin is not null)
            request.Headers.Add("Origin", origin);

        // Act
        using var response = await client.SendAsync(request, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains(ReaparrHeaders.Version).ShouldBeTrue();
        response.Headers.Contains(ReaparrHeaders.Platform).ShouldBeTrue();
        if (!allowed)
        {
            response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
            response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
            response.Headers.Contains("Access-Control-Expose-Headers").ShouldBeFalse();
            return;
        }

        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(origin);
        response.Headers.GetValues("Access-Control-Allow-Credentials").Single().ShouldBe("true");
        response
            .Headers.GetValues("Access-Control-Expose-Headers")
            .Single()
            .Split(',', StringSplitOptions.TrimEntries)
            .ShouldBe([ReaparrHeaders.Version, ReaparrHeaders.Platform]);
    }

    [Test]
    [Arguments("null", false)]
    [Arguments("not-an-origin", false)]
    [Arguments("https://example.org", false)]
    [Arguments("https://localhost:8443", true)]
    public async Task ShouldApplyLocalhostPolicy_WhenProcessingPreflight(string origin, bool allowed)
    {
        // Arrange
        using var container = await CreateContainer(17023);
        using var client = container.GetApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, ApiRoutes.SettingsController + "/");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        // Act
        using var response = await client.SendAsync(request, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        if (!allowed)
        {
            response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
            response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
            response.Headers.Contains("Access-Control-Allow-Methods").ShouldBeFalse();
            response.Headers.Contains("Access-Control-Allow-Headers").ShouldBeFalse();
            return;
        }

        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(origin);
        response.Headers.GetValues("Access-Control-Allow-Credentials").Single().ShouldBe("true");
        response.Headers.GetValues("Access-Control-Allow-Methods").Single().ShouldBe("GET");
        response.Headers.GetValues("Access-Control-Allow-Headers").Single().ShouldBe("authorization");
    }
}
