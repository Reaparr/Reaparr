namespace Reaparr.Application;

public static class WebhookIntegrationDTOMapper
{
    public static WebhookIntegrationDTO ToDTO(this WebhookIntegration source) =>
        new()
        {
            Id = source.Id,
            DisplayName = source.DisplayName,
            Enabled = source.Enabled,
            Url = source.Url,
            HeaderName = source.HeaderName,
            HeaderValue = source.HeaderValue,
            DisabledEvents = source.DisabledEvents.Where(NotificationEventDefinition.ByEvent.ContainsKey).ToList(),
        };
}
