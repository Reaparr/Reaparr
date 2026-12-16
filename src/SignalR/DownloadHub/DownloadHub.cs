namespace Reaparr.SignalR;

public class DownloadHub : Hub<IDownloadHubClient>
{
    private readonly ILogger _log;

    /// <summary>
    ///  Initializes a new instance of the <see cref="DownloadHub"/> class.
    /// </summary>
    /// <param name="log"> The <see cref="Serilog.ILogger"/> instance to use for logging.</param>
    public DownloadHub(ILogger log)
    {
        _log = log.ForContext<DownloadHub>();
    }

    /// <inheritdoc/>
    public override async Task OnConnectedAsync()
    {
        await base.OnConnectedAsync();
        _log.Here().Debug("Client connected to {HubName}: {ConnectionId}", nameof(DownloadHub), Context.ConnectionId);
    }

    /// <inheritdoc/>
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _log.Here().LogHubDisconnect(nameof(DownloadHub), Context.ConnectionId, exception);
        return base.OnDisconnectedAsync(exception);
    }
}
