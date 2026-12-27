namespace Reaparr.Application;

internal static class RevokeServerLibraryLinks
{
    // The caller owns the write transaction, including the check that the credential is still current.
    internal static async Task<RefreshPlexServerAccessRapport> RemoveAllAsync(
        IReaparrDbContext context,
        PlexAccount account,
        IReadOnlySet<string>? observedServerIdentifiers,
        CancellationToken ct
    )
    {
        var report = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName)
        {
            ObservedServerIdentifiers = observedServerIdentifiers,
        };
        var grants = context.PlexAccountServers.IgnoreQueryFilters().Where(x => x.PlexAccountId == account.Id);
        var links = context.PlexAccountLibraries.IgnoreQueryFilters().Where(x => x.PlexAccountId == account.Id);
        // Include disabled servers and library grants left behind by an interrupted server unlink.
        var servers = await context
            .PlexServers.IgnoreQueryFilters()
            .Where(x => grants.Any(g => g.PlexServerId == x.Id) || links.Any(l => l.PlexServerId == x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(ct);
        foreach (var server in servers)
            report.AddRevoked(server.Id, server.Name);
        if (servers.Count > 0)
        {
            report.RevokedLibraryAccess.AddRange(await RemoveLibrariesAsync(context, report, links, ct));
            await grants.ExecuteDeleteAsync(ct);
        }
        return report;
    }

    internal static async Task<Result<List<PlexLibraryAccessRapport>>> ExecuteAsync(
        IReaparrDbContextFactory factory,
        RefreshPlexServerAccessRapport account,
        IReadOnlyCollection<int> serverIds,
        CancellationToken ct
    )
    {
        using var db = await factory.CreateAsync();
        return await db.ExecuteTransactionAsync(
            (context, token) =>
                RemoveLibrariesAsync(
                    context,
                    account,
                    context
                        .PlexAccountLibraries.IgnoreQueryFilters()
                        .Where(x =>
                            x.PlexAccountId == account.PlexAccountId
                            && serverIds.Contains(x.PlexServerId)
                            && !context.PlexAccountServers.Any(g =>
                                g.PlexAccountId == x.PlexAccountId && g.PlexServerId == x.PlexServerId
                            )
                        ),
                    token
                ),
            ct
        );
    }

    internal static async Task<Result> CancelSyncJobsWithoutEnabledAccessAsync(
        IReaparrDbContext db,
        ICommandExecutor executor,
        IReadOnlyCollection<PlexLibraryAccessRapport> revoked,
        CancellationToken cancellationToken,
        int? retryAccountId = null
    )
    {
        if (revoked.Count == 0 && retryAccountId is null)
            return Result.Ok();

        // Identity replacement marks every active admission before removing grants. Never fall back to
        // cancelling by library alone when that admission has since been replaced.
        var pending = retryAccountId is null
            ? null
            : await db
                .LibrarySyncJobQueues.Where(x => x.PendingCancellationAccountId == retryAccountId)
                .Where(x => x.Status == LibrarySyncJobStatus.Queued || x.Status == LibrarySyncJobStatus.Processing)
                .Select(x => new { x.PlexLibraryId, x.CreatedAt })
                .ToDictionaryAsync(x => x.PlexLibraryId, x => x.CreatedAt, cancellationToken);
        var affectedIds = pending?.Keys.ToHashSet()
            ?? revoked.SelectMany(x => x.Data).Select(x => x.PlexLibraryId).ToHashSet();
        if (affectedIds.Count == 0)
            return Result.Ok();
        var resolvedIds = await db
            .PlexLibraries.WhereCanSync(db)
            .Where(x => affectedIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        // The links are already gone. A later refresh won't rediscover these revocations.
        var result = Result.Ok();
        affectedIds.ExceptWith(resolvedIds);
        foreach (var libraryId in affectedIds)
        {
            var cancellation = await executor.Send(
                new CancelLibrarySyncJobCommand(libraryId) { ExpectedCreatedAt = pending?[libraryId] },
                cancellationToken
            );
            if (cancellation.IsCancelledOrFailed)
            {
                result.WithErrors(cancellation.LogIfFailed().Errors);
                if (cancellation.IsCancelled)
                    break;
            }
            else if (pending is not null)
                resolvedIds.Add(libraryId);
        }
        if (pending is not null)
        {
            // Only clear markers on the admissions we actually observed, including those that regained access.
            foreach (var group in resolvedIds.GroupBy(id => pending[id]))
            {
                var ids = group.ToArray();
                await db
                    .LibrarySyncJobQueues.Where(x =>
                        x.PendingCancellationAccountId == retryAccountId
                        && x.CreatedAt == group.Key
                        && ids.Contains(x.PlexLibraryId)
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(x => x.PendingCancellationAccountId, (int?)null),
                        CancellationToken.None
                    );
            }
        }
        return result;
    }

    private static async Task<List<PlexLibraryAccessRapport>> RemoveLibrariesAsync(
        IReaparrDbContext context,
        RefreshPlexServerAccessRapport account,
        IQueryable<PlexAccountLibrary> links,
        CancellationToken token
    )
    {
        var rows = await links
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
        if (rows.Count == 0)
            return reports;
        await links.ExecuteDeleteAsync(token);
        var run = Guid.NewGuid();
        var now = DateTime.UtcNow;
        foreach (var row in rows)
        {
            reports.Add(
                new PlexLibraryAccessRapport(account.PlexAccountName, row.PlexServerId, row.ServerName).AddRevoked(
                    row.PlexLibraryId,
                    row.LibraryName
                )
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
        if (account.ObservedServerIdentifiers is not null)
            await context.SaveChangesAsync(token);
        return reports;
    }
}
