namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public void TrackPlexServerAccessChanged(
        RefreshPlexServerAccessRapport serverReport,
        PlexLibraryAccessRefreshResponse libraryReport
    )
    {
        var granted = serverReport.Access.FindAll(x => x.State == PlexAccessState.Granted);
        var revoked = serverReport.Access.FindAll(x => x.State == PlexAccessState.Revoked);
        if (granted.Count > 0)
            PublishServerAccess(NotificationEvent.PlexAccessServerGranted, serverReport, libraryReport, granted);
        if (revoked.Count > 0)
            PublishServerAccess(NotificationEvent.PlexAccessServerRevoked, serverReport, libraryReport, revoked);
    }

    private void PublishServerAccess(
        NotificationEvent eventType,
        RefreshPlexServerAccessRapport serverReport,
        PlexLibraryAccessRefreshResponse libraryReport,
        List<RefreshPlexServerAccessRapportRow> rows
    ) =>
        TryPublish(
            eventType,
            new
            {
                serverReport.PlexAccountId,
                serverReport.PlexAccountName,
                Access = rows.Select(row => new
                    {
                        row.PlexServerId,
                        row.PlexServerName,
                        row.State,
                        IsServerOffline = libraryReport.OfflineServers.Contains(row.PlexServerId),
                        LibraryAccess = libraryReport
                            .Reports.Where(x => x.PlexServerId == row.PlexServerId)
                            .SelectMany(x => x.Data)
                            .Select(x => new
                            {
                                x.PlexServerId,
                                x.PlexLibraryId,
                                x.PlexLibraryName,
                                x.State,
                            })
                            .ToArray(),
                    })
                    .ToArray(),
            }
        );

    public async Task TrackPlexLibraryAccessChangedAsync(int accountId, PlexLibraryAccessRefreshResponse libraryReport)
    {
        foreach (var report in libraryReport.Reports)
        foreach (var row in report.Data)
        {
            if (row.State == PlexAccessState.Granted)
                _ = await TrackLibraryAccessAsync(
                    NotificationEvent.PlexAccessLibraryGranted,
                    accountId,
                    row.PlexLibraryId
                );
            else if (row.State == PlexAccessState.Revoked)
                _ = await TrackLibraryAccessAsync(
                    NotificationEvent.PlexAccessLibraryRevoked,
                    accountId,
                    row.PlexLibraryId
                );
        }
    }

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
