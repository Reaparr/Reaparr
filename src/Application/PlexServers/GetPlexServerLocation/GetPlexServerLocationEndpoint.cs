namespace Reaparr.Application;

public sealed record GetPlexServerLocationRequest(int PlexServerId);

public sealed class GetPlexServerLocationRequestValidator : Validator<GetPlexServerLocationRequest>
{
    public GetPlexServerLocationRequestValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

public sealed class GetPlexServerLocationEndpoint
    : Endpoint<GetPlexServerLocationRequest, ResultDTO<PlexServerLocationDTO>>
{
    private readonly ICommandExecutor _commands;

    public GetPlexServerLocationEndpoint(ICommandExecutor commands)
    {
        _commands = commands;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexServerController + "/{PlexServerId}/location");
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexServerLocationDTO>))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetPlexServerLocationRequest req, CancellationToken ct)
    {
        var result = await _commands.Send(new GetPlexServerLocationCommand(req.PlexServerId), ct);
        await Send.FluentResult(result, ct);
    }
}
