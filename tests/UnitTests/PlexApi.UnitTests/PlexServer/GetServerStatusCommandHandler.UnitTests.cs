using System.Net;
using System.Text;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetServerStatusCommandHandlerUnitTests : BaseUnitTest<GetServerStatusCommandHandler>
{
    [Test]
    [Arguments(PlexServerDeletionState.Active)]
    [Arguments(PlexServerDeletionState.Pending)]
    [Arguments(PlexServerDeletionState.Deleting)]
    [Arguments(PlexServerDeletionState.Failed)]
    public async Task ShouldReturnNotFoundWithoutContactingPlex_WhenConnectionOrActiveOwnerIsMissing(
        PlexServerDeletionState state
    )
    {
        // Arrange
        await SetupDatabase(9401, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var id = connection.Id;
        if (state == PlexServerDeletionState.Active)
            id++;
        else
            (
                await db.PlexServers.ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.DeletionState, state),
                    CancellationToken
                )
            ).ShouldBe(1);

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand { PlexServerConnectionId = id, ProgressAction = null },
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
        result
            .Errors.Single()
            .Message.ShouldBe($"The entity of type PlexServerConnection with id {id} could not be found");
        result.ValueOrDefault.ShouldBeNull();
        (await db.PlexServerConnections.SingleAsync(CancellationToken)).Id.ShouldBe(connection.Id);
        Mock.Mock<IPlexApiClientFactory>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnOnlineAndStayAnonymous_WhenIdentityReturnsValidJson()
    {
        // Arrange
        await SetupDatabase(9402, config =>
        {
            config.PlexServerCount = 1;
        });
        var connection = await IDbContext
            .PlexServerConnections.Include(x => x.PlexServer)
            .FirstAsync(CancellationToken);
        var machineIdentifier = connection.PlexServer.ShouldNotBeNull().MachineIdentifier;
        var attempts = 0;
        using var fixture = SetIdentityResponse(
            (request, _) =>
            {
                attempts++;
                request.Method.ShouldBe(HttpMethod.Get);
                request.RequestUri!.AbsolutePath.ShouldBe("/identity");
                request.Headers.Contains("X-Plex-Token").ShouldBeFalse();
                request.RequestUri.Query.ShouldNotContain("X-Plex-Token");
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            $$$"""{"MediaContainer":{"size":0,"claimed":true,"machineIdentifier":"{{{machineIdentifier}}}","version":"1.41.0"}}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand
            {
                PlexServerConnectionId = connection.Id,
                ProgressAction = null,
                Timeout = 5,
            },
            CancellationToken
        );

        // Assert
        attempts.ShouldBe(1);
        result.IsSuccess.ShouldBeTrue();
        result.Value.IsSuccessful.ShouldBeTrue();
        result.Value.StatusCode.ShouldBe(200);
        result.Value.StatusMessage.ShouldBe("The Plex server is online!");
        result.Value.PlexServerId.ShouldBe(connection.PlexServerId);
        result.Value.PlexServerConnectionId.ShouldBe(connection.Id);
        result.Value.PlexServerConnection.ShouldNotBeNull().Url.ShouldBe(connection.Url);
    }

    [Test]
    [Arguments("""{"MediaContainer":{"machineIdentifier":"different-server"}}""")]
    [Arguments("""{"MediaContainer":{"machineIdentifier":" "}}""")]
    [Arguments("""{"MediaContainer":{"claimed":true}}""")]
    [Arguments("""{}""")]
    public async Task ShouldReportOffline_WhenIdentityDoesNotIdentifyTheSavedServer(string body)
    {
        // Arrange
        await SetupDatabase(9407, config => config.PlexServerConnectionPerServerCount = 1);
        var connection = await IDbContext.PlexServerConnections.SingleAsync(CancellationToken);
        var attempts = 0;
        using var fixture = SetIdentityResponse(
            (request, _) =>
            {
                attempts++;
                request.Headers.Contains("X-Plex-Token").ShouldBeFalse();
                request.RequestUri!.Query.ShouldNotContain("X-Plex-Token");
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(body, Encoding.UTF8, "application/json"),
                    }
                );
            }
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand { PlexServerConnectionId = connection.Id, ProgressAction = null },
            CancellationToken
        );

        // Assert
        attempts.ShouldBe(1);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.IsSuccessful.ShouldBeFalse();
        result.Value.StatusCode.ShouldBe(502);
        result.Value.StatusMessage.ShouldBe("The connection did not return the expected Plex server identity.");
        result.Value.PlexServerId.ShouldBe(connection.PlexServerId);
        result.Value.PlexServerConnectionId.ShouldBe(connection.Id);
        result.Value.PlexServerConnection.ShouldNotBeNull().Url.ShouldBe(connection.Url);
    }

    [Test]
    public async Task ShouldReportOfflineWithBadGateway_WhenIdentityReturns200WithHtml()
    {
        // Arrange
        await SetupDatabase(9403, config =>
        {
            config.PlexServerCount = 1;
        });
        var connection = await IDbContext.PlexServerConnections.FirstAsync(CancellationToken);
        using var fixture = SetIdentityResponse(
            (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "<html><body>Proxy Error</body></html>",
                            Encoding.UTF8,
                            "text/html"
                        ),
                    }
                )
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand { PlexServerConnectionId = connection.Id, ProgressAction = null },
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.IsSuccessful.ShouldBeFalse();
        result.Value.StatusCode.ShouldBe(502);
        result.Value.PlexServerConnection.ShouldNotBeNull().Url.ShouldBe(connection.Url);
        result.Value.StatusMessage.ShouldBe("The Plex server could not be reached, most likely it's offline.");
    }

    [Test]
    public async Task ShouldReport401ExpiredTokenMessage_WhenIdentityReturnsUnauthorized()
    {
        // Arrange
        await SetupDatabase(9404, config =>
        {
            config.PlexServerCount = 1;
        });
        var connection = await IDbContext.PlexServerConnections.FirstAsync(CancellationToken);
        using var fixture = SetIdentityResponse(
            (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.Unauthorized)
                    {
                        Content = new StringContent(
                            """{"errors":[{"code":1001,"message":"Unauthorized","status":401}]}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                )
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand { PlexServerConnectionId = connection.Id, ProgressAction = null },
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.IsSuccessful.ShouldBeFalse();
        result.Value.StatusCode.ShouldBe(401);
        result.Value.StatusMessage.ShouldBe("The Plex token has expired and needs to be refreshed.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRetryOnceAndReportOffline_WhenIdentityRemainsUnavailable(bool timeout)
    {
        // Arrange
        await SetupDatabase(9405, config =>
        {
            config.PlexServerCount = 1;
        });
        var connection = await IDbContext.PlexServerConnections.FirstAsync(CancellationToken);
        var attempts = 0;
        using var fixture = SetIdentityResponse(
            (_, _) =>
            {
                attempts++;
                if (timeout)
                    throw new Polly.Timeout.TimeoutRejectedException("identity probe timed out");
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent("Service Unavailable", Encoding.UTF8, "text/plain"),
                    }
                );
            }
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand { PlexServerConnectionId = connection.Id, ProgressAction = null },
            CancellationToken
        );

        // Assert
        attempts.ShouldBe(2);
        result.IsSuccess.ShouldBeTrue();
        result.Value.IsSuccessful.ShouldBeFalse();
        result.Value.StatusCode.ShouldBe(timeout ? 408 : 503);
        result.Value.StatusMessage.ShouldBe("The Plex server could not be reached, most likely it's offline.");
    }

    [Test]
    public async Task ShouldReturnCancelled_WhenCallerCancelsIdentityCheck()
    {
        // Arrange
        await SetupDatabase(9406, config =>
        {
            config.PlexServerCount = 1;
        });
        var connection = await IDbContext.PlexServerConnections.FirstAsync(CancellationToken);
        using var cts = new CancellationTokenSource();
        using var fixture = SetIdentityResponse(CancelOnSend(cts));

        // Act
        var result = await Sut.ExecuteAsync(
            new GetServerStatusCommand { PlexServerConnectionId = connection.Id, ProgressAction = null },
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
