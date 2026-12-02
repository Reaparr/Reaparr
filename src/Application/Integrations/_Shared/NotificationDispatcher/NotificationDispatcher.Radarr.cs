namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public void TrackRadarrHealthChanged(
        Guid integrationId,
        string displayName,
        TestConnectionStatus previousStatus,
        int? previousHttpStatusCode,
        TestConnectionResult current
    )
    {
        var eventType = GetArrHealthEvent(
            previousStatus,
            previousHttpStatusCode,
            current,
            (
                NotificationEvent.RadarrUnreachable,
                NotificationEvent.RadarrReachable,
                NotificationEvent.RadarrCredentialsRejected,
                NotificationEvent.RadarrCredentialsRestored
            )
        );
        if (eventType is { } transition)
            TryPublish(transition, new { IntegrationId = integrationId, DisplayName = displayName });
    }
}
