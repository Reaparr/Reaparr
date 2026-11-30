namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackRadarrUnreachableAsync(Guid integrationId) =>
        TrackRadarrAsync(NotificationEvent.RadarrUnreachable, integrationId);

    public Task<bool> TrackRadarrReachableAsync(Guid integrationId) =>
        TrackRadarrAsync(NotificationEvent.RadarrReachable, integrationId);

    public Task<bool> TrackRadarrCredentialsRejectedAsync(Guid integrationId) =>
        TrackRadarrAsync(NotificationEvent.RadarrCredentialsRejected, integrationId);

    public Task<bool> TrackRadarrCredentialsRestoredAsync(Guid integrationId) =>
        TrackRadarrAsync(NotificationEvent.RadarrCredentialsRestored, integrationId);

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
