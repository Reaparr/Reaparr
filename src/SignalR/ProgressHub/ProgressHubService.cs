namespace Reaparr.SignalR;

/// <summary>
/// Sends progress-related SignalR messages to the front-end via <see cref="ProgressHub"/>.
/// </summary>
public class ProgressHubService : IProgressHubService
{
    private readonly ILogger _log;
    private readonly IHubContext<ProgressHub, IProgressHubClient> _hub;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProgressHubService"/> class.
    /// </summary>
    public ProgressHubService(ILogger log, IHubContext<ProgressHub, IProgressHubClient> hub)
    {
        _log = log.ForContext<ProgressHubService>();
        _hub = hub;
    }

    /// <inheritdoc/>
    public async Task SendLibraryProgressUpdateAsync(LibrarySyncProgressDTO progress)
    {
        var result = await Result.Try(async Task () =>
            await _hub.Clients.All.LibraryProgress(progress, CancellationToken.None)
        );

        if (result.IsFailed)
        {
            result.LogWarning();
            _log.Here().Warning("Failed to send library progress update");
        }
    }

    /// <inheritdoc/>
    public async Task SendServerConnectionCheckStatusProgressAsync(ServerConnectionCheckStatusProgress progress)
    {
        var result = await Result.Try(async Task () =>
            await _hub.Clients.All.ServerConnectionCheckStatusProgress(progress.ToDTO(), CancellationToken.None)
        );

        if (result.IsFailed)
        {
            result.LogWarning();
            _log.Here().Warning("Failed to send server connection check status progress");
        }
    }

    /// <inheritdoc/>
    public async Task SendJobStatusUpdateAsync<T>(JobStatusUpdate<T> jobStatusUpdate)
        where T : class
    {
        var result = await Result.Try(async Task () =>
            await _hub.Clients.All.JobStatusUpdate(jobStatusUpdate.ToDTO(), CancellationToken.None)
        );

        if (result.IsFailed)
        {
            result.LogWarning();
            _log.Here().Warning("Failed to send job status update");
        }
    }

    public async Task SendIntegrationSetupProgressAsync(IntegrationSetupProgressDTO progress)
    {
        var result = await Result.Try(async Task () =>
            await _hub.Clients.All.IntegrationSetupProgress(progress, CancellationToken.None)
        );

        if (result.IsFailed)
        {
            result.LogWarning();
            _log.Here().Warning("Failed to send integration setup progress update");
        }
    }

    /// <inheritdoc/>
    public async Task SendAppUpdateDownloadProgressAsync(AppUpdateDownloadProgressDTO progress)
    {
        var result = await Result.Try(async Task () =>
            await _hub.Clients.All.AppUpdateDownloadProgress(progress, CancellationToken.None)
        );

        if (result.IsFailed)
        {
            result.LogWarning();
            _log.Here().Warning("Failed to send app download progress");
        }
    }
}
