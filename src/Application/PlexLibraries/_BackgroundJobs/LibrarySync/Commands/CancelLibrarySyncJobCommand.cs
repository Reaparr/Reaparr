namespace Reaparr.Application;

public record CancelLibrarySyncJobCommand(int PlexLibraryId, bool UserInitiated = false) : ICommand<Result>
{
    public DateTime? ExpectedCreatedAt { get; init; }
}

public class CancelLibrarySyncJobCommandValidator : AbstractValidator<CancelLibrarySyncJobCommand>
{
    public CancelLibrarySyncJobCommandValidator()
    {
        RuleFor(x => x.PlexLibraryId).GreaterThan(0);
    }
}

public class CancelLibrarySyncJobCommandHandler : ICommandHandler<CancelLibrarySyncJobCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;
    private readonly INotificationHubService _notificationHubService;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public CancelLibrarySyncJobCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IScheduler scheduler,
        INotificationHubService notificationHubService,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<CancelLibrarySyncJobCommandHandler>();
        _dbContext = dbContext;
        _scheduler = scheduler;
        _notificationHubService = notificationHubService;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public async Task<Result> ExecuteAsync(CancelLibrarySyncJobCommand command, CancellationToken cancellationToken)
    {
        var plexLibraryId = command.PlexLibraryId;

        var queueItem = await _dbContext
            .LibrarySyncJobQueues.Where(x => x.PlexLibraryId == plexLibraryId)
            .FirstOrDefaultAsync(cancellationToken);

        if (queueItem is null)
        {
            _log.Here()
                .Warning(
                    "No library sync queue item found for library {PlexLibraryId}, nothing to cancel",
                    plexLibraryId
                );
            _telemetry.LibrarySyncCancellationProcessed(plexLibraryId, Result.Ok(), false, noOp: true);
            return Result.Ok();
        }

        // A retry can outlive its admission.
        if (command.ExpectedCreatedAt is { } expected && queueItem.CreatedAt != expected)
        {
            _telemetry.LibrarySyncCancellationProcessed(queueItem, Result.Ok(), false, queueItem.Status, noOp: true);
            return Result.Ok();
        }

        if (IsTerminalStatus(queueItem.Status))
        {
            if (queueItem.Status == LibrarySyncJobStatus.Cancelled && queueItem.ResumePending)
                await ClearPendingResumeAsync(queueItem);

            _log.Here()
                .Warning(
                    "Library sync job for library {PlexLibraryId} has status {Status}, nothing to cancel",
                    plexLibraryId,
                    queueItem.Status
                );
            _telemetry.LibrarySyncCancellationProcessed(queueItem, Result.Ok(), false, queueItem.Status, noOp: true);
            return Result.Ok();
        }

        var serverId = queueItem.PlexServerId;
        var createdAt = queueItem.CreatedAt;
        var jobKey = LibrarySyncJob.GetJobKey(serverId, plexLibraryId, createdAt);

        var deleted = false;
        var interrupted = await _scheduler.Interrupt(jobKey, cancellationToken);
        if (interrupted)
        {
            _log.Here()
                .Information(
                    "Interrupted running library sync job for server {ServerId}, library {PlexLibraryId}",
                    serverId,
                    plexLibraryId
                );
        }
        else
            deleted = await _scheduler.DeleteJob(jobKey, cancellationToken);

        // Once the trigger is gone, a disconnected caller must not strand the processing claim.
        using var deletionCleanup = deleted ? new CancellationTokenSource(TimeSpan.FromSeconds(30)) : null;
        var completionToken = deletionCleanup?.Token ?? cancellationToken;
        // Deleting a scheduled job does not interrupt an execution that started in the meantime.
        if (!interrupted)
            interrupted = await _scheduler.Interrupt(jobKey, completionToken);

        var completionResult = await _scheduler.AwaitJobCompletion(jobKey, completionToken);
        if (completionResult.IsCancelledOrFailed)
        {
            _telemetry.LibrarySyncCancellationProcessed(queueItem, completionResult, interrupted);
            return completionResult.LogIfFailed();
        }
        // A full refresh can promote a queued request without changing its admission timestamp.
        var cancelQueuedRequest = command.UserInitiated && queueItem.Status == LibrarySyncJobStatus.Queued;
        // The dispatcher may have claimed this admission before we deleted its pending trigger.
        // Without evidence of the claim, leave a later execution alone.
        var canReconcileProcessing = queueItem.Status == LibrarySyncJobStatus.Processing || interrupted || deleted;
        var cancelled = await _dbContext
            .LibrarySyncJobQueues.Where(x =>
                x.PlexServerId == serverId && x.PlexLibraryId == plexLibraryId && x.CreatedAt == createdAt
            )
            .Where(x =>
                (
                    x.Status == LibrarySyncJobStatus.Queued
                    && (!cancelQueuedRequest || x.ForceMediaRefresh == queueItem.ForceMediaRefresh)
                ) || (canReconcileProcessing && x.Status == LibrarySyncJobStatus.Processing)
            )
            .ExecuteUpdateAsync(
                s =>
                {
                    s.SetProperty(x => x.Status, LibrarySyncJobStatus.Cancelled)
                        .SetProperty(x => x.CompletedAt, DateTime.UtcNow)
                        .SetProperty(x => x.ErrorMessage, (string?)null)
                        .SetProperty(x => x.IsServerOffline, false)
                        .SetProperty(x => x.ResumePending, false);

                    // A suspended or already started reset must still run on retry. Check for a claim during the wait.
                    if (cancelQueuedRequest && queueItem.ForceMediaRefresh)
                        s.SetProperty(
                            x => x.ForceMediaRefresh,
                            x => x.Status != LibrarySyncJobStatus.Queued && x.ForceMediaRefresh
                        );
                },
                cancellationToken: CancellationToken.None
            );
        if (cancelled != 1)
        {
            var currentStatus = await _dbContext
                .LibrarySyncJobQueues.Where(x => x.PlexServerId == serverId && x.PlexLibraryId == plexLibraryId)
                .Select(x => x.Status)
                .FirstOrDefaultAsync(CancellationToken.None);
            if (IsTerminalStatus(currentStatus))
            {
                if (currentStatus == LibrarySyncJobStatus.Cancelled)
                    await ClearPendingResumeAsync(queueItem);

                _log.Here()
                    .Information(
                        "Library sync job for library {PlexLibraryId} changed to terminal status {Status} while cancelling",
                        plexLibraryId,
                        currentStatus
                    );
                _telemetry.LibrarySyncCancellationProcessed(
                    queueItem,
                    Result.Ok(),
                    interrupted,
                    currentStatus,
                    noOp: true
                );
                return Result.Ok();
            }

            var failure = Result
                .Fail("Library sync job for library {PlexLibraryId} changed state while cancelling", plexLibraryId)
                .LogError();
            _telemetry.LibrarySyncCancellationProcessed(queueItem, failure, interrupted, currentStatus);
            return failure;
        }

        _telemetry.LibrarySyncCancellationProcessed(
            queueItem,
            Result.Ok(),
            interrupted,
            LibrarySyncJobStatus.Cancelled
        );

        _log.Here()
            .Information(
                "Cancelled library sync job for server {ServerId}, library {PlexLibraryId}",
                serverId,
                plexLibraryId
            );

        using var cleanupTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var cleanupToken = cleanupTokenSource.Token;
        var dispatchResult = await Result.Try(() =>
            _commandExecutor.Send(new CheckQueuedPlexLibraryToSyncCommand(), cleanupToken)
        );
        dispatchResult.LogIfFailed();

        var notificationResult = await Result.Try(() =>
            _notificationHubService
                .SendRefreshNotificationAsync([RefreshDataType.PlexLibrarySyncStatus])
                .WaitAsync(cleanupToken)
        );
        notificationResult.LogIfFailed();

        return Result.Ok();
    }

    // A repeat cancellation withdraws the deferred restart, not the history or a successor's grant.
    private Task<int> ClearPendingResumeAsync(LibrarySyncJobQueue item) =>
        _dbContext
            .LibrarySyncJobQueues.Where(x =>
                x.PlexServerId == item.PlexServerId
                && x.PlexLibraryId == item.PlexLibraryId
                && x.CreatedAt == item.CreatedAt
                && x.Status == LibrarySyncJobStatus.Cancelled
                && x.ResumePending
            )
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ResumePending, false), CancellationToken.None);

    private static bool IsTerminalStatus(LibrarySyncJobStatus status) =>
        status is LibrarySyncJobStatus.Completed or LibrarySyncJobStatus.Cancelled or LibrarySyncJobStatus.Failed;
}
