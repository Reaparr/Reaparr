namespace Reaparr.Application;

public record CreatePlexServerConnectionEndpointRequest
{
    public required string Url { get; init; }

    public required string Protocol { get; init; }

    public required string Address { get; init; }

    public required int Port { get; init; }

    public required int PlexServerId { get; set; }
}

public class CreatePlexServerConnectionEndpointRequestValidator : Validator<CreatePlexServerConnectionEndpointRequest>
{
    public CreatePlexServerConnectionEndpointRequestValidator()
    {
        RuleFor(x => x.Url).Custom(PlexConnectionUrl.Validate);
        RuleFor(x => x.Protocol).NotEmpty().Custom(PlexConnectionUrl.ValidateProtocol);
        RuleFor(x => x.Address).NotEmpty().Custom(PlexConnectionUrl.ValidateAddress);
        RuleFor(x => x.Port).GreaterThan(0).Custom(PlexConnectionUrl.ValidatePort);
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

internal static class PlexConnectionUrl
{
    // Parse once per request; field rules retain the host's validation property naming policy.
    internal static void Validate<T>(string? url, FluentValidation.ValidationContext<T> context)
    {
        if (url?.Trim().ParseHttpUrl() is { } uri)
            context.RootContextData[nameof(PlexConnectionUrl)] = uri;
        else
            context.AddFailure("string is not a valid URL");
    }

    internal static void ValidateProtocol<T>(string protocol, FluentValidation.ValidationContext<T> context)
    {
        if (
            context.RootContextData.TryGetValue(nameof(PlexConnectionUrl), out var value)
            && !string.IsNullOrWhiteSpace(protocol)
            && !((Uri)value).Scheme.Equals(protocol, StringComparison.OrdinalIgnoreCase)
        )
            context.AddFailure("Protocol must match the URL.");
    }

    internal static void ValidateAddress<T>(string address, FluentValidation.ValidationContext<T> context)
    {
        if (
            !context.RootContextData.TryGetValue(nameof(PlexConnectionUrl), out var value)
            || string.IsNullOrWhiteSpace(address)
        )
            return;
        var uri = (Uri)value;
        if (
            !uri.Host.Equals(address, StringComparison.OrdinalIgnoreCase)
            && !uri.DnsSafeHost.Equals(address, StringComparison.OrdinalIgnoreCase)
        )
            context.AddFailure("Address must match the URL.");
    }

    internal static void ValidatePort<T>(int port, FluentValidation.ValidationContext<T> context)
    {
        if (
            port > 0
            && context.RootContextData.TryGetValue(nameof(PlexConnectionUrl), out var value)
            && ((Uri)value).Port != port
        )
            context.AddFailure("Port must match the URL.");
    }
}

public class CreatePlexServerConnectionEndpoint
    : Endpoint<CreatePlexServerConnectionEndpointRequest, ResultDTO<PlexServerConnectionDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ITelemetry _telemetry;

    public CreatePlexServerConnectionEndpoint(ILogger log, IReaparrDbContext dbContext, ITelemetry telemetry)
    {
        _log = log.ForContext<CreatePlexServerConnectionEndpoint>();
        _dbContext = dbContext;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Post(ApiRoutes.PlexServerConnectionController);

        Description(x =>
            x.ClearDefaultProduces()
                .Produces<ResultDTO<PlexServerConnectionDTO>>(StatusCodes.Status201Created)
                .Produces<BaseResultDTO>(StatusCodes.Status400BadRequest)
                .Produces<BaseResultDTO>(StatusCodes.Status404NotFound)
                .Produces<BaseResultDTO>(StatusCodes.Status500InternalServerError)
        );
    }

    public override async Task HandleAsync(CreatePlexServerConnectionEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var url = req.Url.Trim();
        var saved = await _dbContext.ExecuteTransactionAsync<PlexServerConnection?>(
            async (db, token) =>
            {
                if (!await db.PlexServers.AnyAsync(x => x.Id == req.PlexServerId, CancellationToken.None))
                    return null;

                var created = new PlexServerConnection
                {
                    Protocol = req.Protocol.ToLowerInvariant(),
                    Address = req.Address,
                    Port = req.Port,
                    Url = url,
                    Local = url.IsLocalUrl(),
                    Relay = req.Address.Contains("plex.direct"),
                    IPv4 = req.Address.IsIpv4(),
                    IPv6 = req.Address.IsIPv6(),
                    PlexServerId = req.PlexServerId,
                    IsCustom = true,
                };
                db.PlexServerConnections.Add(created);
                await db.SaveChangesAsync(token);
                return created;
            },
            ct
        );
        if (saved.IsCancelledOrFailed)
        {
            await Send.FluentResult(saved.ToResult().LogIfFailed(), ct);
            return;
        }
        if (saved.Value is not { } connection)
        {
            await Send.FluentResult(
                ResultExtensions.EntityNotFound(nameof(PlexServer), req.PlexServerId).LogIfFailed(),
                ct
            );
            return;
        }

        _telemetry.PlexConnectionChanged(TelemetryAction.Create, connection, null);

        var result = ResultExtensions.Create201CreatedResult(connection.ToDTO());
        await Send.FluentResult(result, ct);
    }
}
