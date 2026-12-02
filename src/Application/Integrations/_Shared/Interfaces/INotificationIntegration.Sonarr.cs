namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    void TrackSonarrHealthChanged(
        Guid integrationId,
        string displayName,
        TestConnectionStatus previousStatus,
        int? previousHttpStatusCode,
        TestConnectionResult current
    );
}
