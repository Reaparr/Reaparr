namespace Reaparr.SignalR;

/// <summary>
/// SignalR client contract for notifications and data refresh requests.
/// </summary>
public interface INotificationHubClient
{
    /// <summary>
    ///  Sends a notification to the front-end.
    /// </summary>
    /// <param name="notification"></param>
    Task Notification(NotificationDTO notification);

    /// <summary>Reports that a new account has no accessible servers to inspect.</summary>
    Task NoAccessiblePlexServers(int plexAccountId);

    /// <summary>
    ///  Refreshes the notification.
    /// </summary>
    /// <param name="dataType"></param>
    /// <returns></returns>
    Task RefreshNotification(RefreshDataType dataType);
}
