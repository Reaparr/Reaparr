namespace Reaparr.Application;

public sealed record WebhookIntegrationDTO
{
    public required Guid Id { get; init; }
    public required string DisplayName { get; init; }
    public required bool Enabled { get; init; }
    public required string Url { get; init; }
    public required string? HeaderName { get; init; }
    public required string? HeaderValue { get; init; }
    public required List<NotificationEvent> DisabledEvents { get; init; }
}
