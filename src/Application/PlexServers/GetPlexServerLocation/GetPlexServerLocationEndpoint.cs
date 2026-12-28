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
    private readonly IUserSettings _settings;
    private readonly IReaparrDbContext _db;
    private readonly IDownloadQueue _queue;
    private readonly IServerDownloadCalendar _calendar;

    public GetPlexServerLocationEndpoint(
        ICommandExecutor commands,
        IUserSettings settings,
        IReaparrDbContext db,
        IDownloadQueue queue,
        IServerDownloadCalendar calendar
    )
    {
        _commands = commands;
        _settings = settings;
        _db = db;
        _queue = queue;
        _calendar = calendar;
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
        // A first successful lookup can replace the fallback clock while a transfer is running.
        var automatic = _settings
            .ServerSettings.Data.Where(x => x.DownloadSchedule is { Enabled: true, UseReaparrTime: false })
            .Select(x => x.MachineIdentifier)
            .ToList();
        var previous =
            automatic.Count == 0
                ? null
                : await _db
                    .PlexServers.Where(x => x.Id == req.PlexServerId && automatic.Contains(x.MachineIdentifier))
                    .Select(x => new { x.LocationTimeZone })
                    .SingleOrDefaultAsync(CancellationToken.None);
        var result = await _commands.Send(new GetPlexServerLocationCommand(req.PlexServerId), ct);
        if (
            previous is not null
            && result is { IsSuccess: true, Value.TimeZone: { } zone }
            && previous.LocationTimeZone != zone
        )
        {
            (await _queue.CheckDownloadQueue([req.PlexServerId], CancellationToken.None)).LogIfFailed();
            (await _calendar.UpdateScheduledLimitsAsync(cancellationToken: CancellationToken.None)).LogIfFailed();
        }
        await Send.FluentResult(result, ct);
    }
}
