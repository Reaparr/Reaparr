namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task<bool> TrackPlexAccountCredentialsRejectedAsync(int accountId);
    Task<bool> TrackPlexAccountCredentialsRestoredAsync(int accountId);
}
