namespace Reaparr.Application;

internal sealed class DownloadJobAlreadyActive() : Success("Download job already active");

public class DownloadTaskScheduler : IDownloadTaskScheduler
{
    private readonly ILogger _log;
    private readonly IScheduler _scheduler;

    public DownloadTaskScheduler(ILogger log, IScheduler scheduler)
    {
        _log = log.ForContext<DownloadTaskScheduler>();
        _scheduler = scheduler;
    }

    public async Task<Result> StartDownloadTaskJob(DownloadTaskKey downloadTaskKey, CancellationToken cancellationToken)
    {
        if (!downloadTaskKey.IsValid)
            return ResultExtensions.IsInvalidId(nameof(DownloadTaskKey), downloadTaskKey.Id).LogWarning();

        return await Result.Try(async Task<Result> () =>
        {
            var jobKey = DownloadJob.GetJobKey(downloadTaskKey.Id);
            var existed = await _scheduler.Exists(jobKey, cancellationToken);
            if (await _scheduler.IsJobScheduledOrExecuting(jobKey, cancellationToken))
            {
                _log.Here().Debug("{DownloadJobName} with {JobKey} is already scheduled", nameof(DownloadJob), jobKey);
                return Result.Ok().WithSuccess(new DownloadJobAlreadyActive());
            }

            if (existed)
            {
                var deleted = await _scheduler.DeleteJob(jobKey, cancellationToken);
                if (!deleted && await _scheduler.Exists(jobKey, cancellationToken))
                    return Result.Fail("Failed to delete stale Quartz job {JobKey}", jobKey).LogWarning();
            }

            var schedulingResult = await _scheduler.ExecuteJob<DownloadJob, DownloadJobPayload>(
                jobKey,
                new DownloadJobPayload(downloadTaskKey),
                cancellationToken
            );

            var skipped = schedulingResult.IsSuccess && schedulingResult.Value == DateTimeOffset.MinValue;
            if (skipped || schedulingResult.HasException<ObjectAlreadyExistsException>())
            {
                // A competing admission only satisfies this request if it left a live job.
                if (await _scheduler.IsJobScheduledOrExecuting(jobKey, cancellationToken))
                    return Result.Ok().WithSuccess(new DownloadJobAlreadyActive());

                return skipped
                    ? Result.Fail("Quartz job {JobKey} exists but is not queued or executing", jobKey).LogWarning()
                    : schedulingResult.LogIfFailed().ToResult();
            }

            schedulingResult.LogIfFailed();
            return schedulingResult.ToResult();
        });
    }

    public async Task<Result> StopDownloadTaskJob(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken = default,
        bool waitForCompletion = true,
        bool completeAfterInterrupt = false
    )
    {
        if (!downloadTaskKey.IsValid)
            return ResultExtensions.IsInvalidId(nameof(DownloadTaskKey), downloadTaskKey.Id).LogWarning();

        var jobKey = DownloadJob.GetJobKey(downloadTaskKey.Id);
        _log.Here().Information("Stopping DownloadClient for DownloadTaskId {DownloadTaskId}", downloadTaskKey);

        var cancelResult = await Result.Try(() =>
            _scheduler.CancelJob(jobKey, cancellationToken, waitForCompletion, completeAfterInterrupt)
        );
        if (cancelResult.IsCancelled)
            return ResultExtensions.TaskIsCancelled(nameof(StopDownloadTaskJob)).LogWarning();

        // The caller knows whether a job that already ended satisfies the requested operation.
        return cancelResult;
    }

    public async Task<bool> IsDownloading(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken = default
    )
    {
        var jobKey = DownloadJob.GetJobKey(downloadTaskKey.Id);
        return await _scheduler.IsJobScheduledOrExecuting(jobKey, cancellationToken);
    }

    public async Task<List<DownloadTaskKey>> GetCurrentlyDownloadingKeysByServer(int plexServerId)
    {
        var keysById = new Dictionary<Guid, DownloadTaskKey>();
        var runningJobKeys = (await _scheduler.GetLocalExecutingFireInstances(CancellationToken.None))
            .Where(x => x.JobKey?.Group == nameof(JobTypes.DownloadJob))
            .Select(x => x.JobKey!)
            .ToHashSet();
        var runningDetails = await _scheduler.GetJobDetails(runningJobKeys, CancellationToken.None);
        // A job can disappear during the bulk read and be scheduled again before the stored job scan.
        runningJobKeys.Clear();
        foreach (var detail in runningDetails)
        {
            var key = detail.JobDataMap.GetPayload<DownloadJobPayload>()?.DownloadTaskKey;
            if (key is null)
                continue;

            runningJobKeys.Add(detail.Key);
            keysById[key.Id] = key;
        }

        var jobKeys = await _scheduler.GetJobKeys(JobTypes.DownloadJob, CancellationToken.None);
        foreach (var jobKey in jobKeys)
        {
            if (runningJobKeys.Contains(jobKey))
                continue;

            var key = await GetActiveStoredKey(jobKey);
            if (key is not null)
                keysById[key.Id] = key;
        }

        return keysById.Values.Where(x => x.PlexServerId == plexServerId).ToList();
    }

    public async Task<bool> IsServerDownloading(int plexServerId)
    {
        return (await GetCurrentlyDownloadingKeysByServer(plexServerId)).Any(x => x.PlexServerId == plexServerId);
    }

    private async ValueTask<DownloadTaskKey?> GetActiveStoredKey(JobKey jobKey)
    {
        if (!await _scheduler.IsJobScheduledOrExecuting(jobKey, CancellationToken.None))
            return null;

        return (await _scheduler.GetJobDetail(jobKey, CancellationToken.None))
            ?.JobDataMap.GetPayload<DownloadJobPayload>()
            ?.DownloadTaskKey;
    }
}
