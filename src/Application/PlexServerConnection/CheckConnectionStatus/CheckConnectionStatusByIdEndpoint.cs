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
                .Produces(StatusCodes.Status409Conflict, typeof(BaseResultDTO))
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
            var saved = await _dbContext.ExecuteTransactionAsync<(
                PlexServerStatus? Status,
                bool? Transition,
                bool Replaced
            )>(
                async (db, token) =>
                {
                    var connection = await db.QueryConnectionsForActiveServers()
                        .AsTracking()
                        .Include(x => x.LatestConnectionStatus)
                        .SingleOrDefaultAsync(
                            x => x.Id == status.PlexServerConnectionId && x.PlexServerId == status.PlexServerId,
                            token
                        );
                    if (connection is null)
                        return (null, null, false);
                    if (connection.Url != status.PlexServerConnection?.Url)
                        return (null, null, true);

                    var wasOnline = await db.IsServerOnline(status.PlexServerId);
                    var persisted = connection.ApplyProbe(status);
                    await db.SaveChangesAsync(token);
                    var online = await db.IsServerOnline(status.PlexServerId);
                    return (
                        persisted,
                        wasOnline != online && !await db.IsServerDisabled(status.PlexServerId) ? online : null,
                        false
                    );
                },
                ct
            );
            if (saved.IsCancelledOrFailed)
                return saved.ToResult<PlexServerStatus>().LogIfFailed();

            if (saved.Value.Replaced)
                return Result
                    .Fail<PlexServerStatus>("The connection address changed during the check. Test it again.")
                    .AddStatusCode(System.Net.HttpStatusCode.Conflict, "Connection changed")
                    .LogWarning();

            if (saved.Value.Transition is { } transition)
                await _eventPublisher.PublishAsync(
                    new ServerOnlineStatusChangedNotification(status.PlexServerId, transition),
                    Mode.WaitForAll,
                    CancellationToken.None
                );

            return saved.Value.Status is { } current
                ? Result.Ok(current)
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
