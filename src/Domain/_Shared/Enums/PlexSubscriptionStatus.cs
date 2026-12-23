namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlexSubscriptionStatus
{
    [JsonStringEnumMemberName(nameof(Unknown))]
    Unknown = 0,

    [JsonStringEnumMemberName(nameof(None))]
    None = 1,

    [JsonStringEnumMemberName(nameof(PlexPass))]
    PlexPass = 2,

    [JsonStringEnumMemberName(nameof(RemoteWatchPass))]
    RemoteWatchPass = 3,
}
