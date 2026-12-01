namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public async Task TrackSonarrHealthChangedAsync(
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
                NotificationEvent.SonarrUnreachable,
                NotificationEvent.SonarrReachable,
                NotificationEvent.SonarrCredentialsRejected,
                NotificationEvent.SonarrCredentialsRestored
            )
        );
        if (eventType is { } transition)
            _ = await TrackSonarrAsync(transition, integrationId);
    }

    private async Task<bool> TrackSonarrAsync(NotificationEvent eventType, Guid integrationId)
    {
        var result = await Result.Try(async Task<string?> () =>
        {
            using var db = await _dbContextFactory.CreateAsync();
            return await db
                .SonarrIntegrations.Where(x => x.Id == integrationId)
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
