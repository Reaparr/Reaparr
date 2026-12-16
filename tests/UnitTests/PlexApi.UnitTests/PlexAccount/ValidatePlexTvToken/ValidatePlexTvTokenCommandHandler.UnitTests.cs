using System.Net;
using System.Text;
using Moq.Protected;
using Reaparr.Application;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class ValidatePlexTvTokenCommandHandlerUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldReturnCancelledWithoutCreatingHttpClient_WhenAlreadyCancelled()
    {
        var http = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var factory = new PlexApiClientFactory(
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
    [Arguments(HttpStatusCode.OK, "", true)]
    [Arguments(HttpStatusCode.OK, "{", false)]
    [Arguments(HttpStatusCode.OK, "null", true)]
    [Arguments(
        HttpStatusCode.OK,
        """{"uuid":"plex-account","username":"sample-user","title":"Sample account","friendlyName":"Sample account","email":"user@example.com","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":true}""",
        false
    )]
    [Arguments(HttpStatusCode.Unauthorized, "{", false)]
    [Arguments(HttpStatusCode.Unauthorized, """{"errors":[null]}""", false)]
    public async Task ShouldPreserveFailureClassification_WhenBodyCannotBeRead(
        HttpStatusCode status,
        string body,
        bool expectBadGateway
    )
    {
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(status, body);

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
        {
            result.HasStatusCode(502).ShouldBe(expectBadGateway);
        }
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
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"id":42,"uuid":"plex-account","username":"sample-user","title":"Sample account","friendlyName":"Sample account","email":"user@example.com","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":true}""",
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
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Inactive);
        result.Value.HasPlexPass.ShouldBeFalse();
        result.Value.HasRemoteWatchPass.ShouldBeFalse();
        result.Value.SubscriptionDescription.ShouldBeNull();
        result.Value.SubscriptionPlan.ShouldBeNull();
        result.Value.SubscribedAt.ShouldBeNull();
        transport.Verify();
        Mock.Mock<IHttpClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldMapPlexPassSubscription_WhenPlexReturnsActiveSubscription()
    {
        // Arrange
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(
            HttpStatusCode.OK,
            """{"id":42,"uuid":"plex-account","username":"sample-user","title":"Sample account","friendlyName":"Sample account","email":"user@example.com","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,"subscription":{"active":true,"status":"Active","plan":"yearly","subscribedAt":"2024-07-01T08:00:00Z","features":["hardware_transcoding"]},"subscriptionDescription":"Plex Pass","subscriptions":[],"entitlements":[]}"""
        );

        // Act
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Active);
        result.Value.HasPlexPass.ShouldBeTrue();
        result.Value.HasRemoteWatchPass.ShouldBeFalse();
        result.Value.SubscriptionDescription.ShouldBe("Plex Pass");
        result.Value.SubscriptionPlan.ShouldBe("yearly");
        result.Value.SubscribedAt.ShouldBe(new DateTime(2024, 7, 1, 8, 0, 0, DateTimeKind.Utc));
    }

    [Test]
    public async Task ShouldMapRemoteWatchPass_WhenPlexReturnsRemoteWatchEntitlementOnly()
    {
        // Arrange
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(
            HttpStatusCode.OK,
            """{"id":42,"uuid":"plex-account","username":"sample-user","title":"Sample account","friendlyName":"Sample account","email":"user@example.com","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,"subscription":{"active":false,"status":"Inactive"},"subscriptions":[],"entitlements":["remote-watch-pass"]}"""
        );

        // Act
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Active);
        result.Value.HasPlexPass.ShouldBeFalse();
        result.Value.HasRemoteWatchPass.ShouldBeTrue();
        result.Value.SubscriptionDescription.ShouldBeNull();
        result.Value.SubscriptionPlan.ShouldBeNull();
        result.Value.SubscribedAt.ShouldBeNull();
    }
}
