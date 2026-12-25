namespace Reaparr.Application;

public record UpdatePlexServerConnectionEndpointRequest
{
    public required int Id { get; init; }

    public required string Url { get; init; }

    public required string Protocol { get; init; }

    public required string Address { get; init; }

    public required int Port { get; init; }

    public required int PlexServerId { get; set; }
}

public class UpdatePlexServerConnectionEndpointRequestValidator : Validator<UpdatePlexServerConnectionEndpointRequest>
{
    public UpdatePlexServerConnectionEndpointRequestValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0);
        RuleFor(x => x.PlexServerId).GreaterThan(0);
        RuleFor(x => x.Url).Custom(PlexConnectionUrl.Validate);
        RuleFor(x => x.Protocol).NotEmpty().Custom(PlexConnectionUrl.ValidateProtocol);
        RuleFor(x => x.Address).NotEmpty().Custom(PlexConnectionUrl.ValidateAddress);
        RuleFor(x => x.Port).GreaterThan(0).Custom(PlexConnectionUrl.ValidatePort);
    }
}

public class UpdatePlexServerConnectionEndpoint
    : Endpoint<UpdatePlexServerConnectionEndpointRequest, ResultDTO<PlexServerConnectionDTO>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ITelemetry _telemetry;

    public UpdatePlexServerConnectionEndpoint(IReaparrDbContext dbContext, ITelemetry telemetry)
    {
        _dbContext = dbContext;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Patch(ApiRoutes.PlexServerConnectionController);

        Description(x =>
            x.Produces<ResultDTO<PlexServerConnectionDTO>>()
                .Produces<BaseResultDTO>(StatusCodes.Status400BadRequest)
                .Produces<BaseResultDTO>(StatusCodes.Status404NotFound)
                .Produces<BaseResultDTO>(StatusCodes.Status500InternalServerError)
        );
    }

    public override async Task HandleAsync(UpdatePlexServerConnectionEndpointRequest req, CancellationToken ct)
    {
        var existing = await _dbContext
            .PlexServerConnections.Where(x => x.Id == req.Id && x.PlexServer!.IsEnabled)
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.IsCustom,
            })
            .SingleOrDefaultAsync(CancellationToken.None);
        if (existing is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexServerConnection), req.Id), ct);
            return;
        }

        if (!existing.IsCustom)
        {
            await Send.FluentResult(
                ResultExtensions.Create400BadRequestResult("Only custom connections can be edited"),
                ct
            );
            return;
        }

        if (existing.PlexServerId != req.PlexServerId)
        {
            await Send.FluentResult(
                ResultExtensions.Create400BadRequestResult("A connection cannot be moved to another Plex server"),
                ct
            );
            return;
        }

        var url = req.Url.Trim();
        var connection = new PlexServerConnection
        {
            Id = existing.Id,
            Protocol = req.Protocol.ToLowerInvariant(),
            Address = req.Address,
            Port = req.Port,
            Url = url,
            Local = url.IsLocalUrl(),
            Relay = req.Address.Contains("plex.direct"),
            IPv4 = req.Address.IsIpv4(),
            IPv6 = req.Address.IsIPv6(),
            PlexServerId = existing.PlexServerId,
            IsCustom = true,
        };
        var saved = await _dbContext.ExecuteTransactionAsync<(PlexServer? Server, bool Changed)>(
            async (db, token) =>
            {
                var current = await db.PlexServerConnections.SingleOrDefaultAsync(
                    x =>
                        x.Id == existing.Id
                        && x.IsCustom
                        && x.PlexServerId == existing.PlexServerId
                        && x.PlexServer!.IsEnabled,
                    CancellationToken.None
                );
                if (current is null)
                    return (null, false);
                // Invalidate health atomically with the edit, including probes committed since validation.
                if (current.Url != url)
                    await db
                        .PlexServerStatuses.Where(x => x.PlexServerConnectionId == current.Id)
                        .ExecuteDeleteAsync(token);
                var changed = !current.Equals(connection);
                if (changed)
                {
                    db.PlexServerConnections.Update(connection);
                    await db.SaveChangesAsync(token);
                }
                return (await db.GetConnectionOwnerAsync(req.Id, token), changed);
            },
            ct
        );
        if (saved.IsCancelledOrFailed)
        {
            await Send.FluentResult(saved.ToResult().LogIfFailed(), ct);
            return;
        }
        if (saved.Value.Server is not { } server)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexServerConnection), req.Id), ct);
            return;
        }

        var updated = server.PlexServerConnections.Single(x => x.Id == req.Id);
        if (saved.Value.Changed)
            _telemetry.PlexConnectionChanged(TelemetryAction.Update, updated, server.PreferredConnectionId);

        var result = ResultExtensions.Create200OkResult(server.ToConnectionDTO(updated));
        await Send.FluentResult(result, ct);
    }
}
