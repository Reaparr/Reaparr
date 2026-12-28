namespace Reaparr.Application;

public record SetServerOwnedRequest
{
    [RouteParam, BindFrom("PlexServerId")]
    public int PlexServerId { get; init; }

    public bool IsOwned { get; init; }
}

public class SetServerOwnedRequestValidator : Validator<SetServerOwnedRequest>
{
    public SetServerOwnedRequestValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

public class SetServerOwnedEndpoint : Endpoint<SetServerOwnedRequest, ResultDTO<PlexServerDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;
    private readonly IServerDownloadCalendar _calendar;

    public SetServerOwnedEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IServerDownloadCalendar calendar,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<SetServerOwnedEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
        _calendar = calendar;
    }

    public override void Configure()
    {
        Put(ApiRoutes.PlexServerController + "/{PlexServerId}/set-server-owned");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexServerDTO>))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(SetServerOwnedRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);

        var target = _dbContext.PlexServers.IgnoreIsEnabledFilter().Where(x => x.Id == req.PlexServerId);
        var previous = await target.Select(x => new { x.OwnedOverride }).SingleOrDefaultAsync(ct);
        if (previous is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexServer), req.PlexServerId), ct);
            return;
        }

        var updateCount = await target.ExecuteUpdateAsync(x => x.SetProperty(y => y.OwnedOverride, req.IsOwned), ct);

        if (updateCount == 0)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexServer), req.PlexServerId), ct);
            return;
        }

        var plexServer = await _dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Include(x => x.PlexAccountServers)
            .GetAsync(req.PlexServerId, ct);

        if (plexServer is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexServer), req.PlexServerId), ct);
            return;
        }

        if (previous.OwnedOverride != req.IsOwned)
        {
            _telemetry.PlexServerChanged(TelemetryAction.Owned, plexServer.Id, plexServer);
        }
        var libraries = await _dbContext
            .PlexLibraries.IgnoreQueryFilters()
            .Where(x => x.PlexServerId == req.PlexServerId)
            .Select(x => new { x.Id, x.IsEnabled })
            .ToListAsync(ct);
        if (libraries.Count == 0)
        {
            await Send.FluentResult(
                Result.Ok(plexServer),
                server => server.ToDTO(_calendar.GetStatus(server.MachineIdentifier, server.LocationTimeZone)),
                ct
            );
            return;
        }

        var invalidationResult = await _commandExecutor.Send(
            new InvalidateLibraryComparisonJobsCommand(libraries.ConvertAll(x => x.Id)),
            ct
        );
        if (invalidationResult.IsCancelledOrFailed)
        {
            await Send.FluentResult(invalidationResult.LogIfFailed(), ct);
            return;
        }

        var failedResults = new List<ResultBase>();
        foreach (var lib in libraries.Where(x => plexServer.IsEnabled && x.IsEnabled))
        {
            var queueResult = await _commandExecutor.Send(new ScheduleAffectedLibraryComparisonJobsCommand(lib.Id), ct);
            if (queueResult.IsCancelledOrFailed)
            {
                failedResults.Add(queueResult);
                if (queueResult.IsCancelled)
                    break;
            }
        }

        if (failedResults.Count > 0)
        {
            await Send.FluentResult(Result.Merge(failedResults.ToArray()).LogIfFailed(), ct);
            return;
        }

        await Send.FluentResult(
            Result.Ok(plexServer),
            server => server.ToDTO(_calendar.GetStatus(server.MachineIdentifier, server.LocationTimeZone)),
            ct
        );
    }
}
