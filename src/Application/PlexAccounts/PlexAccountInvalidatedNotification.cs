namespace Reaparr.Application;

public class PlexAccountInvalidatedHandler : IEventHandler<PlexAccountInvalidatedNotification>
{
    private readonly INotificationIntegration _notifications;

    public PlexAccountInvalidatedHandler(INotificationIntegration notifications)
    {
        _notifications = notifications;
    }

    public Task HandleAsync(PlexAccountInvalidatedNotification notification, CancellationToken cancellationToken)
    {
        _notifications.TrackPlexAccountCredentialsRejected(
            notification.PlexAccountId,
            notification.PlexAccountDisplayName
        );
        return Task.CompletedTask;
    }
}
