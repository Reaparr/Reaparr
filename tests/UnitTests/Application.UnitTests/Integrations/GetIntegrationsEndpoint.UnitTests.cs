using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class GetIntegrationsEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<GetIntegrationsEndpoint, ResultDTO<List<IntegrationSummary>>>
{
    [Test]
    public async Task ShouldReturnCachedChecksWithoutProbing_WhenListingNotificationIntegrations()
    {
        // Arrange
        await SetupDatabase(68742);
        var db = IDbContext;
        var webhook = new WebhookIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Webhook",
            Enabled = true,
            Url = "https://receiver.test/hook",
            HeaderName = "X-Integration-Secret",
            HeaderValue = "test",
            DisabledEvents = [],
        };
        var apprise = new AppriseIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Alerts",
            Enabled = true,
            Url = "https://receiver.test",
            ConfigId = "alerts",
        };
        db.WebhookNotificationIntegrations.Add(webhook);
        db.AppriseNotificationIntegrations.Add(apprise);
        await db.SaveChangesAsync(CancellationToken);
        var cached = new TestConnectionResult
        {
            Status = TestConnectionStatus.Unknown,
            HttpStatusCode = 405,
            TestedAt = DateTime.UnixEpoch,
        };
        var notifications = new Mock<INotificationIntegration>(MockBehavior.Strict);
        notifications
            .Setup(x =>
                x.GetStartupCheck(It.Is<WebhookIntegration>(w => w.Id == webhook.Id && w.HeaderValue == "test"))
            )
            .Returns(cached);
        notifications
            .Setup(x => x.GetStartupCheck(It.Is<AppriseIntegration>(a => a.Id == apprise.Id && a.ConfigId == "alerts")))
            .Returns((TestConnectionResult?)null);

        // Act
        var result = await TestEndpointHandleAsync(services => services.AddSingleton(notifications.Object));

        // Assert
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.ShouldBeEmpty();
        var items = response.Value.ShouldNotBeNull();
        items.Count.ShouldBe(2);
        items.Single(x => x.Id == webhook.Id).StartupCheck.ShouldBe(cached);
        items.Single(x => x.Id == apprise.Id).StartupCheck.ShouldBeNull();
        notifications.Verify(x => x.CheckDestinationsOnStartupAsync(It.IsAny<CancellationToken>()), Times.Never());
    }
}
