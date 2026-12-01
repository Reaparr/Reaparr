namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public async Task TrackRadarrHealthChangedAsync(
        Guid integrationId,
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
            _ = await TrackRadarrAsync(transition, integrationId);
    }

    private async Task<bool> TrackRadarrAsync(NotificationEvent eventType, Guid integrationId)
    {
        var result = await Result.Try(async Task<string?> () =>
        {
            using var db = await _dbContextFactory.CreateAsync();
            return await db
                .RadarrIntegrations.Where(x => x.Id == integrationId)
                .Select(x => x.DisplayName)
                .SingleOrDefaultAsync(CancellationToken.None);
        });
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return false;
        }
        return result.Value is { } name
            && TryPublish(eventType, new { IntegrationId = integrationId, DisplayName = name });
    }
}
