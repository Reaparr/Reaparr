namespace Reaparr.Domain;

public sealed class WebhookIntegration : BaseEntityGuid
{
    public required string DisplayName { get; set; }
    public required bool Enabled { get; set; }
    public required string Url { get; set; }
    public required string? HeaderValue { get; set; }
    public required string? HeaderName { get; set; }
    public required List<NotificationEvent> DisabledEvents { get; set; } = [];
}
