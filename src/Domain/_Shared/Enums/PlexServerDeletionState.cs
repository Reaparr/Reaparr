namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlexServerDeletionState
{
    Active = 0,
    Pending = 1,
    Deleting = 2,
    Failed = 3,
}
