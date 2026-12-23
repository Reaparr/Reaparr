namespace Reaparr.Application;

public sealed record PlexServerDeletionDTO(int PlexServerId, string ServerName);

public sealed class GetPlexServerDeletionsEndpoint(IReaparrDbContext db, ILogger log)
    : EndpointWithoutRequest<ResultDTO<List<PlexServerDeletionDTO>>>
{
    private readonly ILogger _log = log.ForContext<GetPlexServerDeletionsEndpoint>();

    public override void Configure()
    {
        Get(ApiRoutes.PlexServerController + "/deletions");
        Description(x => x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<List<PlexServerDeletionDTO>>)));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext);
        var items = await db
            .PlexServers.IgnoreIsEnabledAndDeletionStateFilters()
            .Where(x => x.DeletionState == PlexServerDeletionState.Failed)
            .OrderBy(x => x.Id)
            .Select(x => new PlexServerDeletionDTO(x.Id, x.Name))
            .ToListAsync(ct);
        await Send.FluentResult(Result.Ok(items), ct);
    }
}
