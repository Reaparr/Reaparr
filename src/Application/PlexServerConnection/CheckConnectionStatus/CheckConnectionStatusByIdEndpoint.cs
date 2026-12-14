namespace Reaparr.Application;

public record CheckConnectionStatusByIdRequest(int PlexServerConnectionId);

public class CheckConnectionStatusByIdRequestValidator : Validator<CheckConnectionStatusByIdRequest>
{
    public CheckConnectionStatusByIdRequestValidator()
    {
        RuleFor(x => x.PlexServerConnectionId).GreaterThan(0);
    }
}

public class CheckConnectionStatusByIdEndpoint : Endpoint<CheckConnectionStatusByIdRequest, PlexServerStatusDTO>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;
    private readonly IReaparrDbContext _dbContext;
    private readonly IEventPublisher _eventPublisher;

    public CheckConnectionStatusByIdEndpoint(
        ILogger log,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry,
        IReaparrDbContext dbContext,
        IEventPublisher eventPublisher
    )
    {
        _log = log.ForContext<CheckConnectionStatusByIdEndpoint>();
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
        _dbContext = dbContext;
        _eventPublisher = eventPublisher;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexServerConnectionController + "/check/{PlexServerConnectionId}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexServerStatusDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(CheckConnectionStatusByIdRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var result = await _commandExecutor.Send(new CheckConnectionStatusByIdCommand(req.PlexServerConnectionId), ct);
        if (result.IsSuccess)
            result = await SaveStatusAsync(result.Value, ct);
        else
            result.LogIfFailed();
        _telemetry.ConnectionCheckFinished(req.PlexServerConnectionId, result);
        if (result.IsFailed)
            await Send.FluentResult(result.ToResult(), ct);
        else
            await Send.FluentResult(result, x => x.ToDTO(), ct);
    }

    private async Task<Result<PlexServerStatus>> SaveStatusAsync(PlexServerStatus status, CancellationToken ct)
    {
        var gate = ServerOnlineStatusChangedNotification.GetObservationGate(status.PlexServerId);
        var acquired = await Result.Try(() => gate.WaitAsync(ct));
        if (acquired.IsCancelledOrFailed)
            return acquired.ToResult<PlexServerStatus>().LogIfFailed();
        try
        {
            var saved = await _dbContext.ExecuteTransactionAsync<(PlexServerStatus? Status, bool? Transition)>(
                async (db, token) =>
                {
                    var connectionExists = await db.PlexServerConnections.AnyAsync(
                        x => x.Id == status.PlexServerConnectionId && x.PlexServerId == status.PlexServerId,
                        token
                    );
                    if (!connectionExists)
                        return (null, null);

                    var wasOnline = await db.IsServerOnline(status.PlexServerId);
                    var updated = await db
                        .PlexServerStatuses.Where(x => x.PlexServerConnectionId == status.PlexServerConnectionId)
                        .ExecuteUpdateAsync(
                            setters =>
                                setters
                                    .SetProperty(x => x.IsSuccessful, status.IsSuccessful)
                                    .SetProperty(x => x.StatusCode, status.StatusCode)
                                    .SetProperty(x => x.StatusMessage, status.StatusMessage)
                                    .SetProperty(x => x.LastChecked, status.LastChecked)
                                    .SetProperty(x => x.PlexServerId, status.PlexServerId),
                            token
                        );
                    if (updated == 0)
                    {
                        db.PlexServerStatuses.Add(status);
                        await db.SaveChangesAsync(token);
                    }

                    var online = await db.IsServerOnline(status.PlexServerId);
                    return (
                        status,
                        wasOnline != online && !await db.IsServerDisabled(status.PlexServerId) ? online : null
                    );
                },
                ct
            );
            if (saved.IsCancelledOrFailed)
                return saved.ToResult<PlexServerStatus>().LogIfFailed();

            if (saved.Value.Transition is { } transition)
                await _eventPublisher.PublishAsync(
                    new ServerOnlineStatusChangedNotification(status.PlexServerId, transition),
                    Mode.WaitForAll,
                    CancellationToken.None
                );

            return saved.Value.Status is { } persisted
                ? Result.Ok(persisted)
                : ResultExtensions
                    .EntityNotFound(nameof(PlexServerConnection), status.PlexServerConnectionId)
                    .ToResult<PlexServerStatus>()
                    .LogWarning();
        }
        finally
        {
            gate.Release();
        }
    }
}
