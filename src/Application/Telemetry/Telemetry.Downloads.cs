namespace Reaparr.Application;

public sealed partial class Telemetry
{
    /// <inheritdoc/>
    public void DownloadPreviewFinished(
        DownloadPreviewRequest request,
        ResultBase result,
        (int Count, long TotalSize, int TotalChildren) report
    )
    {
        CaptureErrors(result, TelemetryActivity.DownloadPreview);

        var properties = new Dictionary<string, object>
        {
            [TelemetryProperty.Outcome] = Outcome(result, result.IsSuccess && report.Count == 0),
            [TelemetryProperty.Downloads.SelectedCount] = request.DownloadMedias.Sum(x => x.MediaIds.Count),
            [TelemetryProperty.Downloads.SelectionCount] = request.DownloadMedias.Count,
            [TelemetryProperty.Downloads.SelectedMediaTypes] = request
                .DownloadMedias.Select(x => x.Type.ToString())
                .Distinct()
                .Order()
                .ToArray(),
            [TelemetryProperty.Downloads.IsCustomDestination] = !string.IsNullOrEmpty(
                request.CustomDestinationFolderPath
            ),
        };

        if (request.DestinationFolderPathId is { } destinationFolderPathId)
            properties[TelemetryProperty.Downloads.DestinationFolderPathId] = destinationFolderPathId;

        if (result.IsSuccess)
        {
            properties[TelemetryProperty.Downloads.PreviewCount] = report.Count;
            properties[TelemetryProperty.Downloads.PreviewTotalSize] = report.TotalSize;
            properties[TelemetryProperty.Downloads.PreviewTotalChildren] = report.TotalChildren;
        }

        _ = Capture(TelemetryEvent.DownloadPreviewFinished, properties);
    }

    /// <inheritdoc/>
    public void DownloadCreationProcessed(
        CreateDownloadTasksRequest request,
        Result<DownloadTaskCreationReport> result,
        string origin
    )
    {
        if (!IsEnabled)
            return;

        var surface = origin switch
        {
            "overview" or "search" or "details" or "library_comparison" or "photos" or "music" => origin,
            _ => "unknown",
        };
        var properties = new Dictionary<string, object>
        {
            [TelemetryProperty.Downloads.DownloadOrigin] = surface,
            [TelemetryProperty.Outcome] = Outcome(result, result.IsSuccess && result.Value.Total == 0),
            [TelemetryProperty.Downloads.SelectedCount] = request.DownloadMedias.Sum(x => x.MediaIds.Count),
            [TelemetryProperty.Downloads.SelectionCount] = request.DownloadMedias.Count,
            [TelemetryProperty.Downloads.SelectedMediaTypes] = request
                .DownloadMedias.Select(x => x.Type.ToString())
                .Distinct()
                .Order()
                .ToArray(),
        };

        if (result.IsSuccess)
        {
            var report = result.Value;
            properties[TelemetryProperty.Downloads.CreatedTotal] = report.Total;
            properties[TelemetryProperty.Downloads.RootTaskCount] = report.RootTaskIds.Length;
            if (report.RootTaskIds.Length == 1)
                properties[TelemetryProperty.TaskId] = report.RootTaskIds[0];
            properties[TelemetryProperty.Downloads.CreatedReport] = new Dictionary<string, object>
            {
                [TelemetryProperty.Downloads.Movies] = report.Movies,
                [TelemetryProperty.Downloads.TvShows] = report.TvShows,
                [TelemetryProperty.Downloads.Seasons] = report.Seasons,
                [TelemetryProperty.Downloads.Episodes] = report.Episodes,
                [TelemetryProperty.Downloads.PhotoFolders] = report.PhotoFolders,
                [TelemetryProperty.Downloads.PhotoImages] = report.PhotoImages,
                [TelemetryProperty.Downloads.MusicArtists] = report.MusicArtists,
                [TelemetryProperty.Downloads.MusicAlbums] = report.MusicAlbums,
                [TelemetryProperty.Downloads.MusicTracks] = report.MusicTracks,
                [TelemetryProperty.Downloads.OtherVideos] = report.OtherVideos,
            };
        }

        _ = Capture(TelemetryEvent.DownloadCreationProcessed, properties);

        // Single-root creation already carries the join key. Bulk requests stay one creation event.
        if (result.IsSuccess && result.Value.RootTaskIds.Length > 1 && surface != "unknown")
        {
            foreach (var rootId in result.Value.RootTaskIds)
                Capture(
                    TelemetryEvent.DownloadRootAttributed,
                    new Dictionary<string, object>
                    {
                        [TelemetryProperty.TaskId] = rootId,
                        [TelemetryProperty.Downloads.DownloadOrigin] = surface,
                    }
                );
        }
    }

    /// <inheritdoc/>
    public void DownloadControlProcessed(
        TelemetryAction action,
        Guid downloadTaskId,
        ResultBase result,
        bool deleteFiles = false
    )
    {
        var properties = new Dictionary<string, object>
        {
            [TelemetryProperty.Action] = action.ToString(),
            [TelemetryProperty.TaskId] = downloadTaskId,
            [TelemetryProperty.Outcome] = Outcome(result),
        };

        if (deleteFiles)
            properties[TelemetryProperty.DeleteFiles] = true;

        _ = Capture(TelemetryEvent.DownloadControlProcessed, properties);
    }

    /// <inheritdoc/>
    public void DownloadDeletionProcessed(
        IReadOnlyCollection<Guid> requestedTaskIds,
        IReadOnlyCollection<DownloadTaskKey> taskKeys,
        ResultBase result
    )
    {
        var properties = ToTaskSelectionProperties(requestedTaskIds, taskKeys);
        properties[TelemetryProperty.DeleteFiles] = true;
        properties[TelemetryProperty.Outcome] = Outcome(result, taskKeys.Count == 0);

        _ = Capture(TelemetryEvent.DownloadDeletionProcessed, properties);
    }

    /// <inheritdoc/>
    public void CompletedDownloadsCleared(
        IReadOnlyCollection<Guid> requestedTaskIds,
        IReadOnlyCollection<DownloadTaskKey> taskKeys,
        Result<int> result
    )
    {
        var properties = ToTaskSelectionProperties(requestedTaskIds, taskKeys);
        properties[TelemetryProperty.Scope] = nameof(TelemetryScope.Selection);
        properties[TelemetryProperty.Outcome] = Outcome(result, result.IsSuccess && result.Value == 0);

        if (result.IsSuccess)
            properties[TelemetryProperty.MatchedCount] = result.Value;

        _ = Capture(TelemetryEvent.CompletedDownloadsCleared, properties);
    }

    /// <inheritdoc/>
    public void CompletedDownloadsCleared(int plexServerId, Result<int> result)
    {
        var properties = new Dictionary<string, object>
        {
            [TelemetryProperty.Scope] = nameof(TelemetryScope.Server),
            [TelemetryProperty.ServerId] = plexServerId,
            [TelemetryProperty.Outcome] = Outcome(result, result.IsSuccess && result.Value == 0),
        };

        if (result.IsSuccess)
            properties[TelemetryProperty.MatchedCount] = result.Value;

        _ = Capture(TelemetryEvent.CompletedDownloadsCleared, properties);
    }

    /// <inheritdoc/>
    public void DownloadLogsCleared(DownloadTaskKey taskKey, Result<int> result)
    {
        var properties = ToTaskKeyProperties(taskKey);
        properties[TelemetryProperty.Outcome] = Outcome(result, result.IsSuccess && result.Value == 0);

        if (result.IsSuccess)
            properties[TelemetryProperty.DeletedCount] = result.Value;

        _ = Capture(TelemetryEvent.DownloadLogsCleared, properties);
    }

    /// <inheritdoc/>
    public void DownloadLifecycleChanged(
        DownloadTaskKey rootTaskKey,
        DownloadStatus status,
        DateTime createdAt,
        IntegrationIdentity? integrationIdentity,
        DateTime observedAt
    )
    {
        var properties = ToTaskKeyProperties(rootTaskKey);
        properties[TelemetryProperty.Status] = status.ToString();
        properties[TelemetryProperty.CreatedAt] = createdAt;
        var downloadSource = integrationIdentity?.Type.ToString() ?? "Manual";
        properties[TelemetryProperty.Downloads.DownloadSource] = downloadSource;
        if (integrationIdentity is not null)
        {
            properties[TelemetryProperty.IntegrationId] = integrationIdentity.Id;
            properties[TelemetryProperty.Provider] = downloadSource;
        }
        if (status == DownloadStatus.Completed)
        {
            properties[TelemetryProperty.Outcome] = nameof(TelemetryOutcome.Succeeded);
            // Includes queueing, pauses and retries since root creation; this is not active transfer time.
            properties[TelemetryProperty.Downloads.CompletionElapsedMilliseconds] = (
                observedAt - createdAt
            ).TotalMilliseconds;
        }
        else if (
            status
            is DownloadStatus.Error
                or DownloadStatus.ServerUnreachable
                or DownloadStatus.AuthError
                or DownloadStatus.PlexPassRequired
                or DownloadStatus.StorageError
                or DownloadStatus.SourceUnavailable
                or DownloadStatus.DownloadClientError
                or DownloadStatus.IntegrityError
                or DownloadStatus.MoveError
        )
        {
            // This labels the transition, not the eventual outcome of a root that can be retried.
            properties[TelemetryProperty.Outcome] = nameof(TelemetryOutcome.Failed);
            properties[TelemetryProperty.Downloads.FailureReason] = properties[TelemetryProperty.Status];
        }
        _ = Capture(TelemetryEvent.DownloadLifecycleChanged, properties);
    }

    /// <inheritdoc/>
    public Activity? StartDirectDownload(DownloadTaskFileBase downloadTask, int segments) =>
        StartActivityCore(
            TelemetryActivity.DirectDownload,
            tags: new Dictionary<string, object?>
            {
                [TelemetryProperty.TaskId] = downloadTask.Id,
                [TelemetryProperty.Downloads.TaskType] = downloadTask.DownloadTaskType.ToString(),
                [TelemetryProperty.ServerId] = downloadTask.PlexServerId,
                [TelemetryProperty.LibraryId] = downloadTask.PlexLibraryId,
                [TelemetryProperty.Downloads.Client] = nameof(PlexDownloadClientType.Direct),
                [TelemetryProperty.Downloads.Source] = nameof(PlexDownloadClientType.Direct),
                [TelemetryProperty.Downloads.SegmentsTag] = segments,
            }
        );

    /// <inheritdoc/>
    public Activity? StartDirectDownloadAttempt(
        DownloadTaskFileBase downloadTask,
        int attempt,
        int configuredSegments,
        int segments,
        long effectiveSpeedLimitBytes
    ) =>
        StartActivityCore(
            TelemetryActivity.DirectDownloadAttempt,
            tags: new Dictionary<string, object?>
            {
                [TelemetryProperty.TaskId] = downloadTask.Id,
                [TelemetryProperty.Downloads.TaskType] = downloadTask.DownloadTaskType.ToString(),
                [TelemetryProperty.ServerId] = downloadTask.PlexServerId,
                [TelemetryProperty.LibraryId] = downloadTask.PlexLibraryId,
                [TelemetryProperty.Downloads.Client] = nameof(PlexDownloadClientType.Direct),
                [TelemetryProperty.Downloads.Source] = nameof(PlexDownloadClientType.Direct),
                [TelemetryProperty.Downloads.Attempt] = attempt,
                [TelemetryProperty.Downloads.ConfiguredSegments] = configuredSegments,
                [TelemetryProperty.Downloads.Segments] = segments,
                [TelemetryProperty.Downloads.EffectiveSpeedLimitBytes] = effectiveSpeedLimitBytes,
            }
        );

    /// <inheritdoc/>
    public Activity? StartDashDownload(DownloadTaskFileBase downloadTask, VideoQuality outputQuality) =>
        StartActivityCore(
            TelemetryActivity.DashDownload,
            tags: new Dictionary<string, object?>
            {
                [TelemetryProperty.TaskId] = downloadTask.Id,
                [TelemetryProperty.Downloads.TaskType] = downloadTask.DownloadTaskType.ToString(),
                [TelemetryProperty.ServerId] = downloadTask.PlexServerId,
                [TelemetryProperty.LibraryId] = downloadTask.PlexLibraryId,
                [TelemetryProperty.Downloads.Client] = nameof(PlexDownloadClientType.Dash),
                [TelemetryProperty.Downloads.Source] = nameof(PlexDownloadClientType.Dash),
                [TelemetryProperty.Downloads.OutputQualityTag] = outputQuality.ToString(),
            }
        );

    /// <inheritdoc/>
    public Activity? StartDashDownloadAttempt(DownloadTaskFileBase downloadTask, long effectiveSpeedLimitBytes) =>
        StartActivityCore(
            TelemetryActivity.DashDownloadAttempt,
            tags: new Dictionary<string, object?>
            {
                [TelemetryProperty.TaskId] = downloadTask.Id,
                [TelemetryProperty.Downloads.TaskType] = downloadTask.DownloadTaskType.ToString(),
                [TelemetryProperty.ServerId] = downloadTask.PlexServerId,
                [TelemetryProperty.LibraryId] = downloadTask.PlexLibraryId,
                [TelemetryProperty.Downloads.Client] = nameof(PlexDownloadClientType.Dash),
                [TelemetryProperty.Downloads.Source] = nameof(PlexDownloadClientType.Dash),
                [TelemetryProperty.Downloads.EffectiveSpeedLimitBytes] = effectiveSpeedLimitBytes,
            }
        );

    /// <inheritdoc/>
    public Activity? StartMoveDownloadFile(
        DownloadTaskFileBase downloadTask,
        bool keepInDownloads,
        TelemetryRetentionReason retentionReason
    ) =>
        StartActivityCore(
            TelemetryActivity.MoveDownloadFile,
            tags: new Dictionary<string, object?>
            {
                [TelemetryProperty.TaskId] = downloadTask.Id,
                [TelemetryProperty.Downloads.TaskType] = downloadTask.DownloadTaskType.ToString(),
                [TelemetryProperty.ServerId] = downloadTask.PlexServerId,
                [TelemetryProperty.LibraryId] = downloadTask.PlexLibraryId,
                [TelemetryProperty.Downloads.DataTotal] = downloadTask.DataTotal,
                [TelemetryProperty.Downloads.KeepInDownloads] = keepInDownloads,
                [TelemetryProperty.Downloads.RetentionReason] = retentionReason.ToString(),
            }
        );

    /// <inheritdoc/>
    public Activity? StartDownloadCleanup(DownloadTaskFileBase downloadTask) =>
        StartActivityCore(
            TelemetryActivity.DownloadCleanup,
            tags: new Dictionary<string, object?>
            {
                [TelemetryProperty.TaskId] = downloadTask.Id,
                [TelemetryProperty.Downloads.TaskType] = downloadTask.DownloadTaskType.ToString(),
                [TelemetryProperty.ServerId] = downloadTask.PlexServerId,
                [TelemetryProperty.LibraryId] = downloadTask.PlexLibraryId,
            }
        );

    /// <inheritdoc/>
    public void SetDownloadJobContext(DownloadTaskFileBase downloadTask, PlexDownloadClientType clientType)
    {
        var activity = Activity.Current;
        if (activity is null)
            return;

        activity.SetTag(TelemetryProperty.TaskId, downloadTask.Id);
        activity.SetTag(TelemetryProperty.Downloads.TaskType, downloadTask.DownloadTaskType.ToString());
        activity.SetTag(TelemetryProperty.ServerId, downloadTask.PlexServerId);
        activity.SetTag(TelemetryProperty.LibraryId, downloadTask.PlexLibraryId);
        activity.SetTag(TelemetryProperty.Downloads.Source, TelemetryProperty.Downloads.PlexSource);
        activity.SetTag(TelemetryProperty.Downloads.ClientTag, clientType.ToString());
        activity.SetTag(TelemetryProperty.Downloads.SourceTag, clientType.ToString());
        if (downloadTask.DataTotal > 0)
            activity.SetTag(
                TelemetryProperty.Downloads.FileSizeBucket,
                GetDownloadFileSizeBucket(downloadTask.DataTotal)
            );
    }

    /// <inheritdoc/>
    public void CompleteDownloadAttempt(
        Activity? activity,
        double? firstProgressMilliseconds,
        long transferredBytes,
        double transferDurationMilliseconds
    )
    {
        if (activity is null)
            return;

        if (firstProgressMilliseconds is { } firstProgress)
            activity.SetTag(TelemetryProperty.Downloads.FirstProgressMilliseconds, firstProgress);

        activity.SetTag(TelemetryProperty.Downloads.TransferredBytes, transferredBytes);
        activity.SetTag(TelemetryProperty.Downloads.TransferDurationMilliseconds, transferDurationMilliseconds);
    }

    /// <inheritdoc/>
    public void SetMoveDownloadJobContext(DownloadTaskKey taskKey, int retryCount)
    {
        var activity = Activity.Current;
        if (activity is null)
            return;

        activity.SetTag(TelemetryProperty.TaskId, taskKey.Id);
        activity.SetTag(TelemetryProperty.Downloads.TaskType, taskKey.Type.ToString());
        activity.SetTag(TelemetryProperty.ServerId, taskKey.PlexServerId);
        activity.SetTag(TelemetryProperty.LibraryId, taskKey.PlexLibraryId);
        activity.SetTag(TelemetryProperty.Downloads.RetryCount, retryCount);
    }

    /// <inheritdoc/>
    public void CompleteDownloadJob(Activity? activity, ResultBase result) =>
        activity?.SetTag(TelemetryProperty.Downloads.OutcomeTag, Outcome(result));

    /// <inheritdoc/>
    public void CompleteScheduledDownloadLimits(Activity? activity, ResultBase result) =>
        activity?.SetTag(TelemetryProperty.Outcome, Outcome(result));

    private static string GetDownloadFileSizeBucket(long bytes) =>
        bytes < 100_000_000 ? "under_100mb"
        : bytes < 1_000_000_000 ? "100mb_to_1gb"
        : bytes < 5_000_000_000 ? "1gb_to_5gb"
        : "5gb_plus";

    private static Dictionary<string, object> ToTaskSelectionProperties(
        IReadOnlyCollection<Guid> requestedTaskIds,
        IReadOnlyCollection<DownloadTaskKey> taskKeys
    )
    {
        var properties =
            requestedTaskIds.Count == 1 && taskKeys.Count == 1
                ? ToTaskKeyProperties(taskKeys.Single())
                : new Dictionary<string, object>();
        if (requestedTaskIds.Count == 1 && taskKeys.Count == 0)
            properties[TelemetryProperty.TaskId] = requestedTaskIds.Single();
        properties[TelemetryProperty.Downloads.SelectionCount] = requestedTaskIds.Count;
        properties[TelemetryProperty.TaskCount] = taskKeys.Count;
        return properties;
    }

    private static Dictionary<string, object> ToTaskKeyProperties(DownloadTaskKey taskKey) =>
        new()
        {
            [TelemetryProperty.TaskId] = taskKey.Id,
            [TelemetryProperty.Downloads.TaskType] = taskKey.Type.ToString(),
            [TelemetryProperty.ServerId] = taskKey.PlexServerId,
            [TelemetryProperty.LibraryId] = taskKey.PlexLibraryId,
        };

    /// <inheritdoc />
    public void ScheduleEnforcementChanged(int serverId, bool isCustom, TelemetryAction action) =>
        Capture(
            TelemetryEvent.ScheduleEnforcementChanged,
            new Dictionary<string, object>
            {
                [TelemetryProperty.ServerId] = serverId,
                [TelemetryProperty.Downloads.ScheduleScope] = isCustom ? "server" : "global",
                [TelemetryProperty.Action] = action.ToString(),
            }
        );
}
