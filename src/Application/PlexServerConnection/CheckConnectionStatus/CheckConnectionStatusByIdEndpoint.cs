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

    public CheckConnectionStatusByIdEndpoint(
        ILogger log,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry,
        IReaparrDbContext dbContext
    )
    {
        _log = log.ForContext<CheckConnectionStatusByIdEndpoint>();
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
        _dbContext = dbContext;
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
        var saved = await _dbContext.ExecuteTransactionAsync<PlexServerStatus?>(
            async (db, token) =>
            {
                var connectionExists = await db.PlexServerConnections.AnyAsync(
                    x => x.Id == status.PlexServerConnectionId && x.PlexServerId == status.PlexServerId,
                    token
                );
                if (!connectionExists)
                    return null;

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

                return status;
            },
            ct
        );
        if (saved.IsCancelledOrFailed)
            return saved.ToResult<PlexServerStatus>().LogIfFailed();

        return saved.Value is { } persisted
            ? Result.Ok(persisted)
            : ResultExtensions
                .EntityNotFound(nameof(PlexServerConnection), status.PlexServerConnectionId)
                .ToResult<PlexServerStatus>()
                .LogWarning();
    }
}
