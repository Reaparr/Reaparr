using System.Net;
using System.Text;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class ValidatePlexConnectionUrlHandlerUnitTests : BaseUnitTest<ValidatePlexConnectionUrlHandler>
{
    [Test]
    public async Task ShouldReturnServerIdentityAndStayAnonymous_WhenIdentitySucceeds()
    {
        // Arrange
        var attempts = 0;
        using var fixture = SetIdentityResponse(
            (request, _) =>
            {
                attempts++;
                request.Method.ShouldBe(HttpMethod.Get);
                request.RequestUri.ShouldBe(new Uri("https://plex.example.test:32400/identity"));
                request.Headers.Contains("X-Plex-Token").ShouldBeFalse();
                request.RequestUri!.Query.ShouldNotContain("X-Plex-Token");
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"MediaContainer":{"size":0,"claimed":true,"machineIdentifier":"machine-123","version":"1.41.2"}}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new ValidatePlexConnectionUrlCommand("https://plex.example.test:32400"),
            CancellationToken
        );

        // Assert
        attempts.ShouldBe(1);
        result.IsSuccess.ShouldBeTrue();
        result.Value.Claimed.ShouldBeTrue();
        result.Value.MachineIdentifier.ShouldBe("machine-123");
        result.Value.Version.ShouldBe("1.41.2");
    }

    [Test]
    public async Task ShouldFail_WhenMediaContainerIsMissing()
    {
        // Arrange
        using var fixture = SetIdentityResponse(
            (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{}""", Encoding.UTF8, "application/json"),
                    }
                )
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new ValidatePlexConnectionUrlCommand("https://plex.example.test:32400"),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldNotRetryAndPropagateFailure_WhenIdentityReturnsUnauthorized()
    {
        // Arrange
        var attempts = 0;
        using var fixture = SetIdentityResponse(
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.Unauthorized)
                    {
                        Content = new StringContent(
                            """{"errors":[{"code":1001,"message":"Unauthorized","status":401}]}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new ValidatePlexConnectionUrlCommand("https://plex.example.test:32400"),
            CancellationToken
        );

        // Assert
        attempts.ShouldBe(1);
        result.IsFailed.ShouldBeTrue();
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnCancelled_WhenCallerCancelsValidation()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        using var fixture = SetIdentityResponse(CancelOnSend(cts));

        // Act
        var result = await Sut.ExecuteAsync(
            new ValidatePlexConnectionUrlCommand("https://plex.example.test:32400"),
            cts.Token
        );

        // Assert
        result.IsCancelled.ShouldBeTrue();
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> CancelOnSend(
        CancellationTokenSource cts
    ) =>
        async (_, token) =>
        {
            await cts.CancelAsync();
            token.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        };

    private PlexApiHttpClientFixture SetIdentityResponse(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder
    )
    {
        var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(responder);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<PlexApiClientOptions>()))
            .Returns((PlexApiClientOptions options) => factory.CreateClient(options));
        return fixture;
    }
}
