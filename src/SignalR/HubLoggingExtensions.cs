namespace Reaparr.SignalR;

internal static class HubLoggingExtensions
{
    // SignalR's CheckClientTimeout uses OperationCanceledException without a dedicated timeout subtype.
    private const string ClientTimeout = "Client hasn't sent a message/ping within the configured ClientTimeoutInterval.";

    internal static void LogHubDisconnect(this ILogger log, string hubName, string connectionId, Exception? exception)
    {
        if (exception is null)
            log.Debug("Client disconnected from {HubName}: {ConnectionId}", hubName, connectionId);
        else if (exception is OperationCanceledException { Message: ClientTimeout })
            log.Debug("Client timed out on {HubName}: {ConnectionId}", hubName, connectionId);
        else
            log.Error(exception, "Client disconnected with error from {HubName}: {ConnectionId}", hubName, connectionId);
    }
}
