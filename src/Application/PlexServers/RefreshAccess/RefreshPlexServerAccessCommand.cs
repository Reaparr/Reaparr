namespace Reaparr.Application;

/// <summary>
/// Retrieve the latest accessible <see cref="PlexServer">PlexServers</see> for this <see cref="PlexAccount"/> from the PlexAPI and stores it in the Database.
/// </summary>
/// <param name="PlexAccountId">The id of the <see cref="PlexAccount"/> to check.</param>
public record RefreshPlexServerAccessCommand(int PlexAccountId) : ICommand<Result<RefreshPlexServerAccessRapport>>
{
    internal PlexAccessReadBudget? ReadBudget { get; init; }
}

public class RefreshPlexServerAccessCommandValidator : AbstractValidator<RefreshPlexServerAccessCommand>
{
    public RefreshPlexServerAccessCommandValidator()
    {
        RuleFor(x => x.PlexAccountId).GreaterThan(0);
    }
}

public class RefreshPlexServerAccessCommandHandler
    : ICommandHandler<RefreshPlexServerAccessCommand, Result<RefreshPlexServerAccessRapport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly INotificationHubService _notificationHubService;

    public RefreshPlexServerAccessCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        INotificationHubService notificationHubService
    )
    {
        _log = log.ForContext<RefreshPlexServerAccessCommandHandler>();
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _notificationHubService = notificationHubService;
    }

    public async Task<Result<RefreshPlexServerAccessRapport>> ExecuteAsync(
        RefreshPlexServerAccessCommand command,
        CancellationToken cancellationToken
    )
    {
        var plexAccountId = command.PlexAccountId;

        var account = await _dbContext
            .PlexAccounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == plexAccountId, cancellationToken);
        if (account is null)
            return ResultExtensions.EntityNotFound(nameof(PlexAccount), plexAccountId);
        var plexAccountName = account.DisplayName;

        _log.Here().Debug("Refreshing Plex servers access for PlexAccount: {PlexAccountName}", plexAccountName);

        var request = new GetAccessiblePlexServersCommand(plexAccountId);
        var result = command.ReadBudget is null
            ? await _commandExecutor.Send(request, cancellationToken)
            : await command.ReadBudget.ReadAsync(ct => _commandExecutor.Send(request, ct), cancellationToken);

        // If the Plex API returns a 401 Unauthorized error, remove the PlexServerAccess and PlexLibraryAccess
        if (result.HasPlex401UnauthorizedError())
        {
            _log.Here()
                .Warning(
                    "Plex API returned 401 Unauthorized for PlexAccount: {PlexAccountDisplayName}",
                    plexAccountName
                );
            _log.Here()
                .Warning(
                    "Removing PlexServerAccess and LibraryAccess for PlexAccount: {PlexAccountDisplayName}",
                    plexAccountName
                );

            _log.Here()
                .Error("{PlexAccountName} token has been invalidated and has lost Plex Server access", plexAccountName);
            return await RemovePlexAccess(account, null);
        }

        if (result.IsCancelledOrFailed)
            return result.ToResult().LogIfFailed();

        var discovery = result.Value;
        if (discovery.Servers.Count == 0 && discovery.ObservedServerIdentifiers is { Count: 0 })
        {
            _log.Here().Warning("No Plex servers found for PlexAccount: {PlexAccountName}", plexAccountName);
            return await RemovePlexAccess(account, discovery.ObservedServerIdentifiers);
        }

        var current = await _dbContext
            .PlexAccounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == plexAccountId, cancellationToken);
        if (current is null || current.GetAuthToken != account.GetAuthToken)
            return StaleDiscovery();

        if (discovery.Servers.Count > 0)
        {
            var serverList = discovery.Servers.Select(x => x.PlexServer).ToList();
            var updateResult = await _commandExecutor.Send(
                new AddOrUpdatePlexServersCommand(
                    serverList,
                    PreserveMissingConnections: discovery.ObservedServerIdentifiers is null
                ),
                cancellationToken
            );
            if (updateResult.IsCancelledOrFailed)
                return updateResult.ToResult().LogIfFailed();
        }

        // Add or update the PlexAccount and PlexServer relationships
        var plexServerAccountAccessRapport = await _commandExecutor.Send(
            new AddOrUpdatePlexAccountServersCommand(
                plexAccountId,
                discovery.Servers.Select(x => x.AccessToken).ToList(),
                discovery.ObservedServerIdentifiers
            )
            {
                ExpectedAccountToken = account.GetAuthToken,
            },
            cancellationToken
        );

        if (plexServerAccountAccessRapport.IsCancelledOrFailed)
            return plexServerAccountAccessRapport.LogIfFailed();

        _log.Here()
            .Information(
                "Successfully refreshed accessible Plex servers for account {PlexAccountDisplayName}",
                plexAccountName
            );

        await _notificationHubService.SendRefreshNotificationAsync([
            RefreshDataType.PlexServer,
            RefreshDataType.PlexServerConnection,
        ]);

        return plexServerAccountAccessRapport;
    }

    internal static Result<RefreshPlexServerAccessRapport> StaleDiscovery() =>
        Result
            .Fail<RefreshPlexServerAccessRapport>(
                new Error("Plex account changed during server discovery. Refresh access again.").WithMetadata(
                    ResultExtensions.StatusCodeName,
                    StatusCodes.Status409Conflict
                )
            )
            .LogIfFailed();

    private async Task<Result<RefreshPlexServerAccessRapport>> RemovePlexAccess(
        PlexAccount account,
        IReadOnlySet<string>? observedServerIdentifiers
    )
    {
        using var db = await _dbContextFactory.CreateAsync();
        var removal = await db.ExecuteTransactionAsync<RefreshPlexServerAccessRapport?>(
            async (context, token) =>
            {
                var current = await context.PlexAccounts.SingleOrDefaultAsync(x => x.Id == account.Id, token);
                if (current is null || current.GetAuthToken != account.GetAuthToken)
                    return null;
                return await RevokeServerLibraryLinks.RemoveAllAsync(
                    context,
                    current,
                    observedServerIdentifiers,
                    token
                );
            },
            CancellationToken.None
        );
        if (removal.IsCancelledOrFailed)
            return removal.LogIfFailed().ToResult();
        if (removal.Value is not { } rapport)
            return StaleDiscovery();
        if (rapport.Access.Count == 0)
            return Result.Ok(rapport);

        var affectedLibraryIds = rapport
            .RevokedLibraryAccess.SelectMany(x => x.Data)
            .Select(x => x.PlexLibraryId)
            .ToList();
        // A token rejection is not evidence of a permission change on Plex.
        if (observedServerIdentifiers is null)
            rapport.RevokedLibraryAccess.Clear();
        if (affectedLibraryIds.Count > 0)
        {
            var remainingEnabledLibraryIds = await db
                .PlexLibraries.WhereCanSync(db)
                .Where(x => affectedLibraryIds.Contains(x.Id))
                .Select(x => x.Id)
                .ToListAsync(CancellationToken.None);

            foreach (var libraryId in affectedLibraryIds.Except(remainingEnabledLibraryIds))
            {
                var cancelResult = await _commandExecutor.Send(
                    new CancelLibrarySyncJobCommand(libraryId),
                    CancellationToken.None
                );
                if (cancelResult.IsCancelledOrFailed)
                    return Result.Ok(rapport).WithErrors(cancelResult.LogIfFailed().Errors);
            }
        }

        var rebuildResult = await _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None);
        rebuildResult.LogIfFailed();

        return Result.Ok(rapport);
    }
}
