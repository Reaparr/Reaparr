namespace Reaparr.Application;

public record GetPlexServerConnectionByIdEndpointRequest(int PlexServerConnectionId);

public class GetPlexServerConnectionByIdEndpointRequestValidator : Validator<GetPlexServerConnectionByIdEndpointRequest>
{
    public GetPlexServerConnectionByIdEndpointRequestValidator()
    {
        RuleFor(x => x.PlexServerConnectionId).GreaterThan(0);
    }
}

public class GetPlexServerConnectionByIdEndpoint
    : Endpoint<GetPlexServerConnectionByIdEndpointRequest, PlexServerConnectionDTO>
{
    private readonly IReaparrDbContext _dbContext;

    public GetPlexServerConnectionByIdEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexServerConnectionController + "/{PlexServerConnectionId}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexServerConnectionDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetPlexServerConnectionByIdEndpointRequest req, CancellationToken ct)
    {
        var server = await _dbContext.GetConnectionOwnerAsync(req.PlexServerConnectionId, ct);
        if (server is null)
        {
            await Send.FluentResult(
                ResultExtensions.EntityNotFound(nameof(PlexServerConnection), req.PlexServerConnectionId),
                ct
            );
            return;
        }

        var connection = server.PlexServerConnections.Single(x => x.Id == req.PlexServerConnectionId);
        await Send.FluentResult(Result.Ok(connection), x => server.ToConnectionDTO(x), ct);
    }
}

internal static class PlexServerConnectionResponseExtensions
{
    internal static Task<PlexServer?> GetConnectionOwnerAsync(
        this IReaparrDbContext db,
        int connectionId,
        CancellationToken ct
    ) =>
        db
            .PlexServers.Include(x => x.PlexServerConnections)
                .ThenInclude(x => x.LatestConnectionStatus)
            .SingleOrDefaultAsync(server => server.PlexServerConnections.Any(x => x.Id == connectionId), ct);

    internal static PlexServerConnectionDTO ToConnectionDTO(this PlexServer server, PlexServerConnection connection)
    {
        var dto = connection.ToDTO();
        if (connection.IsOnline)
        {
            var chosen = server.ChoosePlexServerConnection();
            dto.ChosenConnection = chosen.IsSuccess && chosen.Value.Id == connection.Id;
        }
        return dto;
    }
}
