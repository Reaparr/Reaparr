using Autofac.Features.Indexed;
using Microsoft.Extensions.Hosting;

namespace Reaparr.Application;

public sealed record DownloadJobPayload(DownloadTaskKey DownloadTaskKey);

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
    private readonly IServerSettingsModule _serverSettings;
    private readonly TimeProvider _timeProvider;

    public DownloadJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        IIndex<PlexDownloadClientType, IPlexDownloadClient> plexDownloadClientFactory,
        IHostApplicationLifetime appLifetime,
        IServerSettingsModule serverSettings,
        TimeProvider timeProvider,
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
        _serverSettings = serverSettings;
        _timeProvider = timeProvider;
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

        // Preserve handled outcomes for Quartz listeners while containing unexpected exceptions.
        // https://www.quartz-scheduler.net/documentation/best-practices.html#throwing-exceptions
        var executionResult = await Result.Try(async Task<Result> () =>
        {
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

            if (
                await ServerDownloadCalendar.IsHeldAsync(
                    _dbContext,
                    _serverSettings,
                    _timeProvider,
                    downloadTaskKey.PlexServerId
                )
            )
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

            var result = await SetDownloadAndDestination(downloadTask, cancellationToken);
            if (result.IsCancelledOrFailed)
            {
                if (!result.IsCancelled && !cancellationToken.IsCancellationRequested)
                {
                    await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                        downloadTaskKey,
                        result.HasError<DownloadDirectoryInvalidPathError>()
                            ? DownloadStatus.Paused
                            : DownloadStatus.StorageError,
                        result.ToResult(),
                        cancellationToken
                    );
                    await _eventPublisher.PublishAsync(
                        new SendNotificationResult(result.ToResult()),
                        cancellationToken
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
            if (
                cancellationToken.IsCancellationRequested
                || await ServerDownloadCalendar.IsHeldAsync(
                    _dbContext,
                    _serverSettings,
                    _timeProvider,
                    downloadTask.PlexServerId
                )
            )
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

            if (clientTypeResult.IsFailed)
            {
                var failure = clientTypeResult.ToResult();
                var status =
                    failure.Has404NotFoundError() || DashPlexDownloadClient.IsStreamRejected(failure)
                        ? DownloadStatus.SourceUnavailable
                        : DownloadStatus.DownloadClientError;
                await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                    downloadTask.ToKey(),
                    status,
                    failure,
                    cancellationToken
                );
                await _eventPublisher.PublishAsync(new SendNotificationResult(failure), cancellationToken);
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

            await using var plexDownloadClient = _plexDownloadClientFactory[clientType];
            var started = Stopwatch.GetTimestamp();
            var startResult = await plexDownloadClient.Start(downloadTask.ToKey(), cancellationToken);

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
                    if (stopped.IsCancelledOrFailed)
                        return stopped.LogIfFailed();

                    await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                        downloadTaskKey,
                        _appLifetime.ApplicationStopping.IsCancellationRequested
                            ? DownloadStatus.AutoPaused
                            : DownloadStatus.Paused,
                        CancellationToken.None
                    );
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

                var persistedStatus = await _dbContext.GetDownloadTaskStatusAsync(
                    downloadTask.ToKey(),
                    CancellationToken.None
                );
                if (persistedStatus != failedStatus)
                {
                    await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                        downloadTask.ToKey(),
                        failedStatus,
                        startResult,
                        CancellationToken.None
                    );
                }

                await _eventPublisher.PublishAsync(new SendNotificationResult(startResult), cancellationToken);
            }
            else if (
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

            return startResult;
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
    }

    private static bool CanStartDownload(DownloadStatus status) =>
        status
            is DownloadStatus.Queued
                or DownloadStatus.AutoPaused
                or DownloadStatus.Restarting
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
        if (!downloadTask.DirectoryMeta.DownloadRootPath.IsValidDownloadRoot())
        {
            var integration = (
                downloadTask.SonarrIntegrationId,
                downloadTask.RadarrIntegrationId
            ).ToIntegrationIdentity();
            var downloadFolder = await _dbContext.GetDownloadFolder(integration);
            if (!downloadFolder.DirectoryPath.IsValidDownloadRoot())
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

        switch (downloadTask.DownloadTaskType)
        {
            case DownloadTaskType.MovieData:
                await _dbContext
                    .DownloadTaskMovieFile.Where(x => x.Id == downloadTask.Id)
                    .ExecuteUpdateAsync(
                        p => p.SetProperty(x => x.DirectoryMeta, downloadTask.DirectoryMeta),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.EpisodeData:
                await _dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == downloadTask.Id)
                    .ExecuteUpdateAsync(
                        p => p.SetProperty(x => x.DirectoryMeta, downloadTask.DirectoryMeta),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.PhotoAsset:
                await _dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == downloadTask.Id)
                    .ExecuteUpdateAsync(
                        p => p.SetProperty(x => x.DirectoryMeta, downloadTask.DirectoryMeta),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.MusicTrackData:
                await _dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == downloadTask.Id)
                    .ExecuteUpdateAsync(
                        p => p.SetProperty(x => x.DirectoryMeta, downloadTask.DirectoryMeta),
                        cancellationToken
                    );
                break;
            case DownloadTaskType.OtherVideoData:
                await _dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.Id == downloadTask.Id)
                    .ExecuteUpdateAsync(
                        p => p.SetProperty(x => x.DirectoryMeta, downloadTask.DirectoryMeta),
                        cancellationToken
                    );
                break;
            default:
                return Result.Fail(
                    "DownloadTaskType {DownloadTaskType} is not supported",
                    downloadTask.DownloadTaskType
                );
        }

        return Result.Ok(downloadTask);
    }
}
