namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task TrackSonarrHealthChangedAsync(
        Guid integrationId, TestConnectionStatus previousStatus, int? previousHttpStatusCode, TestConnectionResult current
    );
}
