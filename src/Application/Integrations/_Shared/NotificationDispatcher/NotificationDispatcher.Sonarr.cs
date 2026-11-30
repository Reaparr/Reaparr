namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackSonarrUnreachableAsync(Guid integrationId) =>
        TrackSonarrAsync(NotificationEvent.SonarrUnreachable, integrationId);

    public Task<bool> TrackSonarrReachableAsync(Guid integrationId) =>
        TrackSonarrAsync(NotificationEvent.SonarrReachable, integrationId);

    public Task<bool> TrackSonarrCredentialsRejectedAsync(Guid integrationId) =>
        TrackSonarrAsync(NotificationEvent.SonarrCredentialsRejected, integrationId);

    public Task<bool> TrackSonarrCredentialsRestoredAsync(Guid integrationId) =>
        TrackSonarrAsync(NotificationEvent.SonarrCredentialsRestored, integrationId);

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
