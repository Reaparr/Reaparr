namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackPlexAccountCredentialsRejected(int accountId, string accountDisplayName);
}
