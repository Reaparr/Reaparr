using System.Net;
using System.Text;
using Moq.Protected;
using Reaparr.Application;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class PlexSignInCommandHandlerUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldReturnTokenAndCommandUsername_WhenPlexCreatesSession()
    {
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(
            HttpStatusCode.Created,
            """{"id":42,"uuid":"user-42","username":"sample-user","title":"Sample","friendlyName":"Sample","email":"user@example.test","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,"pastSubscriptions":[],"trials":[]}"""
        );
        var command = new PlexSignInCommand
        {
            ClientId = "sample-client",
            Username = "login@example.test",
            Password = "fixture",
            VerificationCode = "",
        };

        var result = await new PlexSignInCommandHandler(Log, factory).ExecuteAsync(command, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Username.ShouldBe(command.Username);
        result.Value.ClientId.ShouldBe(command.ClientId);
        result.Value.Password.ShouldBe(command.Password);
        result.Value.AuthenticationToken.ShouldBe("returned-token");
        result.Value.Is2Fa.ShouldBeFalse();
    }

    [Test]
    [Arguments("null", true)]
    [Arguments(
        """{"uuid":"user-42","username":"sample-user","title":"Sample","friendlyName":"Sample","email":"user@example.test","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,"pastSubscriptions":[],"trials":[]}""",
        false
    )]
    public async Task ShouldFail_WhenCreatedResponseHasNullOrMissingAccountId(string body, bool expectBadGateway)
    {
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(HttpStatusCode.Created, body);
        var command = new PlexSignInCommand
        {
            ClientId = "sample-client",
            Username = "login@example.test",
            Password = "fixture",
            VerificationCode = "",
        };

        var result = await new PlexSignInCommandHandler(Log, factory).ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(502).ShouldBe(expectBadGateway);
    }

    [Test]
    public async Task ShouldPreserveVerificationChallenge_WhenSigningInWithoutAnAccountToken()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var cancellationToken = cancellation.Token;
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .Returns(
                async (HttpRequestMessage request, CancellationToken token) =>
                {
                    request.Method.ShouldBe(HttpMethod.Post);
                    request.RequestUri.ShouldBe(new Uri("https://plex.tv/api/v2/users/signin"));
                    request.Headers.Contains("X-Plex-Token").ShouldBeFalse();
                    request.Headers.GetValues("X-Plex-Client-Identifier").Single().ShouldBe("client-id");
                    var content = request.Content!;
                    content.Headers.ContentType!.MediaType.ShouldBe("application/x-www-form-urlencoded");
                    var form = System.Web.HttpUtility.ParseQueryString(await content.ReadAsStringAsync(token));
                    form["login"].ShouldBe("user@example.com");
                    form["password"].ShouldBe("test+password&value");
                    form["rememberMe"].ShouldBe("false");
                    form["verificationCode"].ShouldBe("123456");
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                    {
                        Content = new StringContent(
                            """{"errors":[{"code":1029,"status":401,"message":"Verification required"}]}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    };
                }
            )
            .Verifiable(Times.Once());
        using var fixture = new PlexApiHttpClientFixture(Log);
        var httpClient = fixture.Create(transport.Object);
        Mock.Mock<IHttpClientFactory>()
            .Setup(x => x.CreateClient(HttpClientModule.DefaultClientName))
            .Returns(httpClient)
            .Verifiable(Times.Once());
        var factory = new PlexApiClientFactory(
            Moq.Mock.Of<Reaparr.Data.Contracts.IReaparrDbContextFactory>(),
            Mock.Mock<IHttpClientFactory>().Object
        );

        // Act
        var result = await new PlexSignInCommandHandler(Log, factory).ExecuteAsync(
            new PlexSignInCommand
            {
                ClientId = "client-id",
                Username = "user@example.com",
                Password = "test+password&value",
                VerificationCode = "123456",
            },
            cancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(3);
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
        result.HasPlexErrorEnterVerificationCode().ShouldBeTrue();
        transport.Verify();
        Mock.Mock<IHttpClientFactory>().Verify();
    }
}
