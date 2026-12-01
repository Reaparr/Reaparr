namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    Task TrackRadarrHealthChangedAsync(
        Guid integrationId, TestConnectionStatus previousStatus, int? previousHttpStatusCode, TestConnectionResult current
    );
}
