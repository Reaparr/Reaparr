using System.Net;
using System.Text;
using Moq.Protected;
using Reaparr.Application;
using Reaparr.Application.Contracts;
using Reaparr.FluentResultExtensions;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class ValidatePlexTvTokenCommandHandlerUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldReturnCancelledWithoutCreatingHttpClient_WhenAlreadyCancelled()
    {
        var http = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var factory = new PlexApiClientFactory(
            _ => throw new InvalidOperationException("Legacy client is not used"),
            Moq.Mock.Of<Reaparr.Data.Contracts.IReaparrDbContextFactory>(),
            http.Object
        );
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            new CancellationToken(canceled: true)
        );

        result.IsCancelled.ShouldBeTrue();
        http.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(HttpStatusCode.OK, "")]
    [Arguments(HttpStatusCode.OK, "{")]
    [Arguments(HttpStatusCode.Unauthorized, "{")]
    public async Task ShouldPreserveFailureClassification_WhenBodyCannotBeRead(HttpStatusCode status, string body)
    {
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateAccountFactory(status, body);

        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        result.IsFailed.ShouldBeTrue();
        if (status == HttpStatusCode.Unauthorized)
        {
            result.HasPlex401UnauthorizedError().ShouldBeTrue();
            result.HasPlexErrorEnterVerificationCode().ShouldBeFalse();
        }
        else
            result.HasStatusCode(502).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldValidateAndMapAccount_WhenPlexReturnsTheUser()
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
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    request.Method.ShouldBe(HttpMethod.Get);
                    request.RequestUri.ShouldBe(new Uri("https://plex.tv/api/v2/user"));
                    request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("auth-token");
                    return new HttpResponseMessage(HttpStatusCode.Accepted)
                    {
                        Content = new StringContent(
                            """{"id":42,"uuid":"plex-account","username":"sample-user","title":"Sample account","email":"user@example.com","authToken":"returned-token","twoFactorEnabled":true}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    };
                }
            )
            .Verifiable(Times.Once());
        using var fixture = new PlexApiHttpClientFixture(Log);
        Mock.Mock<IHttpClientFactory>()
            .Setup(x => x.CreateClient(HttpClientModule.DefaultClientName))
            .Returns(() => fixture.Create(transport.Object))
            .Verifiable(Times.Once());
        var factory = new PlexApiClientFactory(
            _ => throw new InvalidOperationException("Legacy client is not used"),
            Moq.Mock.Of<Reaparr.Data.Contracts.IReaparrDbContextFactory>(),
            Mock.Mock<IHttpClientFactory>().Object
        );

        // Act
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            cancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.PlexId.ShouldBe(42);
        result.Value.Uuid.ShouldBe("plex-account");
        result.Value.Username.ShouldBe("sample-user");
        result.Value.Title.ShouldBe("Sample account");
        result.Value.Email.ShouldBe("user@example.com");
        result.Value.AuthenticationToken.ShouldBe("returned-token");
        result.Value.Is2Fa.ShouldBeTrue();
        result.Value.IsValidated.ShouldBeTrue();
        transport.Verify();
        Mock.Mock<IHttpClientFactory>().Verify();
    }
}
