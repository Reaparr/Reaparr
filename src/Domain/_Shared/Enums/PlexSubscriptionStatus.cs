namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlexSubscriptionStatus
{
    [JsonStringEnumMemberName(nameof(Unknown))]
    Unknown = 0,

    [JsonStringEnumMemberName(nameof(Inactive))]
    Inactive = 1,

    [JsonStringEnumMemberName(nameof(Active))]
    Active = 2,
}
