namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public bool TrackPlexAccountCredentialsRejected(int accountId, string accountDisplayName) =>
        TryPublish(
            NotificationEvent.PlexAccountCredentialsRejected,
            new { AccountId = accountId, AccountDisplayName = accountDisplayName }
        );
}
