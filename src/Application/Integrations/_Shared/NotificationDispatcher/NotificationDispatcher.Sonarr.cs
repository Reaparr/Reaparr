namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public void TrackSonarrHealthChanged(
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
                NotificationEvent.SonarrUnreachable,
                NotificationEvent.SonarrReachable,
                NotificationEvent.SonarrCredentialsRejected,
                NotificationEvent.SonarrCredentialsRestored
            )
        );
        if (eventType is { } transition)
            TryPublish(transition, new { IntegrationId = integrationId, DisplayName = displayName });
    }
}
