namespace Reaparr.Application;

public class MoveDownloadFileJobScheduler : IMoveDownloadFileScheduler
{
    private readonly ILogger _log;
    private readonly IScheduler _scheduler;

    public MoveDownloadFileJobScheduler(ILogger log, IScheduler scheduler)
    {
        _log = log.ForContext<MoveDownloadFileJobScheduler>();
        _scheduler = scheduler;
    }

    public async Task<Result> StartMoveDownloadFileJob(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken,
        long? resumeRevision = null
    )
    {
        if (!downloadTaskKey.IsValid)
            return ResultExtensions.IsInvalidId(nameof(DownloadTaskKey), downloadTaskKey.Id).LogWarning();

        var jobKey = MoveDownloadFileJob.GetJobKey(downloadTaskKey.Id);
        var payload = new MoveDownloadFileJobPayload(downloadTaskKey, resumeRevision);
        return await Result.Try(async Task<Result> () =>
        {
            var existed = await _scheduler.Exists(jobKey, cancellationToken);
            if (await _scheduler.IsJobScheduledOrExecuting(jobKey, cancellationToken))
            {
                _log.Here()
                    .Debug(
                        "{MoveDownloadFileJobName} with {JobKey} is already scheduled",
                        nameof(MoveDownloadFileJob),
                        jobKey
                    );
                return await ResumeExistingAsync();
            }

            if (existed)
            {
                var deleted = await _scheduler.DeleteJob(jobKey, cancellationToken);
                if (!deleted && await _scheduler.Exists(jobKey, cancellationToken))
                    return Result.Fail("Failed to delete stale Quartz job {JobKey}", jobKey).LogWarning();
            }

            var schedulingResult = await _scheduler.ExecuteJob<MoveDownloadFileJob, MoveDownloadFileJobPayload>(
                jobKey,
                payload,
                cancellationToken: cancellationToken
            );
            var skipped = schedulingResult.IsSuccess && schedulingResult.Value == DateTimeOffset.MinValue;
            if (skipped || schedulingResult.HasException<ObjectAlreadyExistsException>())
            {
                // A competing request scheduled the same job after our existence check but before the schedule call.
                if (!await _scheduler.IsJobScheduledOrExecuting(jobKey, cancellationToken))
                    return skipped
                        ? Result.Fail("Quartz job {JobKey} exists but is not queued or executing", jobKey).LogWarning()
                        : schedulingResult.LogIfFailed().ToResult();
                _log.Here()
                    .Debug(
                        "{MoveDownloadFileJobName} with {JobKey} was scheduled by a competing request",
                        nameof(MoveDownloadFileJob),
                        jobKey
                    );
                return await ResumeExistingAsync();
            }

            schedulingResult.LogIfFailed();
            return schedulingResult.ToResult();
        });

        async Task<Result> ResumeExistingAsync(bool allowRetry = true)
        {
            if (resumeRevision is null)
                return Result.Ok();

            // A queued automatic firing cannot resume a manual pause. Authorize only this firing,
            // with one trigger per pause so competing Starts cannot queue duplicate resumes.
            var detail = await _scheduler.GetJobDetail(jobKey, cancellationToken);
            if (detail is null)
                return await ScheduleFreshAsync(allowRetry);

            if (detail.JobDataMap.GetPayload<MoveDownloadFileJobPayload>() == payload)
            {
                // Retries inherit the job payload but cannot authorize a manual resume.
                var initial = new TriggerKey(jobKey.Name, jobKey.Group);
                var state = await _scheduler.GetTriggerState(initial, cancellationToken);
                if (state is TriggerState.Normal or TriggerState.Blocked or TriggerState.Executing)
                    return Result.Ok();
            }
            var trigger = TriggerBuilder
                .Create()
                .WithIdentity($"{jobKey.Name}_Resume_{resumeRevision}", jobKey.Group)
                .ForJob(jobKey)
                .UsingJobData(payload.ToJobDataMap())
                .StartNow()
                .Build();
            var scheduled = await Result.Try(async Task () =>
            {
                await _scheduler.ScheduleJob(trigger, cancellationToken: cancellationToken);
            });
            if (scheduled.HasException<ObjectAlreadyExistsException>())
                return Result.Ok();
            // A non-durable job can finish and be deleted by Quartz between GetJobDetail and ScheduleJob.
            if (
                scheduled.HasException<JobPersistenceException>() && !await _scheduler.Exists(jobKey, cancellationToken)
            )
                return await ScheduleFreshAsync(allowRetry);

            return scheduled.LogIfFailed();
        }

        async Task<Result> ScheduleFreshAsync(bool allowRetry)
        {
            var freshResult = await _scheduler.ExecuteJob<MoveDownloadFileJob, MoveDownloadFileJobPayload>(
                jobKey,
                payload,
                cancellationToken: cancellationToken
            );
            var freshSkipped = freshResult.IsSuccess && freshResult.Value == DateTimeOffset.MinValue;
            if (freshSkipped || freshResult.HasException<ObjectAlreadyExistsException>())
            {
                if (!await _scheduler.IsJobScheduledOrExecuting(jobKey, cancellationToken))
                    return freshSkipped
                        ? Result.Fail("Quartz job {JobKey} exists but is not queued or executing", jobKey).LogWarning()
                        : freshResult.LogIfFailed().ToResult();

                return allowRetry ? await ResumeExistingAsync(allowRetry: false) : Result.Ok();
            }

            freshResult.LogIfFailed();
            return freshResult.ToResult();
        }
    }

    public async Task<Result> StopMoveDownloadFileJob(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        if (!downloadTaskKey.IsValid)
            return ResultExtensions.IsInvalidId(nameof(DownloadTaskKey), downloadTaskKey.Id).LogWarning();

        _log.Here()
            .Information(
                "Stopping MoveDownloadJob for {NameOfDownloadFileTask} with id: {FileTaskId}",
                nameof(DownloadTaskKey),
                downloadTaskKey.Id
            );

        var jobKey = MoveDownloadFileJob.GetJobKey(downloadTaskKey.Id);
        var cancelResult = await _scheduler.CancelJob(jobKey, cancellationToken, completeAfterInterrupt: true);
        if (cancelResult.IsCancelled)
            return ResultExtensions.TaskIsCancelled(nameof(StopMoveDownloadFileJob)).LogWarning();

        return cancelResult;
    }

    public async Task<bool> IsDownloadFileMoving(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    ) =>
        await _scheduler.IsJobScheduledOrExecuting(
            MoveDownloadFileJob.GetJobKey(downloadTaskKey.Id),
            cancellationToken
        );

    public async Task<bool> IsAnyMoveDownloadFileJobRunning() =>
        (await _scheduler.GetLocalExecutingFireInstances()).Any(x =>
            x.JobKey?.Group == nameof(JobTypes.MoveDownloadFileJob)
        );

    public async Task<List<DownloadTaskKey>> GetCurrentlyMovingKeysByServer(int plexServerId)
    {
        var keysById = new Dictionary<Guid, DownloadTaskKey>();
        var runningJobKeys = (await _scheduler.GetLocalExecutingFireInstances(CancellationToken.None))
            .Where(x => x.JobKey?.Group == nameof(JobTypes.MoveDownloadFileJob))
            .Select(x => x.JobKey!)
            .ToHashSet();
        var runningDetails = await _scheduler.GetJobDetails(runningJobKeys, CancellationToken.None);
        // A job can disappear during the bulk read and be scheduled again before the stored job scan.
        runningJobKeys.Clear();
        foreach (var detail in runningDetails)
        {
            var key = detail.JobDataMap.GetPayload<MoveDownloadFileJobPayload>()?.DownloadTaskKey;
            if (key is null)
                continue;

            runningJobKeys.Add(detail.Key);
            keysById[key.Id] = key;
        }

        var jobKeys = await _scheduler.GetJobKeys(JobTypes.MoveDownloadFileJob, CancellationToken.None);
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

    private async ValueTask<DownloadTaskKey?> GetActiveStoredKey(JobKey jobKey)
    {
        if (!await _scheduler.IsJobScheduledOrExecuting(jobKey, CancellationToken.None))
            return null;

        return (await _scheduler.GetJobDetail(jobKey, CancellationToken.None))
            ?.JobDataMap.GetPayload<MoveDownloadFileJobPayload>()
            ?.DownloadTaskKey;
    }
}
