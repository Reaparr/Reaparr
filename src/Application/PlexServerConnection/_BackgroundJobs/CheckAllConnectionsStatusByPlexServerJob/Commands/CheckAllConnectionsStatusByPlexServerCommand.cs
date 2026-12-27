namespace Reaparr.Application;

/// <summary>
/// Checks every <see cref="PlexServerConnection"/> in parallel of a <see cref="PlexServer"/> whether it connects or not
/// and then stores that <see cref="PlexServerStatus"/> in the database.
/// </summary>
/// <param name="PlexServerId">The id of the <see cref="PlexServer" /> to check the connections for.</param>
/// <returns>Returns successful result if any connection connected.</returns>
public record CheckAllConnectionsStatusByPlexServerCommand(int PlexServerId, int Timeout = 10)
    : ICommand<Result<List<PlexServerStatus>>>;

public class CheckAllConnectionsStatusByPlexServerValidator
    : AbstractValidator<CheckAllConnectionsStatusByPlexServerCommand>
{
    public CheckAllConnectionsStatusByPlexServerValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
        RuleFor(x => x.Timeout).GreaterThan(0);
    }
}

public class CheckAllConnectionsStatusByPlexServerHandler
    : ICommandHandler<CheckAllConnectionsStatusByPlexServerCommand, Result<List<PlexServerStatus>>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IEventPublisher _eventPublisher;
    private readonly INotificationHubService _notificationHubService;

    public CheckAllConnectionsStatusByPlexServerHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IEventPublisher eventPublisher,
        INotificationHubService notificationHubService
    )
    {
        _log = log.ForContext<CheckAllConnectionsStatusByPlexServerHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _eventPublisher = eventPublisher;
        _notificationHubService = notificationHubService;
    }

    public async Task<Result<List<PlexServerStatus>>> ExecuteAsync(
        CheckAllConnectionsStatusByPlexServerCommand command,
        CancellationToken cancellationToken
    )
    {
        var plexServerId = command.PlexServerId;

        var plexServer = await _dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Include(x => x.PlexServerConnections)
            .GetAsync(plexServerId, cancellationToken);

        if (plexServer == null)
            return ResultExtensions.EntityNotFound(nameof(plexServerId), plexServerId).LogIfFailed();

        var plexServerName = await _dbContext.GetPlexServerNameById(plexServerId);
        if (!plexServer.IsEnabled)
        {
            return ResultExtensions
                .ServerIsDisabled(plexServerName, plexServerId, nameof(CheckAllConnectionsStatusByPlexServerCommand))
                .LogIfFailed();
        }

        var connections = plexServer.PlexServerConnections.ToList();
        if (!connections.Any())
        {
            return Result
                .Fail("No connections found for the plex server {PlexServerName}", plexServerName)
                .LogIfFailed();
        }

        // Retain the snapshotted connection id with each result so a result for a removed
        // connection can be reconciled without affecting results for surviving connections.
        var connectionTasks = connections.Select(async plexServerConnection =>
            (
                ConnectionId: plexServerConnection.Id,
                Result: await _commandExecutor.Send(
                    new CheckConnectionStatusByIdCommand(plexServerConnection.Id, command.Timeout),
                    cancellationToken
                )
            )
        );

        var connectionResults = await Task.WhenAll(connectionTasks);
        if (connectionResults.Any(x => x.Result.IsCancelled))
            return Result.Merge(connectionResults.Select(x => x.Result).ToArray()).ToResult();

        var snapshottedConnectionIds = connections.Select(x => x.Id).ToHashSet();
        var gate = ServerOnlineStatusChangedNotification.GetObservationGate(plexServerId);
        var acquired = await Result.Try(() => gate.WaitAsync(cancellationToken));
        if (acquired.IsCancelledOrFailed)
            return acquired.ToResult<List<PlexServerStatus>>().LogIfFailed();
        List<PlexServerStatus> statuses;
        List<Result<PlexServerStatus>> failures;
        bool hasCurrentProbeResult;
        bool currentOnlineStatus;
        bool changed;
        try
        {
            var reconciliationResult = await _dbContext.ExecuteTransactionAsync<(
                List<PlexServerStatus> Statuses,
                List<Result<PlexServerStatus>> Failures,
                bool HasCurrentProbeResult,
                bool Online,
                bool Changed
            )?>(
                async (dbContext, transactionToken) =>
                {
                    var enabled = await dbContext
                        .PlexServers.IgnoreIsEnabledFilter()
                        .Where(x => x.Id == plexServerId)
                        .Select(x => (bool?)x.IsEnabled)
                        .SingleOrDefaultAsync(CancellationToken.None);
                    if (enabled is null)
                        return null;

                    var currentConnections = await dbContext
                        .PlexServerConnections.AsTracking()
                        .Include(x => x.LatestConnectionStatus)
                        .Where(x => x.PlexServerId == plexServerId)
                        .ToDictionaryAsync(x => x.Id, transactionToken);

                    var wasOnline = currentConnections.Values.Any(x => x.LatestConnectionStatus?.IsSuccessful == true);
                    var reconciledStatuses = new List<PlexServerStatus>(currentConnections.Count);
                    var currentProbeFailures = new List<Result<PlexServerStatus>>();
                    var hasSuccessfulCurrentProbe = false;
                    foreach (var (connectionId, probe) in connectionResults)
                    {
                        if (!currentConnections.TryGetValue(connectionId, out var connection))
                            continue;

                        if (probe.IsFailed)
                        {
                            currentProbeFailures.Add(probe);
                            continue;
                        }

                        if (connection.Url != probe.Value.PlexServerConnection?.Url)
                        {
                            if (connection.LatestConnectionStatus is { } replacement)
                                reconciledStatuses.Add(replacement);
                            continue;
                        }

                        hasSuccessfulCurrentProbe = true;
                        reconciledStatuses.Add(connection.ApplyProbe(probe.Value));
                    }

                    foreach (var (connectionId, connection) in currentConnections)
                    {
                        if (
                            !snapshottedConnectionIds.Contains(connectionId)
                            && connection.LatestConnectionStatus is { } status
                        )
                            reconciledStatuses.Add(status);
                    }

                    if (hasSuccessfulCurrentProbe)
                        await dbContext.SaveChangesAsync(transactionToken);

                    var online = hasSuccessfulCurrentProbe ? await dbContext.IsServerOnline(plexServerId) : wasOnline;
                    return (
                        reconciledStatuses,
                        currentProbeFailures,
                        hasSuccessfulCurrentProbe,
                        online,
                        wasOnline != online && enabled.Value
                    );
                },
                cancellationToken
            );
            if (reconciliationResult.IsCancelledOrFailed)
                return reconciliationResult.ToResult<List<PlexServerStatus>>().LogIfFailed();

            if (reconciliationResult.Value is not { } reconciliation)
                return ResultExtensions.EntityNotFound(nameof(plexServerId), plexServerId).LogIfFailed();

            (statuses, failures, hasCurrentProbeResult, currentOnlineStatus, changed) = reconciliation;
            if (changed)
                await _eventPublisher.PublishAsync(
                    new ServerOnlineStatusChangedNotification(plexServerId, currentOnlineStatus),
                    Mode.WaitForAll,
                    CancellationToken.None
                );
        }
        finally
        {
            gate.Release();
        }
        // A failed sibling does not roll back health already committed for current connections.
        if (failures.Count == 0 || hasCurrentProbeResult)
            await _notificationHubService.SendRefreshNotificationAsync([RefreshDataType.PlexServerConnection]);

        if (failures.Count > 0)
            return Result.Merge(failures.ToArray()).ToResult().LogIfFailed();

        if (!hasCurrentProbeResult && statuses.Count == 0)
            return Result.Ok(statuses);

        if (!changed)
        {
            _log.Here()
                .Verbose(
                    "Plex server {PlexServerId} connectivity unchanged; online: {IsOnline}",
                    plexServerId,
                    currentOnlineStatus
                );
        }

        if (currentOnlineStatus)
            return Result.Ok(statuses);

        var message = _log.RenderMessage(
            "All connections to plex server with name: {PlexServerName} and id: {PlexServerId} failed to connect",
            plexServerName,
            plexServerId
        );
        return Result.Ok(statuses).WithError(new PlexServerOfflineError(message));
    }
}
