namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackPlexConnectivityServerOfflineAsync(int plexServerId) =>
        TrackPlexConnectivityAsync(NotificationEvent.PlexConnectivityServerOffline, plexServerId);

    public Task<bool> TrackPlexConnectivityServerOnlineAsync(int plexServerId) =>
        TrackPlexConnectivityAsync(NotificationEvent.PlexConnectivityServerOnline, plexServerId);

    private async Task<bool> TrackPlexConnectivityAsync(NotificationEvent eventType, int plexServerId)
    {
        var result = await Result.Try(async Task<string?> () =>
        {
            using var db = await _dbContextFactory.CreateAsync();
            return await db
                .PlexServers.Where(x => x.Id == plexServerId)
                .Select(x => x.Name)
                .SingleOrDefaultAsync(CancellationToken.None);
        });
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return false;
        }
        if (result.Value is not { } name)
            return false;
        
        return TryPublish(eventType, new { PlexServerId = plexServerId, PlexServerDisplayName = name });
    }
}
