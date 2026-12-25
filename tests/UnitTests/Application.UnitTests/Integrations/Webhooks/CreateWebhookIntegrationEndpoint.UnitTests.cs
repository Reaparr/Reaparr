namespace Reaparr.Application.UnitTests;

public class CreateWebhookIntegrationEndpointUnitTests
    : BaseEndpointUnitTest<
        CreateWebhookIntegrationEndpoint,
        CreateWebhookIntegrationRequest,
        ResultDTO<WebhookIntegrationDTO>
    >
{
    [Test]
    [Arguments(null, null, null, null)]
    [Arguments("", "", null, null)]
    [Arguments("X-Integration-Secret", "", "X-Integration-Secret", null)]
    [Arguments("", "value", null, "value")]
    [Arguments("X-Integration-Secret", "value", "X-Integration-Secret", "value")]
    public async Task ShouldNormalizeEmptyHeaderFields_WhenSavingWebhook(
        string? name,
        string? value,
        string? expectedName,
        string? expectedValue
    )
    {
        // Arrange
        await SetupDatabase(55324);
        var db = IDbContext;
        (await db.WebhookNotificationIntegrations.AnyAsync(CancellationToken)).ShouldBeFalse();
        var request = new CreateWebhookIntegrationRequest
        {
            DisplayName = "Office",
            Url = "https://receiver.test/office",
            Enabled = true,
            HeaderName = name,
            HeaderValue = value,
            DisabledEvents = [NotificationEvent.DownloadPaused],
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status201Created);
        outcome.Endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        var response = outcome.Response.ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count, response.StatusCode).ShouldBe(
            (true, 0, StatusCodes.Status201Created)
        );
        var saved = await db.WebhookNotificationIntegrations.SingleAsync(CancellationToken);
        saved.Id.ShouldNotBe(Guid.Empty);
        (saved.DisplayName, saved.Url, saved.Enabled).ShouldBe((request.DisplayName, request.Url, true));
        (saved.HeaderName, saved.HeaderValue).ShouldBe((expectedName, expectedValue));
        saved.DisabledEvents.ShouldBe([NotificationEvent.DownloadPaused]);
        var created = response.Value.ShouldNotBeNull();
        (created.Id, created.DisplayName, created.Url, created.Enabled).ShouldBe(
            (saved.Id, saved.DisplayName, saved.Url, true)
        );
        (created.HeaderName, created.HeaderValue).ShouldBe((expectedName, expectedValue));
        created.DisabledEvents.ShouldBe([NotificationEvent.DownloadPaused]);
    }
}
