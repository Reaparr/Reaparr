namespace Reaparr.Application;

public static class AppriseIntegrationDTOMapper
{
    public static AppriseIntegrationDTO ToDTO(this AppriseIntegration source) =>
        new()
        {
            Id = source.Id,
            DisplayName = source.DisplayName,
            Enabled = source.Enabled,
            Url = source.Url,
            HeaderValue = source.HeaderValue,
            HeaderName = source.HeaderName,
            ConfigId = source.ConfigId,
            Tag = source.Tag,
            DisabledEvents = source.DisabledEvents.Where(NotificationEventDefinition.ByEvent.ContainsKey).ToList(),
        };
}
