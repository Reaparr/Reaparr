namespace Reaparr.Application;

public sealed record GetPlexServerCapabilitiesRequest(int PlexServerId, bool CachedOnly = false);

public sealed class GetPlexServerCapabilitiesRequestValidator : Validator<GetPlexServerCapabilitiesRequest>
{
    public GetPlexServerCapabilitiesRequestValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

public sealed class GetPlexServerCapabilitiesEndpoint
    : Endpoint<GetPlexServerCapabilitiesRequest, ResultDTO<PlexServerCapabilitiesDTO>>
{
    private readonly ICommandExecutor _commands;

    public GetPlexServerCapabilitiesEndpoint(ICommandExecutor commands)
    {
        _commands = commands;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexServerController + "/{PlexServerId}/capabilities");
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexServerCapabilitiesDTO>))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetPlexServerCapabilitiesRequest req, CancellationToken ct)
    {
        var result = await _commands.Send(new GetPlexServerCapabilitiesCommand(req.PlexServerId, req.CachedOnly), ct);
        await Send.FluentResult(result, ct);
    }
}
