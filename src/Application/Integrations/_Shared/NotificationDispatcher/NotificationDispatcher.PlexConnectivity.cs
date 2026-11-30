namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackPlexConnectivityServerOfflineAsync(int plexServerId, DateTime lastSeenAt) =>
        TrackPlexConnectivityAsync(plexServerId, lastSeenAt);

    public Task<bool> TrackPlexConnectivityServerOnlineAsync(int plexServerId) =>
        TrackPlexConnectivityAsync(plexServerId, null);

    private async Task<bool> TrackPlexConnectivityAsync(int plexServerId, DateTime? lastSeenAt)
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
        return lastSeenAt is { } time
            ? TryPublish(
                NotificationEvent.PlexConnectivityServerOffline,
                new
                {
                    PlexServerId = plexServerId,
                    PlexServerDisplayName = name,
                    LastSeenAt = time,
                }
            )
            : TryPublish(
                NotificationEvent.PlexConnectivityServerOnline,
                new { PlexServerId = plexServerId, PlexServerDisplayName = name }
            );
    }
}
