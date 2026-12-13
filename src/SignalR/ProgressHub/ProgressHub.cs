namespace Reaparr.SignalR;

/// <summary>
///  The ProgressHub class is a SignalR hub that sends progress updates to the front-end.
/// </summary>
public class ProgressHub : Hub<IProgressHubClient>
{
    private readonly ILogger _log;

    /// <summary>
    ///  Initializes a new instance of the <see cref="ProgressHub"/> class.
    /// </summary>
    /// <param name="log"> The <see cref="Serilog.ILogger"/> instance to use for logging.</param>
    public ProgressHub(ILogger log)
    {
        _log = log.ForContext<ProgressHub>();
    }

    /// <inheritdoc/>
    public override async Task OnConnectedAsync()
    {
        await base.OnConnectedAsync();
        _log.Here().Debug("Client connected to {HubName}: {ConnectionId}", nameof(ProgressHub), Context.ConnectionId);
    }

    /// <inheritdoc/>
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (exception != null)
        {
            _log.Here()
                .Error(
                    exception,
                    "Client disconnected with error from {HubName}: {ConnectionId}",
                    nameof(ProgressHub),
                    Context.ConnectionId
                );
        }
        else
        {
            _log.Here()
                .Debug("Client disconnected from {HubName}: {ConnectionId}", nameof(ProgressHub), Context.ConnectionId);
        }

        return base.OnDisconnectedAsync(exception);
    }
}
