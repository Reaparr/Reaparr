namespace Reaparr.SignalR;

/// <summary>
/// Sends notification-related SignalR messages to the front-end via <see cref="NotificationHub"/>.
/// </summary>
public class NotificationHubService : INotificationHubService
{
    private readonly ILogger _log;
    private readonly IHubContext<NotificationHub, INotificationHubClient> _hub;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationHubService"/> class.
    /// </summary>
    public NotificationHubService(ILogger log, IHubContext<NotificationHub, INotificationHubClient> hub)
    {
        _log = log.ForContext<NotificationHubService>();
        _hub = hub;
    }

    /// <inheritdoc/>
    public async Task SendNotificationAsync(Notification notification)
    {
        var result = await Result.Try(async Task () => await _hub.Clients.All.Notification(notification.ToDTO()));

        if (result.IsFailed)
        {
            result.LogError();
            _log.Here().Error("Failed to send notification");
        }
    }

    /// <inheritdoc/>
    public async Task SendNoAccessiblePlexServersAsync(int plexAccountId)
    {
        var result = await Result.Try(async Task () => await _hub.Clients.All.NoAccessiblePlexServers(plexAccountId));
        result.LogIfFailed();
    }

    /// <inheritdoc/>
    public async Task SendPlexServerDiscoveryFailedAsync(int plexAccountId)
    {
        var result = await Result.Try(async Task () => await _hub.Clients.All.PlexServerDiscoveryFailed(plexAccountId));
        result.LogIfFailed();
    }

    /// <inheritdoc/>
    public async Task SendRefreshNotificationAsync(RefreshDataType dataType)
    {
        var result = await Result.Try(async Task () => await _hub.Clients.All.RefreshNotification(dataType));
        if (result.IsFailed)
        {
            result.LogError();
            _log.Here().Error("Failed to send refresh notification");
        }
    }

    /// <inheritdoc/>
    public async Task SendRefreshNotificationAsync(List<RefreshDataType> dataTypes)
    {
        await Task.WhenAll(dataTypes.Select(SendRefreshNotificationAsync));
    }
}
