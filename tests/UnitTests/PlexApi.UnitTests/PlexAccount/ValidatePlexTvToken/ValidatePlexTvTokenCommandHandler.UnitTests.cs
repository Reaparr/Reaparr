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
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.None);
        transport.Verify();
        Mock.Mock<IHttpClientFactory>().Verify();
    }

    private static string AccountWithProfile(string preference) => $$"""
        {"id":42,"uuid":"plex-account","username":"sample-user","title":"Sample account","friendlyName":"Sample account",
         "email":"user@example.com","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,
         "profile":{"autoSelectSubtitle":1,"defaultSubtitleAccessibility":0,"defaultSubtitleForced":0,"mediaReviewsVisibility":1,
                    "watchedIndicator":1,"autoSelectAudio":true,"defaultAudioLanguage":null,"defaultSubtitleLanguage":null,
                    "defaultAudioLanguages":null,"defaultSubtitleLanguages":null{{preference}}},"entitlements":["plex-pass"]}
        """;

    [Test]
    [Arguments(",\"mediaReviewsLanguages\":\"en\"", "en")]
    [Arguments(",\"mediaReviewsLanguages\":[\"en\",\"nl\"]", "en,nl")]
    [Arguments(",\"mediaReviewsLanguages\":null", null)]
    [Arguments("", null)]
    public async Task ShouldPreserveReviewLanguages_WhenReadingAccountProfile(string preference, string? expected)
    {
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(HttpStatusCode.OK, AccountWithProfile(preference));
        using var client = factory.CreateTvClient("auth-token");

        var result = await client
            .PlexTvV2Authentication.GetTokenDetailsAsync(cancellationToken: CancellationToken)
            .ToResponse();

        result.IsSuccess.ShouldBeTrue(result.ToString());
        var profile = result.Value.Profile.ShouldNotBeNull();
        var options = new System.Text.Json.JsonSerializerOptions
        {
            Converters = { new OpenPlexApi.Model.UserProfileJsonConverter() },
        };
        var serialized = System.Text.Json.JsonSerializer.SerializeToElement(profile, options);
        serialized.TryGetProperty("mediaReviewsLanguages", out _).ShouldBe(preference.Length > 0);
        if (expected is null)
            profile.MediaReviewsLanguages.ShouldBeNull();
        else
            profile.MediaReviewsLanguages.ShouldBe(expected.Split(','));
    }

    [Test]
    [Arguments(",\"mediaReviewsLanguages\":\"en\"", true)]
    [Arguments(",\"mediaReviewsLanguages\":{}", false)]
    public async Task ShouldValidateOnlySupportedProfileShapes_WhenReadingTokenDetails(string preference, bool valid)
    {
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(HttpStatusCode.OK, AccountWithProfile(preference));

        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        if (!valid)
        {
            result.IsFailed.ShouldBeTrue();
            result.HasPlex401UnauthorizedError().ShouldBeFalse();
            return;
        }

        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Value.PlexId.ShouldBe(42);
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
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
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
    }

    [Test]
    [Arguments("""["remote-watch-pass", "plex-pass"]""", PlexSubscriptionStatus.PlexPass)]
    [Arguments("""["plex-pass", "remote-watch-pass"]""", PlexSubscriptionStatus.PlexPass)]
    [Arguments("""["remote-watch-pass"]""", PlexSubscriptionStatus.RemoteWatchPass)]
    [Arguments("[]", PlexSubscriptionStatus.None)]
    public async Task ShouldSelectHighestPass_WhenPlexReturnsEntitlements(
        string entitlements,
        PlexSubscriptionStatus expected
    )
    {
        // Arrange
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(
            HttpStatusCode.OK,
            $$"""{"id":42,"uuid":"plex-account","username":"sample-user","title":"Sample account","friendlyName":"Sample account","email":"user@example.com","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,"subscription":{"active":false,"status":"Inactive","plan":"plex-pass"},"subscriptions":[],"entitlements":{{entitlements}}}"""
        );

        // Act
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.SubscriptionStatus.ShouldBe(expected);
    }
}
