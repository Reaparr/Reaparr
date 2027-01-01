namespace Reaparr.Application;

public sealed record LibrarySyncJobPayload(int ServerId, int LibraryId);

/// <summary>
/// Quartz job that syncs a single library and chains to the next library if provided.
/// Uses per-server locking to ensure only one library sync runs per server at a time.
/// </summary>
[DisallowConcurrentExecution]
public class LibrarySyncJob : IJob
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly INotificationHubService _notificationHubService;
    private readonly IReaparrDbContext _dbContext;
    private readonly IMediaOverviewRebuildCoordinator _mediaOverviewRebuildCoordinator;
    private readonly ITelemetry _telemetry;
    private readonly INotificationIntegration _notifications;
    private int _serverId;
    private int _libraryId;

    public LibrarySyncJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        INotificationHubService notificationHubService,
        IReaparrDbContext dbContext,
        IMediaOverviewRebuildCoordinator mediaOverviewRebuildCoordinator,
        ITelemetry telemetry,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<LibrarySyncJob>();
        _commandExecutor = commandExecutor;
        _notificationHubService = notificationHubService;
        _dbContext = dbContext;
        _mediaOverviewRebuildCoordinator = mediaOverviewRebuildCoordinator;
        _telemetry = telemetry;
        _notifications = notifications;
    }

    public static JobKey GetJobKey(int serverId, int libraryId, DateTime createdAt) =>
        new(
            $"{nameof(JobTypes.LibrarySyncJob)}_{serverId}_{libraryId}_{createdAt.Ticks}",
            nameof(JobTypes.LibrarySyncJob)
        );

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(TelemetryActivity.LibrarySync, context.GetTelemetryContext());

        var payloadResult = context.GetRequiredPayload<LibrarySyncJobPayload>();
        if (payloadResult.IsCancelledOrFailed)
        {
            context.SetResult(payloadResult.IsCancelled ? JobStatus.Cancelled : JobStatus.Failed, payloadResult);
            payloadResult.LogIfFailed();
            _telemetry.CaptureErrors(payloadResult, TelemetryActivity.LibrarySync);
            return;
        }

        _serverId = payloadResult.Value.ServerId;
        _libraryId = payloadResult.Value.LibraryId;
        _log.Here()
            .Verbose(
                "Executing job: {LibrarySyncJobName} for server {ServerId}, library {LibraryId}",
                nameof(LibrarySyncJob),
                _serverId,
                _libraryId
            );

        var shouldDispatch = true;
        var refreshReturned = false;
        int? syncedItemCount = null;
        var isServerOffline = false;
        LibrarySyncJobQueue? queueItem = null;

        // Jobs should swallow exceptions as otherwise Quartz will keep re-executing it
        // https://www.quartz-scheduler.net/documentation/best-practices.html#throwing-exceptions
        var result = await Result.Try(
            async Task<Result> () =>
            {
                var admission = await _dbContext
                    .LibrarySyncJobQueues.IgnoreIsEnabledFilter()
                    .Include(x => x.PlexLibrary)
                    .Include(x => x.PlexServer)
                    .Where(x => x.PlexServerId == _serverId && x.PlexLibraryId == _libraryId)
                    .FirstOrDefaultAsync(CancellationToken.None);
                if (
                    admission is not null
                    && !context.JobDetail.Key.Equals(GetJobKey(_serverId, _libraryId, admission.CreatedAt))
                )
                {
                    shouldDispatch = false;
                    context.SetResult(JobStatus.Cancelled);
                    return Result.Ok();
                }

                queueItem = admission;
                var queueStatus = queueItem?.Status ?? LibrarySyncJobStatus.Unknown;
                var parentServerDisabled = queueItem?.PlexServer?.IsEnabled == false;
                if (
                    queueStatus != LibrarySyncJobStatus.Processing
                    || queueItem?.PlexLibrary?.IsEnabled != true
                    || parentServerDisabled
                )
                {
                    shouldDispatch = false;
                    context.SetResult(JobStatus.Cancelled);
                    if (queueStatus == LibrarySyncJobStatus.Processing && parentServerDisabled)
                        await UpdateQueueItemAsync(LibrarySyncJobStatus.Queued, createdAt: queueItem!.CreatedAt);
                    _log.Here()
                        .Information(
                            "Skipping library sync job for server {ServerId}, library {LibraryId} because its queue status is {QueueStatus}",
                            _serverId,
                            _libraryId,
                            queueStatus
                        );
                    return Result.Ok();
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Check if the server is online before starting sync.
                isServerOffline = !await _dbContext.IsServerOnline(_serverId);
                if (isServerOffline)
                {
                    _log.Here()
                        .Warning(
                            "Server {ServerId} is offline, skipping sync for library {PlexLibraryId}",
                            _serverId,
                            _libraryId
                        );
                    return Result.Ok();
                }

                using var syncLease = await _mediaOverviewRebuildCoordinator.AcquireLibrarySyncLeaseAsync(
                    cancellationToken
                );
                var claimed = await UpdateQueueItemAsync(
                    LibrarySyncJobStatus.Processing,
                    createdAt: queueItem!.CreatedAt
                );
                if (claimed != 1)
                {
                    shouldDispatch = false;
                    context.SetResult(JobStatus.Cancelled);
                    await UpdateQueueItemAsync(LibrarySyncJobStatus.Queued, createdAt: queueItem.CreatedAt);
                    return Result.Ok();
                }

                await _notifications.TrackLibrarySyncStartedAsync(_libraryId);
                var refresh = await _commandExecutor.Send(
                    new RefreshLibraryMediaCommand(_libraryId, queueItem!.ForceMediaRefresh),
                    cancellationToken
                );
                refreshReturned = true;
                if (refresh.IsSuccess)
                    syncedItemCount = refresh.ValueOrDefault?.MediaCount;
                return refresh.ToResult();
            },
            exception =>
                exception is OperationCanceledException && !cancellationToken.IsCancellationRequested
                    ? new Error(exception.Message).CausedBy(exception)
                    : new ExceptionalError(exception)
        );
        if (!shouldDispatch && result.IsSuccess)
            return;

        LibrarySyncJobStatus status;
        if (result.IsCancelledOrFailed)
        {
            // The command executor converts unexpected exceptions into errors without logging them.
            if (!refreshReturned)
                result.LogIfFailed();
            else if (!result.IsCancelled && !result.HasStatusCode(HttpCodes.Status408RequestTimeout))
            {
                foreach (var error in result.Errors.OfType<IExceptionalError>())
                    _log.Here()
                        .Error(
                            error.Exception,
                            "Unexpected exception returned while syncing library {LibraryId} on server {ServerId}",
                            _libraryId,
                            _serverId
                        );
            }
            if (result.IsCancelled)
            {
                status = LibrarySyncJobStatus.Cancelled;
                context.SetResult(JobStatus.Cancelled, result);
                _telemetry.CaptureErrors(result, TelemetryActivity.LibrarySync);
            }
            else if (result.Has504GatewayTimeoutError())
            {
                isServerOffline = true;
                status = LibrarySyncJobStatus.Queued;
                context.SetResult(JobStatus.Completed, result);
            }
            else
            {
                status = LibrarySyncJobStatus.Failed;
                context.SetResult(JobStatus.Failed, result);
                _telemetry.CaptureErrors(result, TelemetryActivity.LibrarySync);
            }
        }
        else
        {
            status = isServerOffline ? LibrarySyncJobStatus.Queued : LibrarySyncJobStatus.Completed;
            context.SetResult(JobStatus.Completed);
        }

        // A failed admission read cannot establish which processing row this delivery owns.
        if (queueItem is null)
            return;

        // Persist the outcome even when cancellation occurred before media synchronization began.
        // The Quartz job token may already be cancelled, so persist the outcome independently.
        var persistenceResult = await Result.Try(async Task<int> () =>
        {
            var updated = await UpdateQueueItemAsync(
                status,
                queueItem.CreatedAt,
                errorMessage: status == LibrarySyncJobStatus.Failed ? result.Errors.FirstOrDefault()?.Message : null,
                isServerOffline: isServerOffline
            );
            if (status == LibrarySyncJobStatus.Completed && updated == 0)
            {
                context.SetResult(JobStatus.Cancelled);
                // Return only the original, still-processing request to the queue if access was lost.
                await UpdateQueueItemAsync(LibrarySyncJobStatus.Queued, createdAt: queueItem.CreatedAt);
            }
            return updated;
        });
        persistenceResult.LogIfFailed();
        var persisted = persistenceResult.IsSuccess && persistenceResult.Value == 1;
        if (persistenceResult.IsFailed)
        {
            context.SetResult(JobStatus.Failed, persistenceResult);
            _telemetry.CaptureErrors(persistenceResult, TelemetryActivity.LibrarySync);
        }

        if (persisted && status == LibrarySyncJobStatus.Completed)
            await _notifications.TrackLibrarySyncCompletedAsync(_libraryId);
        else if (persisted && status == LibrarySyncJobStatus.Failed)
            await _notifications.TrackLibrarySyncFailedAsync(_libraryId);

        if (
            persisted
            && status
                is (LibrarySyncJobStatus.Completed or LibrarySyncJobStatus.Failed or LibrarySyncJobStatus.Cancelled)
        )
        {
            if (status == LibrarySyncJobStatus.Completed && syncedItemCount.HasValue)
                Activity.Current?.SetTag(TelemetryProperty.Libraries.ItemCount, syncedItemCount.Value);
            _telemetry.LibrarySyncFinished(
                queueItem,
                queueItem.PlexLibrary?.Type,
                queueItem.ForceMediaRefresh,
                status,
                isServerOffline
            );
        }

        // Deliver refresh notifications even when the Quartz job token has been cancelled.
        using var cleanupTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var cleanupToken = cleanupTokenSource.Token;
        var notificationResult = await Result.Try(() =>
            _notificationHubService
                .SendRefreshNotificationAsync([RefreshDataType.PlexLibrary, RefreshDataType.PlexLibrarySyncStatus])
                .WaitAsync(cleanupToken)
        );
        notificationResult.LogIfFailed();
    }

    private async Task<int> UpdateQueueItemAsync(
        LibrarySyncJobStatus status,
        DateTime createdAt,
        string? errorMessage = null,
        bool isServerOffline = false
    )
    {
        var query = _dbContext
            .LibrarySyncJobQueues.IgnoreIsEnabledFilter()
            .Where(x =>
                x.PlexServerId == _serverId
                && x.PlexLibraryId == _libraryId
                && x.CreatedAt == createdAt
                && x.Status == LibrarySyncJobStatus.Processing
            );
        if (status is LibrarySyncJobStatus.Processing or LibrarySyncJobStatus.Completed)
            query = query.WhereCanSync(_dbContext);

        return status switch
        {
            LibrarySyncJobStatus.Queued => await query.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, status)
                        .SetProperty(x => x.StartedAt, (DateTime?)null)
                        .SetProperty(x => x.ErrorMessage, (string?)null)
                        .SetProperty(x => x.IsServerOffline, isServerOffline),
                CancellationToken.None
            ),
            LibrarySyncJobStatus.Processing => await query.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, status)
                        .SetProperty(x => x.StartedAt, DateTime.UtcNow)
                        .SetProperty(x => x.IsServerOffline, false),
                CancellationToken.None
            ),
            LibrarySyncJobStatus.Completed => await query.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, status)
                        .SetProperty(x => x.CompletedAt, DateTime.UtcNow)
                        .SetProperty(x => x.ForceMediaRefresh, false)
                        .SetProperty(x => x.IsServerOffline, false),
                CancellationToken.None
            ),
            LibrarySyncJobStatus.Failed => await query.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, status)
                        .SetProperty(x => x.CompletedAt, DateTime.UtcNow)
                        .SetProperty(x => x.ErrorMessage, errorMessage)
                        .SetProperty(x => x.IsServerOffline, isServerOffline),
                CancellationToken.None
            ),
            LibrarySyncJobStatus.Cancelled => await query.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, status)
                        .SetProperty(x => x.CompletedAt, DateTime.UtcNow)
                        .SetProperty(x => x.ErrorMessage, (string?)null)
                        .SetProperty(x => x.IsServerOffline, false),
                CancellationToken.None
            ),
            _ => 0,
        };
    }
}
