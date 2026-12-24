namespace Reaparr.Application;

/// <summary>
/// Validates enabled Plex accounts and refreshes their accessible Plex servers and libraries.
/// Pass a Plex account id to refresh only that account, or zero to refresh all enabled accounts.
/// </summary>
public record RefreshPlexAccountAccessCommand(int PlexAccountId = 0, TelemetryTrigger Trigger = TelemetryTrigger.Manual)
    : ICommand<Result<List<RefreshPlexAccountAccessRapportDTO>>>
{
    internal long? BatchStartedAt { get; init; }

    // Leave time for reconciliation and the response before the gateway closes the request at 30 seconds.
    internal static readonly TimeSpan BatchBudget = TimeSpan.FromSeconds(24);

    internal static Result BatchExpired() =>
        ResultExtensions.Create503ServiceUnavailableResult(
            "The account refresh deadline was reached. Retry the refresh."
        );
}

// Only the outbound reads consume the per-account allowance. Local work still counts against the batch.
internal sealed class PlexAccessReadBudget(TimeProvider clock, long batchStartedAt)
{
    private TimeSpan _remaining = TimeSpan.FromSeconds(8);

    public TimeSpan BatchRemaining =>
        RefreshPlexAccountAccessCommand.BatchBudget - clock.GetElapsedTime(batchStartedAt);
    public TimeSpan Remaining
    {
        get
        {
            var batch = BatchRemaining;
            return batch < _remaining ? batch : _remaining;
        }
    }

    public Result Expired() =>
        BatchRemaining <= TimeSpan.Zero
            ? RefreshPlexAccountAccessCommand.BatchExpired()
            : ResultExtensions.Create503ServiceUnavailableResult(
                "Plex did not respond in time. Retry the account refresh."
            );

    public async Task<Result<T>> ReadAsync<T>(Func<CancellationToken, Task<Result<T>>> read, CancellationToken caller)
    {
        var remaining = Remaining;
        if (caller.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(RefreshPlexAccountAccessCommand));
        if (remaining <= TimeSpan.Zero)
            return Expired().ToResult<T>();

        var start = clock.GetTimestamp();
        using var timeout = new CancellationTokenSource(remaining, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller, timeout.Token);
        var result = await read(linked.Token);
        _remaining -= clock.GetElapsedTime(start);
        return result.IsCancelled && timeout.IsCancellationRequested && !caller.IsCancellationRequested
            ? Expired().ToResult<T>()
            : result;
    }
}

public class RefreshPlexAccountAccessCommandValidator : AbstractValidator<RefreshPlexAccountAccessCommand>
{
    public RefreshPlexAccountAccessCommandValidator()
    {
        RuleFor(x => x.PlexAccountId).GreaterThanOrEqualTo(0);
    }
}

public class RefreshPlexAccountAccessCommandHandler
    : ICommandHandler<RefreshPlexAccountAccessCommand, Result<List<RefreshPlexAccountAccessRapportDTO>>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ICommandExecutor _commandExecutor;
    private readonly INotificationHubService _notificationHubService;
    private readonly ITelemetry _telemetry;
    private readonly INotificationIntegration _notifications;
    private readonly IEventPublisher _eventPublisher;
    private readonly TimeProvider _clock;

    public RefreshPlexAccountAccessCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        INotificationHubService notificationHubService,
        ITelemetry telemetry,
        INotificationIntegration notifications,
        IEventPublisher eventPublisher,
        TimeProvider clock
    )
    {
        _log = log.ForContext<RefreshPlexAccountAccessCommandHandler>();
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _notificationHubService = notificationHubService;
        _telemetry = telemetry;
        _notifications = notifications;
        _eventPublisher = eventPublisher;
        _clock = clock;
    }

    public async Task<Result<List<RefreshPlexAccountAccessRapportDTO>>> ExecuteAsync(
        RefreshPlexAccountAccessCommand command,
        CancellationToken cancellationToken
    )
    {
        var manual = command.Trigger == TelemetryTrigger.Manual;
        var startedAt = command.BatchStartedAt ?? (manual ? _clock.GetTimestamp() : 0);
        var plexAccountsQuery = _dbContext.PlexAccounts.AsNoTracking();
        plexAccountsQuery =
            command.PlexAccountId > 0
                ? plexAccountsQuery.Where(x => x.Id == command.PlexAccountId)
                : plexAccountsQuery.Where(x => x.IsEnabled);

        var plexAccounts = await plexAccountsQuery.OrderBy(x => x.Id).ToListAsync(cancellationToken);
        if (!plexAccounts.Any())
        {
            _log.Here().Warning("No enabled Plex accounts found to refresh Plex access");
            return Result.Ok(new List<RefreshPlexAccountAccessRapportDTO>());
        }

        var rapports = new List<RefreshPlexAccountAccessRapportDTO>();
        HashSet<int> pendingInspections = [];
        var errors = new List<IError>();
        foreach (var plexAccount in plexAccounts)
        {
            if (cancellationToken.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(RefreshPlexAccountAccessCommand));

            var budget = manual ? new PlexAccessReadBudget(_clock, startedAt) : null;
            if (budget is not null && budget.BatchRemaining <= TimeSpan.Zero)
            {
                errors.AddRange(RefreshPlexAccountAccessCommand.BatchExpired().LogIfFailed().Errors);
                break;
            }

            var validation = new ValidatePlexTokenCommand(plexAccount.GetAuthToken);
            var validationResult = budget is null
                ? await _commandExecutor.Send(validation, cancellationToken)
                : await budget.ReadAsync(ct => _commandExecutor.Send(validation, ct), cancellationToken);

            if (validationResult.IsCancelled)
            {
                _telemetry.PlexAccessRefreshValidationFinished(plexAccount.Id, command.Trigger, validationResult);
                return validationResult.ToResult();
            }

            var rejected = validationResult.HasPlex401UnauthorizedError();
            if (validationResult.IsFailed && !rejected)
            {
                validationResult.LogIfFailed();
                errors.AddRange(validationResult.Errors);
                _telemetry.PlexAccessRefreshValidationFinished(plexAccount.Id, command.Trigger, validationResult);
                continue;
            }

            async Task<(bool Applied, RevokedAccess? Revoked)> ApplyValidation(
                IReaparrDbContext ctx,
                CancellationToken ct
            )
            {
                var current = await ctx.PlexAccounts.AsTracking().SingleOrDefaultAsync(x => x.Id == plexAccount.Id, ct);
                if (current is null || current.GetAuthToken != plexAccount.GetAuthToken)
                    return (false, null);

                var wasValidated = current.IsValidated;
                current.IsValidated = !rejected;
                current.ValidatedAt = rejected ? null : DateTime.UtcNow;
                current.SubscriptionStatus = rejected
                    ? PlexSubscriptionStatus.Unknown
                    : validationResult.Value.SubscriptionStatus;
                await ctx.SaveChangesAsync(ct);
                return (true, rejected ? await RevokeAllAccess(current, wasValidated, ct) : null);
            }

            var applied = budget is null
                ? await _dbContext.ExecuteTransactionAsync(ApplyValidation, cancellationToken)
                : await _dbContext.ExecuteTransactionAsync(ApplyValidation, budget.BatchRemaining, cancellationToken);
            if (applied.IsCancelledOrFailed)
            {
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, applied);
                if (applied.IsCancelled)
                    return applied.ToResult();
                errors.AddRange(applied.LogIfFailed().Errors);
                continue;
            }
            if (!applied.Value.Applied)
                continue;

            if (applied.Value.Revoked is { } revoked)
            {
                if (revoked.WasValidated)
                    await _eventPublisher.PublishAsync(
                        new PlexAccountInvalidatedNotification(plexAccount.Id, revoked.Server.PlexAccountName),
                        Mode.WaitForAll,
                        cancellationToken
                    );
                _log.Here()
                    .Warning(
                        "Revoked access for Plex account {PlexAccountName} after token rejection",
                        revoked.Server.PlexAccountName
                    );
                var revocationCancelResult = await CancelSyncJobsWithoutEnabledAccess(
                    revoked.LibraryIds,
                    cancellationToken
                );
                if (revocationCancelResult.IsCancelledOrFailed)
                {
                    _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, revocationCancelResult);
                    if (revocationCancelResult.IsCancelled)
                        return revocationCancelResult.ToResult<List<RefreshPlexAccountAccessRapportDTO>>();
                    errors.AddRange(revocationCancelResult.LogIfFailed().Errors);
                    continue;
                }
                var response = ToDTO(revoked.Server, revoked.Library);
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, Result.Ok(response), response);
                _notifications.TrackPlexServerAccessChanged(revoked.Server, revoked.Library);
                rapports.Add(response);
                continue;
            }

            if (budget is not null && budget.Remaining <= TimeSpan.Zero)
            {
                errors.AddRange(budget.Expired().LogIfFailed().Errors);
                continue;
            }
            var serverAccessResult = await _commandExecutor.Send(
                new RefreshPlexServerAccessCommand(plexAccount.Id) { ReadBudget = budget },
                cancellationToken
            );

            if (serverAccessResult.IsCancelled)
            {
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, serverAccessResult);
                return serverAccessResult.ToResult();
            }

            if (serverAccessResult.IsFailed)
            {
                serverAccessResult.LogIfFailed();
                errors.AddRange(serverAccessResult.Errors);
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, serverAccessResult);
                continue;
            }

            var serverAccessRapport = serverAccessResult.Value;
            var lostServers = serverAccessRapport
                .Access.Where(x => x.State == PlexAccessState.Revoked)
                .Select(x => x.PlexServerId)
                .ToArray();
            List<PlexLibraryAccessRapport> removedHere = [];
            if (lostServers.Length > 0)
            {
                var removal = await RevokeServerLibraryLinks.ExecuteAsync(
                    _dbContextFactory,
                    serverAccessRapport,
                    lostServers,
                    cancellationToken
                );
                if (removal.IsCancelledOrFailed)
                {
                    await TrackCommittedServerAccessAsync(serverAccessRapport);
                    return removal.ToResult();
                }
                removedHere = removal.Value;
                serverAccessRapport.RevokedLibraryAccess.AddRange(removedHere);
            }

            var cancelResult = await CancelSyncJobsWithoutEnabledAccess(
                removedHere.SelectMany(x => x.Data).Select(x => x.PlexLibraryId).Distinct().ToList(),
                cancellationToken
            );
            if (cancelResult.IsCancelledOrFailed)
            {
                await TrackCommittedServerAccessAsync(serverAccessRapport);
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, cancelResult);
                return cancelResult.LogIfFailed().ToResult<List<RefreshPlexAccountAccessRapportDTO>>();
            }

            var granted = serverAccessRapport
                .Access.Where(x => x.State == PlexAccessState.Granted)
                .Select(x => x.PlexServerId)
                .ToArray();
            var uncheckedServers = await _dbContext
                .PlexAccountServers.WhereHasSyncToken()
                .Where(x =>
                    x.PlexAccountId == plexAccount.Id
                    && x.PlexServer!.IsEnabled
                    && x.PlexServer.PlexServerConnections.Any(c =>
                        granted.Contains(x.PlexServerId) || c.LatestConnectionStatus == null
                    )
                    && !x.PlexServer.PlexServerConnections.Any(c => c.LatestConnectionStatus!.IsSuccessful)
                )
                .Select(x => x.PlexServerId)
                .ToListAsync(cancellationToken);
            pendingInspections.UnionWith(uncheckedServers);

            var remaining = budget?.Remaining;
            if (remaining <= TimeSpan.Zero)
            {
                await TrackCommittedServerAccessAsync(serverAccessRapport);
                errors.AddRange(budget!.Expired().LogIfFailed().Errors);
                continue;
            }
            using var timeout = remaining.HasValue ? new CancellationTokenSource(remaining.Value, _clock) : null;
            using var linked = timeout is null
                ? null
                : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            var libraryAccessResult = await _commandExecutor.Send(
                new RefreshLibraryAccessCommand(plexAccount.Id)
                {
                    PlexRequestToken = linked?.Token,
                    PendingInspectionIds = pendingInspections.Count == 0 ? null : pendingInspections,
                },
                cancellationToken
            );
            if (libraryAccessResult.IsCancelled)
            {
                await TrackCommittedServerAccessAsync(serverAccessRapport);
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, libraryAccessResult);
                return libraryAccessResult.ToResult();
            }

            if (libraryAccessResult.IsFailed)
            {
                await TrackCommittedServerAccessAsync(serverAccessRapport);
                libraryAccessResult.LogIfFailed();
                errors.AddRange(libraryAccessResult.Errors);
                _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, libraryAccessResult);
                continue;
            }

            var libraryAccessRapport = libraryAccessResult.Value;
            libraryAccessRapport.Reports.AddRange(serverAccessRapport.RevokedLibraryAccess);
            var rapport = ToDTO(serverAccessRapport, libraryAccessRapport);
            _notifications.TrackPlexServerAccessChanged(serverAccessRapport, libraryAccessRapport);
            await _notifications.TrackPlexLibraryAccessChangedAsync(plexAccount.Id, libraryAccessRapport);
            rapports.Add(rapport);
            _telemetry.PlexAccessRefreshFinished(plexAccount.Id, command.Trigger, libraryAccessResult, rapport);
        }

        // The job needs all committed grants, including accounts processed later in this batch.
        if (pendingInspections.Count > 0)
        {
            var inspection = await _commandExecutor.Send(
                new QueueInspectPlexServerJobCommand([.. pendingInspections]),
                cancellationToken
            );
            if (inspection.IsCancelled)
                return inspection.ToResult<List<RefreshPlexAccountAccessRapportDTO>>();
            if (inspection.IsFailed)
                errors.AddRange(inspection.LogIfFailed().Errors);
        }

        await _notificationHubService.SendRefreshNotificationAsync([
            RefreshDataType.PlexAccount,
            RefreshDataType.PlexServer,
            RefreshDataType.PlexServerConnection,
            RefreshDataType.PlexLibrary,
        ]);

        var rebuildResult = await _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(), cancellationToken);
        rebuildResult.LogIfFailed();

        return Result.Ok(rapports).WithErrors(errors);
    }

    private async Task TrackCommittedServerAccessAsync(RefreshPlexServerAccessRapport serverReport)
    {
        if (!serverReport.Access.Any(row => row.State is PlexAccessState.Granted or PlexAccessState.Revoked))
            return;

        var libraryReport = new PlexLibraryAccessRefreshResponse
        {
            Reports = serverReport.RevokedLibraryAccess,
            OfflineServers = [],
        };
        _notifications.TrackPlexServerAccessChanged(serverReport, libraryReport);
        if (libraryReport.Reports.Count > 0)
            await _notifications.TrackPlexLibraryAccessChangedAsync(serverReport.PlexAccountId, libraryReport);
    }

    private sealed record RevokedAccess(
        RefreshPlexServerAccessRapport Server,
        PlexLibraryAccessRefreshResponse Library,
        List<int> LibraryIds,
        bool WasValidated
    );

    private async Task<RevokedAccess> RevokeAllAccess(
        PlexAccount plexAccount,
        bool wasValidated,
        CancellationToken cancellationToken
    )
    {
        var plexServers = await _dbContext
            .PlexAccountServers.Include(x => x.PlexServer)
            .Where(x => x.PlexAccountId == plexAccount.Id)
            .Select(x => new { x.PlexServerId, x.PlexServer!.Name })
            .ToListAsync(cancellationToken);

        var serverAccessRapport = new RefreshPlexServerAccessRapport(plexAccount.Id, plexAccount.DisplayName);
        serverAccessRapport.Access.AddRange(
            plexServers.Select(x => new RefreshPlexServerAccessRapportRow(
                PlexAccessState.Revoked,
                x.PlexServerId,
                x.Name
            ))
        );

        var libraryAccess = await BuildRevokedLibraryAccessResponse(
            plexAccount,
            serverAccessRapport,
            cancellationToken
        );

        await _dbContext.BulkDeleteByIdsAsync(
            libraryAccess.LostServerAccess,
            (db, lostServerIds) =>
                db.PlexAccountLibraries.Where(x =>
                    x.PlexAccountId == plexAccount.Id && lostServerIds.Contains(x.PlexServerId)
                ),
            cancellationToken
        );
        await _dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id)
            .ExecuteDeleteAsync(cancellationToken);
        return new RevokedAccess(
            serverAccessRapport,
            libraryAccess.Response,
            libraryAccess.AffectedLibraryIds,
            wasValidated
        );
    }

    private async Task<Result> CancelSyncJobsWithoutEnabledAccess(
        IReadOnlyCollection<int> affectedLibraryIds,
        CancellationToken cancellationToken
    )
    {
        if (affectedLibraryIds.Count == 0)
            return Result.Ok();

        var remainingEnabledLibraryIds = await _dbContext
            .PlexAccountLibraries.Where(x => affectedLibraryIds.Contains(x.PlexLibraryId) && x.PlexAccount!.IsEnabled)
            .Select(x => x.PlexLibraryId)
            .Distinct()
            .ToListAsync(cancellationToken);

        foreach (var libraryId in affectedLibraryIds.Except(remainingEnabledLibraryIds))
        {
            var cancelResult = await _commandExecutor.Send(
                new CancelLibrarySyncJobCommand(libraryId),
                cancellationToken
            );
            if (cancelResult.IsCancelledOrFailed)
                return cancelResult.LogIfFailed();
        }
        return Result.Ok();
    }

    private async Task<(
        PlexLibraryAccessRefreshResponse Response,
        List<int> AffectedLibraryIds,
        List<int> LostServerAccess
    )> BuildRevokedLibraryAccessResponse(
        PlexAccount plexAccount,
        RefreshPlexServerAccessRapport serverAccessRapport,
        CancellationToken cancellationToken
    )
    {
        var lostServerAccess = serverAccessRapport
            .Access.Where(x => x.State == PlexAccessState.Revoked)
            .Select(x => x.PlexServerId)
            .ToList();

        var lostLibraryAccess = await _dbContext
            .PlexAccountLibraries.IgnoreQueryFilters()
            .Include(x => x.PlexLibrary)
            .Include(x => x.PlexServer)
            .Where(x => x.PlexAccountId == plexAccount.Id && lostServerAccess.Contains(x.PlexServerId))
            .ToListAsync(cancellationToken);

        var response = new PlexLibraryAccessRefreshResponse
        {
            Reports = lostLibraryAccess
                .Select(x =>
                    new PlexLibraryAccessRapport(
                        plexAccount.DisplayName,
                        x.PlexServerId,
                        x.PlexServer!.Name
                    ).AddRevoked(x.PlexLibraryId, x.PlexLibrary!.Name)
                )
                .ToList(),
            OfflineServers = [],
        };

        var affectedLibraryIds = lostLibraryAccess.Select(x => x.PlexLibraryId).Distinct().ToList();
        return (response, affectedLibraryIds, lostServerAccess);
    }

    private static RefreshPlexAccountAccessRapportDTO ToDTO(
        RefreshPlexServerAccessRapport serverAccessRapport,
        PlexLibraryAccessRefreshResponse libraryAccessRapport
    ) =>
        new(serverAccessRapport.PlexAccountId, serverAccessRapport.PlexAccountName)
        {
            Access = serverAccessRapport
                .Access.Select(x => new PlexServerAccessRapportDTO
                {
                    State = x.State,
                    PlexServerId = x.PlexServerId,
                    PlexServerName = x.PlexServerName,
                    IsServerOffline = libraryAccessRapport.OfflineServers.Contains(x.PlexServerId),
                    LibraryRefreshFailed = libraryAccessRapport.FailedServers.Contains(x.PlexServerId),
                    LibraryAccess = libraryAccessRapport
                        .Reports.Where(y => y.PlexServerId == x.PlexServerId)
                        .SelectMany(y => y.Data)
                        .Select(y => new PlexLibraryAccessRapportDTO
                        {
                            PlexLibraryName = y.PlexLibraryName,
                            PlexServerId = y.PlexServerId,
                            State = y.State,
                            PlexLibraryId = y.PlexLibraryId,
                        })
                        .ToList(),
                })
                .ToList(),
        };
}
