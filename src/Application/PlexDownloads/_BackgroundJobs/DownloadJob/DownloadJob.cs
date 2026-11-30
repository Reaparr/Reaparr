using Autofac.Features.Indexed;

namespace Reaparr.Application;

public sealed record DownloadJobPayload(DownloadTaskKey DownloadTaskKey, bool AutomaticResume = false, bool ManualResume = false);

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
    private readonly INotificationIntegration _notificationIntegration;

    public DownloadJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        IIndex<PlexDownloadClientType, IPlexDownloadClient> plexDownloadClientFactory,
        ITelemetry telemetry,
        INotificationIntegration notificationIntegration
    )
    {
        _log = log.ForContext<DownloadJob>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _eventPublisher = eventPublisher;
        _plexDownloadClientFactory = plexDownloadClientFactory;
        _telemetry = telemetry;
        _notificationIntegration = notificationIntegration;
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
                if (!result.IsCancelled && !cancellationToken.IsCancellationRequested
                    && await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                        downloadTaskKey, downloadTask.DownloadStatus, DownloadStatus.StorageError, result.ToResult(), cancellationToken))
                    await PublishFailureAsync(downloadTaskKey, DownloadStatus.StorageError, cancellationToken);
                return result.LogIfFailed().ToResult();
            }

            downloadTask = result.Value;

            var clientTypeResult = await _commandExecutor.Send(
                new DeterminePlexDownloadClientCommand(
                    downloadTask.PlexServerId,
                    downloadTask.ToKey(),
                    $"/library/metadata/{downloadTask.PlexApiRatingKey}"
                ),
                cancellationToken
            );
            if (clientTypeResult.IsCancelled)
            {
                clientTypeResult.LogWarning();
                return clientTypeResult.ToResult();
            }

            if (clientTypeResult.IsFailed)
            {
                if (await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    downloadTaskKey, downloadTask.DownloadStatus, DownloadStatus.DownloadClientError, clientTypeResult.ToResult(), cancellationToken))
                    await PublishFailureAsync(downloadTaskKey, DownloadStatus.DownloadClientError, cancellationToken);
                await _eventPublisher.PublishAsync(
                    new SendNotificationResult(clientTypeResult.ToResult()),
                    cancellationToken
                );
                return clientTypeResult.ToResult();
            }

            var clientType = clientTypeResult.Value;
            _telemetry.SetDownloadJobContext(downloadTask, clientType);
            _log.Here()
                .Information(
                    "Creating {ClientType} download client for {DownloadTaskFullTitle}",
                    clientType,
                    downloadTask.FullTitle
                );

            var currentStatus = await _dbContext.GetDownloadTaskStatusAsync(downloadTaskKey, cancellationToken);
            if (!CanStartDownload(currentStatus))
            {
                return Result
                    .Fail(
                        "DownloadTask {DownloadTaskId} is not authorized to start from status {DownloadStatus}",
                        downloadTaskKey,
                        currentStatus
                    )
                    .LogWarning();
            }

            await using var plexDownloadClient = _plexDownloadClientFactory[clientType];
            var startResult = payloadResult.Value.AutomaticResume
                ? await plexDownloadClient.ResumeAutomaticallyAsync(downloadTaskKey, cancellationToken)
                : payloadResult.Value.ManualResume
                    ? await plexDownloadClient.ResumeManuallyAsync(downloadTaskKey, cancellationToken)
                    : await plexDownloadClient.Start(downloadTaskKey, cancellationToken);

            if (startResult.IsCancelled)
            {
                _log.Here()
                    .Information(
                        "{DownloadJobName} with {DownloadTaskIdName}: {DownloadTaskId} has been requested to be stopped",
                        nameof(DownloadJob),
                        nameof(downloadTaskKey),
                        downloadTaskKey
                    );
                await plexDownloadClient.StopAsync();

                await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                    downloadTaskKey,
                    DownloadStatus.Paused,
                    CancellationToken.None
                );
            }
            else if (startResult.IsFailed)
            {
                var failedStatus =
                    startResult.HasPlex401UnauthorizedError() ? DownloadStatus.AuthError
                    : startResult.Has404NotFoundError() ? DownloadStatus.SourceUnavailable
                    : startResult.IsServerUnreachable() ? DownloadStatus.ServerUnreachable
                    : startResult.HasStorageError() ? DownloadStatus.StorageError
                    : DownloadStatus.DownloadClientError;

                var persistedStatus = await _dbContext.GetDownloadTaskStatusAsync(
                    downloadTask.ToKey(),
                    CancellationToken.None
                );
                if (!cancellationToken.IsCancellationRequested && persistedStatus != failedStatus
                    && await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                        downloadTaskKey, persistedStatus, failedStatus, startResult, CancellationToken.None))
                    await PublishFailureAsync(downloadTaskKey, failedStatus, cancellationToken);
                else if (persistedStatus == failedStatus && persistedStatus != currentStatus)
                    await PublishFailureAsync(downloadTaskKey, failedStatus, cancellationToken);

                await _eventPublisher.PublishAsync(new SendNotificationResult(startResult), cancellationToken);
            }

            return startResult;
        });

        _telemetry.CompleteDownloadJob(Activity.Current, executionResult);

        if (executionResult.IsCancelledOrFailed)
        {
            context.SetResult(executionResult.IsCancelled ? JobStatus.Cancelled : JobStatus.Failed, executionResult);
            executionResult.LogIfFailed();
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

    private async Task PublishFailureAsync(DownloadTaskKey key, DownloadStatus expectedStatus, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        var file = await _dbContext.GetDownloadTaskFileAsync(key, CancellationToken.None);
        if (file is null || file.DownloadStatus != expectedStatus)
            return;

        DownloadNotificationReason? reason = file.DownloadStatus switch
        {
            DownloadStatus.AuthError => DownloadNotificationReason.Authentication,
            DownloadStatus.SourceUnavailable => DownloadNotificationReason.SourceUnavailable,
            DownloadStatus.ServerUnreachable => DownloadNotificationReason.ServerUnreachable,
            DownloadStatus.StorageError => DownloadNotificationReason.Storage,
            DownloadStatus.IntegrityError => DownloadNotificationReason.Integrity,
            DownloadStatus.DownloadClientError => DownloadNotificationReason.DownloadClient,
            DownloadStatus.Error => DownloadNotificationReason.Unknown,
            _ => null,
        };
        if (reason is { } confirmed)
            await _notificationIntegration.TrackDownloadFailedAsync(
                key.Id,
                key.Type,
                file.DownloadStatus,
                file.DataTotal > 0 ? file.DataTotal : null,
                file.DataReceived > 0 ? file.DataReceived : null,
                file.FileName,
                string.IsNullOrEmpty(file.DownloadFilePath) ? null : file.DownloadFilePath,
                confirmed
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
                or DownloadStatus.StorageError
                or DownloadStatus.SourceUnavailable
                or DownloadStatus.DownloadClientError
                or DownloadStatus.IntegrityError;

    private async Task<Result<DownloadTaskFileBase>> SetDownloadAndDestination(
        DownloadTaskFileBase downloadTask,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(downloadTask.DirectoryMeta.DownloadRootPath))
        {
            var integration = (
                downloadTask.SonarrIntegrationId,
                downloadTask.RadarrIntegrationId
            ).ToIntegrationIdentity();
            var downloadFolder = await _dbContext.GetDownloadFolder(integration);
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
            case DownloadTaskType.PhotoImage:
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
