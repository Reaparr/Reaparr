namespace Reaparr.Application;

public sealed record MoveDownloadFileJobPayload(
    DownloadTaskKey DownloadTaskKey,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long? ResumeRevision = null
);

[DisallowConcurrentExecution]
public class MoveDownloadFileJob : IJob
{
    internal const string RetryCountKey = "MoveRetryCount";
    internal const int MaxRetryCount = 5;

    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;
    private readonly IEventPublisher _eventPublisher;
    private readonly ITelemetry _telemetry;

    public MoveDownloadFileJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IMoveDownloadFileQueue moveDownloadFileQueue,
        IEventPublisher eventPublisher,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<MoveDownloadFileJob>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _moveDownloadFileQueue = moveDownloadFileQueue;
        _eventPublisher = eventPublisher;
        _telemetry = telemetry;
    }

    public static JobKey GetJobKey(Guid id) => new($"{nameof(MoveDownloadFileJob)}_{id}", nameof(MoveDownloadFileJob));

    private static int GetRetryCount(IJobExecutionContext context)
    {
        if (
            !context.MergedJobDataMap.TryGetValue(RetryCountKey, out var value)
            || !int.TryParse(value?.ToString(), out var retryCount)
        )
            return 0;

        return Math.Max(retryCount, 0);
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(
            TelemetryActivity.MoveDownloadJob,
            context.GetTelemetryContext()
        );
        var ct = cancellationToken;
        var payloadResult = context.GetRequiredPayload<MoveDownloadFileJobPayload>();
        if (payloadResult.IsSuccess && payloadResult.Value.DownloadTaskKey is not { IsValid: true })
            payloadResult.WithError("Missing or invalid move download task key");
        if (payloadResult.IsFailed)
        {
            context.SetResult(JobStatus.Failed, payloadResult);
            payloadResult.LogError();
            await QueueNextAsync(null);
            return;
        }

        // Jobs should swallow exceptions as otherwise Quartz will keep re-executing it
        // https://www.quartz-scheduler.net/documentation/best-practices.html#throwing-exceptions
        var downloadTaskKey = payloadResult.Value.DownloadTaskKey;
        var retryCount = GetRetryCount(context);
        _telemetry.SetMoveDownloadJobContext(downloadTaskKey, retryCount);
        var captureTerminalException = true;

        async Task NotifyMoveAsync(Result result)
        {
            var delivery = await Result.Try(() =>
                _eventPublisher.PublishAsync(
                    new SendNotificationResult(result)
                    {
                        DownloadTask = downloadTaskKey,
                        FailureStatus = result.IsFailed ? DownloadStatus.MoveError : null,
                    },
                    CancellationToken.None
                )
            );
            delivery.LogIfFailed();
        }

        async Task QueueNextAsync(Guid? executingFileId)
        {
            // An individual job cancellation must not cancel continuation of unrelated waiting moves.
            // The queue itself refuses new work once host shutdown begins.
            var queueResult = await Result.Try(() =>
                _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(CancellationToken.None, executingFileId)
            );
            queueResult.LogIfFailed();
        }
        var executionResult = await Result.Try(async Task<Result> () =>
        {
            _log.Here()
                .Information(
                    "Executing job: {NameOfMoveDownloadJob} for {NameOfFileTaskId} with id: {FileTaskId}",
                    nameof(MoveDownloadFileJob),
                    nameof(downloadTaskKey),
                    downloadTaskKey.Id
                );

            var currentTask = await _dbContext.GetDownloadTaskFileAsync(downloadTaskKey, ct);
            if (currentTask is null)
            {
                ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogWarning();
                return Result.Ok();
            }

            // A pause can win after queue selection. Retries reuse the job payload, not the user's resume intent.
            var canMove = currentTask.DownloadStatus switch
            {
                DownloadStatus.MovePaused => retryCount == 0
                    && payloadResult.Value.ResumeRevision is { } revision
                    && _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id) == revision,
                DownloadStatus.DownloadFinished
                or DownloadStatus.AutoMovePaused
                or DownloadStatus.MoveError
                or DownloadStatus.MoveFinished => true,
                _ => false,
            };
            if (!canMove)
            {
                _log.Here()
                    .Warning(
                        "Skipping move job for {DownloadTaskKey} because status {DownloadStatus} is not authorized to move",
                        downloadTaskKey,
                        currentTask.DownloadStatus
                    );
                return Result.Ok();
            }

            var moveResult = await _commandExecutor.Send(
                new MoveDownloadFileFromFileTaskCommand(downloadTaskKey)
                {
                    ExpectedStatus = currentTask.DownloadStatus,
                    DeferFailureNotification = true,
                    ResumeRevision =
                        currentTask.DownloadStatus == DownloadStatus.MovePaused
                            ? payloadResult.Value.ResumeRevision
                            : null,
                },
                ct
            );

            if (moveResult.IsCancelled)
            {
                _log.Here()
                    .Warning(
                        "{NameOfMoveDownloadJob} for {NameOfFileTaskId} with id: {FileTaskId} was cancelled",
                        nameof(MoveDownloadFileJob),
                        nameof(downloadTaskKey),
                        downloadTaskKey.Id
                    );
                return moveResult.ToResult();
            }

            if (moveResult.IsFailed)
            {
                _log.Here().Error("Failed to move all files for {DownloadTaskKey}", downloadTaskKey);
                var failure = moveResult.ToResult();
                // Keep MoveError for manual restart once the filesystem permissions are corrected.
                if (retryCount >= MaxRetryCount || DownloadDirectoryAccessDeniedError.IsAccessDenied(failure))
                {
                    await NotifyMoveAsync(failure);
                    return failure;
                }

                // The current key is still executing. A separate one-shot trigger survives this firing
                // and Quartz's non-concurrency guard holds it until this execution has been released.
                var nextRetryCount = retryCount + 1;
                var retryResult = await Result.Try(async Task () =>
                {
                    var jobKey = GetJobKey(downloadTaskKey.Id);
                    var triggerKey = new TriggerKey($"{jobKey.Name}_Retry_{context.FireInstanceId}", jobKey.Group);
                    if (await context.Scheduler.Exists(triggerKey, ct))
                        return;

                    var retryTrigger = TriggerBuilder
                        .Create()
                        .WithIdentity(triggerKey)
                        .ForJob(jobKey)
                        .UsingJobData(RetryCountKey, nextRetryCount)
                        .StartAt(DateTimeOffset.UtcNow.AddMinutes(1))
                        .WithSimpleSchedule(x => x.WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow))
                        .Build();
                    await context.Scheduler.ScheduleJob(retryTrigger, cancellationToken: ct);
                });
                retryResult.LogIfFailed();
                if (retryResult.IsFailed && !retryResult.IsCancelled)
                    await NotifyMoveAsync(failure);
                _telemetry.CaptureErrors(retryResult, TelemetryActivity.MoveDownloadJob);
                captureTerminalException = false;
                return failure;
            }

            // A server or library may have been disabled mid-move; check status without IsEnabled joins.
            var finalStatus = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
            if (finalStatus is null)
            {
                return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogError();
            }

            if (finalStatus is DownloadStatus.MoveFinished)
            {
                var output = moveResult.Value;
                var (committed, completionResult) = await _downloadTaskUpdateDispatcher.OnFileMovedAsync(
                    downloadTaskKey,
                    output.FilePath,
                    output.FinalBytes
                );
                if (!committed)
                    return completionResult;

                if (
                    await _dbContext.Notifications.AnyAsync(
                        x =>
                            x.PlexServerId == downloadTaskKey.PlexServerId
                            && x.FailureStatus == DownloadStatus.MoveError,
                        CancellationToken.None
                    )
                )
                    await NotifyMoveAsync(Result.Ok());

                // Clean up the Download task folders
                var cleanupResult = await _commandExecutor.Send(
                    new CleanUpDownloadTaskFoldersCommand(downloadTaskKey),
                    CancellationToken.None
                );
                if (completionResult.IsCancelled || cleanupResult.IsCancelled)
                {
                    _log.Here()
                        .Warning(
                            "{JobName} for {DownloadTaskKey} was cancelled",
                            nameof(MoveDownloadFileJob),
                            downloadTaskKey
                        );
                    // Merging a cancellation would mask the other operation's failure.
                    var other = cleanupResult.IsCancelled ? completionResult : cleanupResult;
                    if (other.IsFailed && !other.IsCancelled)
                        return other;

                    return completionResult.IsCancelled ? completionResult : cleanupResult;
                }

                if (completionResult.IsFailed)
                    return Result.Merge(completionResult, cleanupResult);
                if (cleanupResult.IsFailed)
                {
                    cleanupResult.LogError();
                    return cleanupResult;
                }
            }

            return Result.Ok();
        });

        _telemetry.CompleteDownloadJob(Activity.Current, executionResult);

        if (executionResult.IsCancelled)
        {
            context.SetResult(JobStatus.Cancelled, executionResult);
            executionResult.LogWarning();
        }
        else if (executionResult.IsFailed)
        {
            context.SetResult(JobStatus.Failed, executionResult);
            _log.Here()
                .Error(
                    "Unexpected error in {JobName} for {DownloadTaskKey}",
                    nameof(MoveDownloadFileJob),
                    downloadTaskKey
                );

            executionResult.LogError();
            if (captureTerminalException)
                _telemetry.CaptureErrors(executionResult, TelemetryActivity.MoveDownloadJob);
        }

        await QueueNextAsync(downloadTaskKey.Id);
    }
}
