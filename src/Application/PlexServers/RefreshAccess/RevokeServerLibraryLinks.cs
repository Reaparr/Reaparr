namespace Reaparr.Application;

internal static class RevokeServerLibraryLinks
{
    // Use a separate context: transaction retries clear the tracker, while account refresh tracks other accounts.
    internal static async Task<Result<List<PlexLibraryAccessRapport>>> ExecuteAsync(
        IReaparrDbContextFactory factory,
        RefreshPlexServerAccessRapport account,
        IReadOnlyCollection<int>? serverIds,
        CancellationToken ct
    )
    {
        using var db = await factory.CreateAsync();
        return await db.ExecuteTransactionAsync(
            async (context, token) =>
            {
                var links = context.PlexAccountLibraries.Where(x => x.PlexAccountId == account.PlexAccountId);
                if (serverIds is not null)
                    links = links.Where(x => serverIds.Contains(x.PlexServerId));
                var rows = await links
                    .IgnoreQueryFilters()
                    .Select(x => new
                    {
                        x.PlexServerId,
                        x.PlexLibraryId,
                        ServerName = x.PlexServer!.Name,
                        x.PlexServer.MachineIdentifier,
                        LibraryName = x.PlexLibrary!.Title,
                    })
                    .ToListAsync(token);
                var reports = new List<PlexLibraryAccessRapport>(rows.Count);
                var run = Guid.NewGuid();
                var now = DateTime.UtcNow;
                foreach (var row in rows)
                {
                    var deleted = await links
                        .Where(x => x.PlexLibraryId == row.PlexLibraryId && x.PlexServerId == row.PlexServerId)
                        .ExecuteDeleteAsync(token);
                    if (deleted == 0)
                        continue;
                    reports.Add(
                        new PlexLibraryAccessRapport(
                            account.PlexAccountName,
                            row.PlexServerId,
                            row.ServerName
                        ).AddRevoked(row.PlexLibraryId, row.LibraryName)
                    );
                    if (account.ObservedServerIdentifiers is { } observed && !observed.Contains(row.MachineIdentifier))
                        context.PlexLibraryAccessHistoryEvents.Add(
                            new PlexLibraryAccessHistoryEvent
                            {
                                RefreshRunId = run,
                                CreatedAt = now,
                                State = PlexAccessState.Revoked,
                                PlexAccountId = account.PlexAccountId,
                                PlexAccountNameSnapshot = account.PlexAccountName,
                                PlexServerId = row.PlexServerId,
                                PlexServerNameSnapshot = row.ServerName,
                                PlexLibraryId = row.PlexLibraryId,
                                PlexLibraryNameSnapshot = row.LibraryName,
                            }
                        );
                }
                await context.SaveChangesAsync(token);
                return reports;
            },
            ct
        );
    }
}
