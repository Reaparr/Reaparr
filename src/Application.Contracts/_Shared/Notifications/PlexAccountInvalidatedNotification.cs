namespace Reaparr.Application.Contracts;

public record PlexAccountInvalidatedNotification : IEvent
{
    public PlexAccountInvalidatedNotification(int plexAccountId, string plexAccountDisplayName)
    {
        PlexAccountId = plexAccountId;
        PlexAccountDisplayName = plexAccountDisplayName;
    }

    public int PlexAccountId { get; }
    public string PlexAccountDisplayName { get; }
}
