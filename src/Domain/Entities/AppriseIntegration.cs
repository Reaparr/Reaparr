namespace Reaparr.Domain;

public class AppriseIntegration : BaseEntityGuid
{
    public required string DisplayName { get; set; }
    public bool Enabled { get; set; }
    public required string Url { get; set; }
    public string? HeaderValue { get; set; }
    public string? HeaderName { get; set; }

    public List<NotificationEvent> DisabledEvents { get; set; } = [];
    public required string ConfigId { get; set; }
    public string? Tag { get; set; }
}
