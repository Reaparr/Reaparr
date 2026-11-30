namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IntegrationType
{
    [JsonStringEnumMemberName(nameof(Sonarr))]
    Sonarr = 0,

    [JsonStringEnumMemberName(nameof(Radarr))]
    Radarr = 1,

    [JsonStringEnumMemberName(nameof(Apprise))]
    Apprise = 2,

    [JsonStringEnumMemberName(nameof(Webhook))]
    Webhook = 3,
}
