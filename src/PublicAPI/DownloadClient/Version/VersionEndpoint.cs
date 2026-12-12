namespace Reaparr.PublicAPI;

public class VersionEndpoint : EndpointWithoutRequest<string>
{
    private readonly ILogger _log;

    public VersionEndpoint(ILogger logger)
    {
        _log = logger.ForContext<VersionEndpoint>();
    }

    public override void Configure()
    {
        Get(PublicApiRoutes.DownloadClient + "/app/version");
        Description(x => x.IsDownloadClient());
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        _log.Here().VerboseApiCall(HttpContext);

        await Send.StringAsync(QBittorrentCompatibility.ApplicationVersion, cancellation: ct);
    }
}
