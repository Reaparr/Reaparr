namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    void TrackRadarrHealthChanged(
        Guid integrationId,
        string displayName,
        TestConnectionStatus previousStatus,
        int? previousHttpStatusCode,
        TestConnectionResult current
    );
}
