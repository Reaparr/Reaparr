namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public async Task<bool> TrackPlexAccessServerGrantedAsync(int accountId, int plexServerId)
    {
        var item = await LoadAccountServerAsync(accountId, plexServerId);
        return item is { } value
            && TryPublish(
                NotificationEvent.PlexAccessServerGranted,
                new
                {
                    AccountId = value.AccountId,
                    AccountDisplayName = value.AccountDisplayName,
                    PlexServerId = value.PlexServerId,
                    PlexServerDisplayName = value.PlexServerDisplayName,
                }
            );
    }

    public async Task<bool> TrackPlexAccessServerRevokedAsync(
        int accountId,
        int plexServerId,
        IReadOnlyList<(int PlexLibraryId, string PlexLibraryDisplayName, string PlexLibraryType)> lostPlexLibraries
    )
    {
        var item = await LoadAccountServerAsync(accountId, plexServerId);
        return item is { } value
            && TryPublish(
                NotificationEvent.PlexAccessServerRevoked,
                new
                {
                    AccountId = value.AccountId,
                    AccountDisplayName = value.AccountDisplayName,
                    PlexServerId = value.PlexServerId,
                    PlexServerDisplayName = value.PlexServerDisplayName,
                    Reason = "permission_change",
                    LostPlexLibraries = lostPlexLibraries
                        .Select(x => new
                        {
                            x.PlexLibraryId,
                            x.PlexLibraryDisplayName,
                            x.PlexLibraryType,
                        })
                        .ToArray(),
                }
            );
    }

    public Task<bool> TrackPlexAccessLibraryGrantedAsync(int accountId, int plexLibraryId) =>
        TrackLibraryAccessAsync(NotificationEvent.PlexAccessLibraryGranted, accountId, plexLibraryId);

    public Task<bool> TrackPlexAccessLibraryRevokedAsync(int accountId, int plexLibraryId) =>
        TrackLibraryAccessAsync(NotificationEvent.PlexAccessLibraryRevoked, accountId, plexLibraryId);

    private async Task<bool> TrackLibraryAccessAsync(NotificationEvent eventType, int accountId, int plexLibraryId)
    {
        var result = await Result.Try(
            async Task<(
                int AccountId,
                string AccountDisplayName,
                int PlexServerId,
                string PlexServerDisplayName,
                int PlexLibraryId,
                string PlexLibraryDisplayName,
                string PlexLibraryType
            )?> () =>
            {
                using var db = await _dbContextFactory.CreateAsync();
                var account = await db.PlexAccounts.FindAsync([accountId], CancellationToken.None);
                var library = await db
                    .PlexLibraries.IgnoreIsEnabledFilter()
                    .Include(x => x.PlexServer)
                    .SingleOrDefaultAsync(x => x.Id == plexLibraryId, CancellationToken.None);
                if (account is null || library is null)
                    return null;
                return (
                    AccountId: account.Id,
                    AccountDisplayName: account.DisplayName,
                    library.PlexServerId,
                    PlexServerDisplayName: library.PlexServer!.Name,
                    PlexLibraryId: library.Id,
                    PlexLibraryDisplayName: library.Title,
                    PlexLibraryType: library.Type.ToString()
                );
            }
        );
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return false;
        }
        if (result.Value is not { } item)
            return false;
        return TryPublish(
            eventType,
            new
            {
                item.AccountId,
                item.AccountDisplayName,
                item.PlexServerId,
                item.PlexServerDisplayName,
                item.PlexLibraryId,
                item.PlexLibraryDisplayName,
                item.PlexLibraryType,
                Reason = "permission_change",
            }
        );
    }

    private async Task<(
        int AccountId,
        string AccountDisplayName,
        int PlexServerId,
        string PlexServerDisplayName
    )?> LoadAccountServerAsync(int accountId, int plexServerId)
    {
        var result = await Result.Try(
            async Task<(
                int AccountId,
                string AccountDisplayName,
                int PlexServerId,
                string PlexServerDisplayName
            )?> () =>
            {
                using var db = await _dbContextFactory.CreateAsync();
                var account = await db.PlexAccounts.FindAsync([accountId], CancellationToken.None);
                var server = await db
                    .PlexServers.IgnoreIsEnabledFilter()
                    .SingleOrDefaultAsync(x => x.Id == plexServerId, CancellationToken.None);
                return account is null || server is null
                    ? null
                    : (
                        AccountId: account.Id,
                        AccountDisplayName: account.DisplayName,
                        PlexServerId: server.Id,
                        PlexServerDisplayName: server.Name
                    );
            }
        );
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return null;
        }
        return result.Value;
    }
}
