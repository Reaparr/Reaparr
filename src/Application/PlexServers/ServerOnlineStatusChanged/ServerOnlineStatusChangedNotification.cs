namespace Reaparr.Application;

public record ServerOnlineStatusChangedNotification : IEvent
{
    // Both probe routes serialize the write and its post-commit delivery, never the network probes.
    private static readonly SemaphoreSlim[] _observationGates = Enumerable
        .Range(0, 64)
        .Select(_ => new SemaphoreSlim(1, 1))
        .ToArray();

    internal static SemaphoreSlim GetObservationGate(int serverId) =>
        _observationGates[serverId % _observationGates.Length];

    public ServerOnlineStatusChangedNotification(int plexServerId, bool isOnline)
    {
        PlexServerId = plexServerId;
        IsOnline = isOnline;
    }

    public int PlexServerId { get; }

    public bool IsOnline { get; }
}

public class ServerOnlineStatusChangedHandler : IEventHandler<ServerOnlineStatusChangedNotification>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IDownloadQueue _downloadQueue;
    private readonly ICommandExecutor _commandExecutor;
    private readonly INotificationIntegration _notificationIntegration;

    public ServerOnlineStatusChangedHandler(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IDownloadQueue downloadQueue,
        ICommandExecutor commandExecutor,
        INotificationIntegration notificationIntegration
    )
    {
        _log = log.ForContext<ServerOnlineStatusChangedHandler>();
        _dbContextFactory = dbContextFactory;
        _downloadQueue = downloadQueue;
        _commandExecutor = commandExecutor;
        _notificationIntegration = notificationIntegration;
    }

    public async Task HandleAsync(
        ServerOnlineStatusChangedNotification notification,
        CancellationToken cancellationToken
    )
    {
        var rebuildResult = await _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(), cancellationToken);
        rebuildResult.LogIfFailed();

        if (notification.IsOnline)
            await _notificationIntegration.TrackPlexConnectivityServerOnlineAsync(notification.PlexServerId);
        else
        {
            _log.Here()
                .Warning("All connections to Plex server {PlexServerId} went offline", notification.PlexServerId);
            await _notificationIntegration.TrackPlexConnectivityServerOfflineAsync(notification.PlexServerId);
        }

        if (notification.IsOnline)
        {
            // Create a new DbContext for this operation to avoid threading issues
            using var dbContext = await _dbContextFactory.CreateAsync();
            var plexServerName = await dbContext.GetPlexServerNameById(notification.PlexServerId);
            _log.Here()
                .Information(
                    "Server {PlexServerName} came online, checking DownloadQueue and LibrarySyncQueue to resume",
                    plexServerName
                );

            await _downloadQueue.CheckDownloadQueue([notification.PlexServerId], cancellationToken);
            var resetResult = await _commandExecutor.Send(
                new ResetFailedLibrarySyncJobsCommand(notification.PlexServerId),
                cancellationToken
            );
            resetResult.LogIfFailed();

            var needsDiscovery = await dbContext
                .PlexAccountServers.WhereHasSyncToken()
                .AnyAsync(
                    link =>
                        link.PlexServerId == notification.PlexServerId
                        && link.PlexServer!.IsEnabled
                        && !dbContext.PlexAccountLibraries.Any(access =>
                            access.PlexServerId == link.PlexServerId && access.PlexAccountId == link.PlexAccountId
                        ),
                    cancellationToken
                );
            if (needsDiscovery)
            {
                // The queue skips the active job when inspection itself emitted this online transition.
                var inspection = await _commandExecutor.Send(
                    new QueueInspectPlexServerJobCommand([notification.PlexServerId]),
                    cancellationToken
                );
                inspection.LogIfFailed();
            }
        }
    }
}
