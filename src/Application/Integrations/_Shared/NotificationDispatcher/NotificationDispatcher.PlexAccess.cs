namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public void TrackPlexServerAccessChanged(RefreshPlexAccountAccessRapportDTO report)
    {
        var granted = report.Access.FindAll(x => x.State == PlexAccessState.Granted);
        var revoked = report.Access.FindAll(x => x.State == PlexAccessState.Revoked);
        if (granted.Count > 0)
            TryPublish(NotificationEvent.PlexAccessServerGranted, report with { Access = granted });
        if (revoked.Count > 0)
            TryPublish(NotificationEvent.PlexAccessServerRevoked, report with { Access = revoked });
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
}
