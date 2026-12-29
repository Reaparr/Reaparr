using Autofac.Features.Indexed;
using Microsoft.Extensions.Hosting;

namespace Reaparr.Application;

public sealed record DownloadJobPayload(DownloadTaskKey DownloadTaskKey);

internal sealed class DownloadSupersededError : ExceptionalError
{
    public DownloadSupersededError()
        : base(new OperationCanceledException("Download attempt was superseded.")) { }
}

internal sealed class VerifiedDownload(string fileName, long sizeBytes) : Success("Download verified")
{
    public string FileName { get; } = fileName;
    public long SizeBytes { get; } = sizeBytes;
}

[DisallowConcurrentExecution]
public class DownloadJob : IJob
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IEventPublisher _eventPublisher;
    private readonly IIndex<PlexDownloadClientType, IPlexDownloadClient> _plexDownloadClientFactory;
    private readonly ITelemetry _telemetry;
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly IServerDownloadCalendar _calendar;
    private readonly DownloadAdmission _admission;

    public DownloadJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        IIndex<PlexDownloadClientType, IPlexDownloadClient> plexDownloadClientFactory,
        IHostApplicationLifetime appLifetime,
        IServerDownloadCalendar calendar,
        DownloadAdmission admission,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<DownloadJob>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _eventPublisher = eventPublisher;
        _plexDownloadClientFactory = plexDownloadClientFactory;
        _appLifetime = appLifetime;
        _calendar = calendar;
        _admission = admission;
        _telemetry = telemetry;
    }

    public static JobKey GetJobKey(Guid id) => new($"{nameof(DownloadJob)}_{id}", nameof(DownloadJob));

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(TelemetryActivity.Download, context.GetTelemetryContext());
        var payloadResult = context.GetRequiredPayload<DownloadJobPayload>();
        if (payloadResult.IsFailed)
        {
            context.SetResult(JobStatus.Failed, payloadResult);
            payloadResult.LogError();
            return;
        }

        var downloadTaskKey = payloadResult.Value.DownloadTaskKey;
        DownloadStatus? originalStatus = null;
        Task NotifyFailure(Result failure, DownloadStatus status) =>
            _eventPublisher.PublishAsync(
                new SendNotificationResult(failure)
                {
                    DownloadTask = downloadTaskKey,
                    FailureStatus = status,
                    IsRetry = originalStatus == status,
                },
                cancellationToken
            );

        // Preserve handled outcomes for Quartz listeners while containing unexpected exceptions.
        // https://www.quartz-scheduler.net/documentation/best-practices.html#throwing-exceptions
        var executionResult = await Result.Try(async Task<Result> () =>
        {
            using var execution = await _admission.EnterJobAsync(downloadTaskKey.PlexServerId, cancellationToken);
            _log.Here()
                .Debug(
                    "Executing job: {DownloadJobName} for {DownloadTaskIdName} with id: {DownloadTaskId}",
                    nameof(DownloadJob),
                    nameof(downloadTaskKey),
                    downloadTaskKey
                );

            // Create the multiple download worker tasks which will split up the work
            var downloadTask = await _dbContext.GetDownloadTaskFileAsync(downloadTaskKey, cancellationToken);
            if (downloadTask is null)
            {
                return ResultExtensions.EntityNotFound(nameof(DownloadTaskFileBase), downloadTaskKey.Id).LogError();
            }

            originalStatus = downloadTask.DownloadStatus;
            if (await _calendar.IsHeldAsync(downloadTaskKey.PlexServerId))
                return ResultExtensions.TaskIsCancelled(nameof(DownloadJob));

            if (!downloadTask.IsDownloadable || !CanStartDownload(downloadTask.DownloadStatus))
            {
                return Result
                    .Fail(
                        "DownloadTask {DownloadTaskId} is not authorized to start from status {DownloadStatus}",
                        downloadTaskKey,
                        downloadTask.DownloadStatus
                    )
                    .LogWarning();
            }

            var initialStatus = downloadTask.DownloadStatus;
            var initialRevision = _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id);
            var result = await SetDownloadAndDestination(downloadTask, cancellationToken);
            if (result.IsCancelledOrFailed)
            {
                if (!result.IsCancelled && !cancellationToken.IsCancellationRequested)
                {
                    await FinishClientAsync(
                        initialStatus,
                        initialRevision,
                        result.ToResult(),
                        result.HasError<DownloadDirectoryInvalidPathError>()
                            ? DownloadStatus.Paused
                            : DownloadStatus.StorageError
                    );
                }

                return result.LogIfFailed().ToResult();
            }

            downloadTask = result.Value;

            var clientTypeResult = await _commandExecutor.Send(
                new DeterminePlexDownloadClientCommand(
                    downloadTask.ToKey(),
                    new TranscodeDecisionRequest(downloadTask)
                ),
                cancellationToken
            );
            if (clientTypeResult.IsCancelled)
            {
                clientTypeResult.LogWarning();
                return clientTypeResult.ToResult();
            }

            // Client selection can outlive a pause, stop or window change, even when Plex returns an error.
            if (cancellationToken.IsCancellationRequested || await _calendar.IsHeldAsync(downloadTask.PlexServerId))
                return ResultExtensions.TaskIsCancelled(nameof(DownloadJob));

            var currentStatus = await _dbContext.GetDownloadTaskStatusAsync(downloadTaskKey, cancellationToken);
            if (!CanStartDownload(currentStatus))
            {
                if (clientTypeResult.IsFailed)
                    return clientTypeResult.ToResult();

                return Result
                    .Fail(
                        "DownloadTask {DownloadTaskId} is not authorized to start from status {DownloadStatus}",
                        downloadTaskKey,
                        currentStatus
                    )
                    .LogWarning();
            }

            if (
                currentStatus != initialStatus
                || _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id) != initialRevision
            )
                return Result.Fail(new DownloadSupersededError());

            if (clientTypeResult.IsFailed)
            {
                var failure = clientTypeResult.ToResult();
                var status =
                    failure.HasPlex401UnauthorizedError() ? DownloadStatus.AuthError
                    : failure.Has404NotFoundError() || DashPlexDownloadClient.IsStreamRejected(failure)
                        ? DownloadStatus.SourceUnavailable
                    : failure.IsServerUnreachable() ? DownloadStatus.ServerUnreachable
                    : DownloadStatus.DownloadClientError;
                await FinishClientAsync(initialStatus, initialRevision, failure, status);
                return failure;
            }

            var clientType = clientTypeResult.Value;
            _telemetry.SetDownloadJobContext(downloadTask, clientType);
            _log.Here()
                .Information(
                    "Creating {ClientType} download client for {DownloadTaskFullTitle}",
                    clientType,
                    downloadTask.FullTitle
                );

            // Keep the execution slot through disposal and reconciliation. Only this worker can own Downloading.
            Result? clientResult = null;
            var attempt = await Result.Try(async Task () =>
            {
                await using var client = _plexDownloadClientFactory[clientType];
                clientResult = await RunClientAsync(client, downloadTask, clientType, initialRevision);
            });
            if (attempt.IsSuccess)
                return clientResult!;

            // Disposal failed after the client committed the handoff. Keep the error, not a second job outcome.
            if (clientResult is { IsSuccess: true } && clientResult.Reasons.Any(reason => reason is VerifiedDownload))
            {
                attempt.LogIfFailed();
                if (attempt.Reasons is [ExceptionalError error] && !attempt.IsCancelled)
                    _telemetry.CaptureException(error.Exception, TelemetryActivity.Download);
                return clientResult;
            }

            return await ReconcileClientFailureAsync(attempt);
        });

        _telemetry.CompleteDownloadJob(Activity.Current, executionResult);

        if (executionResult.IsCancelledOrFailed)
        {
            context.SetResult(executionResult.IsCancelled ? JobStatus.Cancelled : JobStatus.Failed, executionResult);
            ResultExtensions.LogIfFailed(executionResult);
            _telemetry.CaptureErrors(executionResult, TelemetryActivity.Download);
        }

        _log.Here()
            .Debug(
                "Exiting job: {DownloadJobName} for {DownloadTaskName} with id: {DownloadTaskId}",
                nameof(DownloadJob),
                nameof(DownloadTaskGeneric),
                downloadTaskKey
            );

        async Task<Result> ReconcileClientFailureAsync(Result failure)
        {
            if (cancellationToken.IsCancellationRequested)
                return failure;

            // A secondary database or notification failure must not replace the client exception in Quartz.
            var cleanup = await Result.Try(async Task () =>
            {
                if (await _dbContext.GetDownloadStatusAsync(downloadTaskKey) != DownloadStatus.Downloading)
                    return;

                await FinishClientAsync(
                    DownloadStatus.Downloading,
                    _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id),
                    failure
                );
            });
            cleanup.LogIfFailed();
            return failure;
        }

        async Task FinishClientAsync(
            DownloadStatus expected,
            long revision,
            Result result,
            DownloadStatus failureStatus = DownloadStatus.DownloadClientError
        )
        {
            var cancelled = result.IsCancelled;
            var status = cancelled
                ? await GetInterruptionStatusAsync(_dbContext, _appLifetime, downloadTaskKey.PlexServerId)
                : failureStatus;
            if (cancellationToken.IsCancellationRequested)
                return;

            var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                downloadTaskKey,
                expected,
                revision,
                status,
                CancellationToken.None,
                cancelled ? null : result
            );
            outcome.LogIfFailed();
            if (
                !cancelled
                && (
                    committed
                    || (
                        expected == status
                        && outcome.IsSuccess
                        && _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id) == revision
                    )
                )
            )
                await NotifyFailure(result, status);
        }

        async Task<Result> RunClientAsync(
            IPlexDownloadClient plexDownloadClient,
            DownloadTaskFileBase downloadTask,
            PlexDownloadClientType clientType,
            long initialRevision
        )
        {
            var started = Stopwatch.GetTimestamp();
            var startResult = await plexDownloadClient.Start(downloadTask.ToKey(), cancellationToken);
            if (startResult.HasError<DownloadSupersededError>())
                return startResult;

            if (startResult.IsCancelled)
            {
                _log.Here()
                    .Information(
                        "{DownloadJobName} with {DownloadTaskIdName}: {DownloadTaskId} has been requested to be stopped",
                        nameof(DownloadJob),
                        nameof(downloadTaskKey),
                        downloadTaskKey
                    );
                // Quartz interruption is owned by the pause/stop/restart command. The cancelled
                // client has already unwound; a second stop could overwrite its terminal state.
                if (!cancellationToken.IsCancellationRequested)
                {
                    var stopped = await plexDownloadClient.StopAsync();
                    if (stopped.HasError<DownloadSupersededError>())
                        return stopped;
                    if (stopped.IsCancelledOrFailed)
                        return await ReconcileClientFailureAsync(stopped.LogIfFailed());

                    // DASH can finish verifying the output while StopAsync drains its completion callback.
                    if (stopped.Reasons.Any(reason => reason is VerifiedDownload))
                        return stopped;

                    var current = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
                    if (current == DownloadStatus.Downloading)
                        await FinishClientAsync(
                            DownloadStatus.Downloading,
                            _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id),
                            startResult
                        );
                    else if (current == downloadTask.DownloadStatus)
                        await FinishClientAsync(downloadTask.DownloadStatus, initialRevision, startResult);
                }
            }
            else if (startResult.IsFailed)
            {
                var failedStatus =
                    startResult.Errors.Any(error => error is PlexPassRequiredError) ? DownloadStatus.PlexPassRequired
                    : startResult.HasPlex401UnauthorizedError()
                    || (
                        clientType == PlexDownloadClientType.Direct
                        && DirectPlexDownloadClient.HasAuthenticationFailure(startResult)
                    )
                        ? DownloadStatus.AuthError
                    : startResult.Has404NotFoundError()
                    || (
                        clientType == PlexDownloadClientType.Dash
                        && DashPlexDownloadClient.IsStreamRejected(startResult)
                    )
                        ? DownloadStatus.SourceUnavailable
                    : startResult.IsServerUnreachable() ? DownloadStatus.ServerUnreachable
                    : DownloadDirectoryAccessDeniedError.IsAccessDenied(startResult) ? DownloadStatus.Paused
                    : startResult.HasError<DownloadDirectoryInvalidPathError>() ? DownloadStatus.Paused
                    : startResult.HasError<DownloadDirectoryStorageError>() || startResult.HasStorageError()
                        ? DownloadStatus.StorageError
                    : DownloadStatus.DownloadClientError;

                if (cancellationToken.IsCancellationRequested)
                    return startResult;

                var persistedStatus = await _dbContext.GetDownloadStatusAsync(downloadTaskKey);
                var canOverwriteInitialStatus =
                    persistedStatus == downloadTask.DownloadStatus
                    && persistedStatus != failedStatus
                    && !(
                        failedStatus == DownloadStatus.DownloadClientError
                        && persistedStatus
                            is DownloadStatus.IntegrityError
                                or DownloadStatus.SourceUnavailable
                                or DownloadStatus.Error
                    )
                    && !(
                        clientType == PlexDownloadClientType.Dash
                        && persistedStatus == DownloadStatus.DownloadClientError
                        && failedStatus == DownloadStatus.StorageError
                        && !startResult.HasError<DownloadDirectoryStorageError>()
                    )
                    && _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id) == initialRevision;
                if (persistedStatus == DownloadStatus.Downloading)
                    await FinishClientAsync(
                        DownloadStatus.Downloading,
                        _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id),
                        startResult,
                        failedStatus
                    );
                else if (canOverwriteInitialStatus)
                    await FinishClientAsync(downloadTask.DownloadStatus, initialRevision, startResult, failedStatus);
                else if (
                    persistedStatus == failedStatus
                    || (
                        persistedStatus is { } status
                        && status is not (DownloadStatus.Queued or DownloadStatus.AutoPaused)
                        && CanStartDownload(status)
                    )
                )
                {
                    // The client may have classified its output more precisely than the worker can.
                    await NotifyFailure(startResult, persistedStatus ?? failedStatus);
                }
            }
            else
            {
                if (
                    _log.IsEnabled(Serilog.Events.LogEventLevel.Information)
                    && startResult.Reasons.OfType<VerifiedDownload>().FirstOrDefault() is { } file
                )
                {
                    var elapsed = Stopwatch.GetElapsedTime(started);
                    var bytes =
                        file.SizeBytes - (clientType == PlexDownloadClientType.Direct ? downloadTask.DataReceived : 0);
                    double? speed = elapsed > TimeSpan.Zero && bytes >= 0 ? bytes / elapsed.TotalSeconds : null;
                    _log.ForContext("EventName", "DownloadFinished")
                        .Here()
                        .Information(
                            "{ClientType} download {DownloadTaskId} ({MediaFileName}) ended with {Outcome}: file size {FileSizeBytes} bytes, duration {DurationMilliseconds} ms, average speed {AverageSpeedBytesPerSecond} bytes per second",
                            clientType,
                            downloadTaskKey.Id,
                            file.FileName,
                            TelemetryOutcome.Succeeded,
                            file.SizeBytes,
                            elapsed.TotalMilliseconds,
                            speed
                        );
                }

                var recovery = await Result.Try(() =>
                    _eventPublisher.PublishAsync(
                        new SendNotificationResult(startResult) { DownloadTask = downloadTaskKey },
                        CancellationToken.None
                    )
                );
                recovery.LogIfFailed();
            }

            return startResult;
        }
    }

    internal static async Task<Result<long>> BeginDownloadAsync(
        IReaparrDbContext db,
        IDownloadTaskUpdateDispatcher dispatcher,
        DownloadTaskFileBase file,
        long revision
    )
    {
        var key = file.ToKey();
        var (committed, outcome) = await dispatcher.TryChangeStatusAsync(
            key,
            file.DownloadStatus,
            revision,
            DownloadStatus.Downloading,
            CancellationToken.None
        );
        if (outcome.IsCancelledOrFailed)
            return outcome.LogIfFailed().ToResult<long>();
        if (committed)
            return Result.Ok(revision + 1);

        // Re-entering Downloading refreshes scheduled limits without a transition.
        if (
            file.DownloadStatus == DownloadStatus.Downloading
            && await db.GetDownloadStatusAsync(key) == DownloadStatus.Downloading
            && dispatcher.GetLifecycleRevision(key.Id) == revision
        )
            return Result.Ok(revision);

        return Result.Fail<long>(new DownloadSupersededError());
    }

    internal static async Task<Result> EndDownloadAsync(
        IReaparrDbContext db,
        IDownloadTaskUpdateDispatcher dispatcher,
        DownloadTaskKey key,
        DownloadStatus expected,
        long revision,
        DownloadStatus status,
        Result result
    )
    {
        var (committed, outcome) = await dispatcher.TryChangeStatusAsync(
            key,
            expected,
            revision,
            status,
            CancellationToken.None,
            result.IsFailed && !result.IsCancelled ? result : null
        );
        outcome.LogIfFailed();
        // A failed follow-up cannot undo a verified handoff. A failed write must never claim one.
        if (committed)
            return result;
        if (outcome.IsCancelledOrFailed)
            return result.IsFailed ? result : outcome;
        if (
            expected == status
            && dispatcher.GetLifecycleRevision(key.Id) == revision
            && await db.GetDownloadStatusAsync(key) == expected
        )
            return result;

        result.LogIfFailed();
        return Result.Fail(new DownloadSupersededError());
    }

    internal static async Task<DownloadStatus> GetInterruptionStatusAsync(
        IReaparrDbContext dbContext,
        IHostApplicationLifetime lifetime,
        int serverId
    ) =>
        lifetime.ApplicationStopping.IsCancellationRequested || await dbContext.IsDownloadsPausedByUser(serverId)
            ? DownloadStatus.AutoPaused
            : DownloadStatus.Paused;

    internal static bool CanStartDownload(DownloadStatus status) =>
        status
            is DownloadStatus.Queued
                or DownloadStatus.AutoPaused
                or DownloadStatus.Error
                or DownloadStatus.ServerUnreachable
                or DownloadStatus.AuthError
                or DownloadStatus.PlexPassRequired
                or DownloadStatus.StorageError
                or DownloadStatus.SourceUnavailable
                or DownloadStatus.DownloadClientError
                or DownloadStatus.IntegrityError;

    private async Task<Result<DownloadTaskFileBase>> SetDownloadAndDestination(
        DownloadTaskFileBase downloadTask,
        CancellationToken cancellationToken
    )
    {
        // Keep a usable staging root pinned to its partial, even if the configured folder changed.
        if (
            !EnsureDownloadDirectoryCommand.IsValidRoot(
                downloadTask.DirectoryMeta.DownloadRootPath,
                OperatingSystem.IsWindows()
            )
        )
        {
            var integration = (
                downloadTask.SonarrIntegrationId,
                downloadTask.RadarrIntegrationId
            ).ToIntegrationIdentity();
            var downloadFolder = await _dbContext.GetDownloadFolder(integration);
            if (!EnsureDownloadDirectoryCommand.IsValidRoot(downloadFolder.DirectoryPath, OperatingSystem.IsWindows()))
                return Result.Fail<DownloadTaskFileBase>(
                    new DownloadDirectoryInvalidPathError(downloadFolder.DirectoryPath)
                );
            downloadTask.DirectoryMeta.DownloadRootPath = downloadFolder.DirectoryPath;
        }

        // A custom destination folder can have been set during creation
        if (string.IsNullOrEmpty(downloadTask.DirectoryMeta.DestinationRootPath))
        {
            FolderPath? destinationFolder = null;
            if (downloadTask.DestinationFolderPathId is not null && downloadTask.DestinationFolderPathId > 0)
            {
                destinationFolder = await _dbContext.FolderPaths.GetAsync(
                    (int)downloadTask.DestinationFolderPathId,
                    cancellationToken
                );
            }

            destinationFolder ??= await _dbContext.GetDestinationFolder(downloadTask.PlexLibraryId);

            if (destinationFolder is null)
                return ResultExtensions.EntityNotFound(nameof(PlexLibrary), downloadTask.PlexLibraryId).LogError();

            downloadTask.DirectoryMeta.DestinationRootPath = destinationFolder.DirectoryPath;
        }

        // A new download can reuse a stopped task's ID, but not the previous move's publication decision.
        downloadTask.DirectoryMeta.MoveDestinationWasAbsent = false;
        if (await _dbContext.UpdateDownloadTaskDirectoryAsync(downloadTask, cancellationToken) == 0)
            return ResultExtensions.TaskIsCancelled(nameof(DownloadJob)).LogWarning();

        return Result.Ok(downloadTask);
    }
}
