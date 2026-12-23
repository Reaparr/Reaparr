namespace Reaparr.Application;

public record GetRunningBackgroundJobsCommand : ICommand<Result<List<JobStatusUpdate<string>>>>;

public class GetRunningBackgroundJobsCommandValidator : AbstractValidator<GetRunningBackgroundJobsCommand>
{
    public GetRunningBackgroundJobsCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class GetRunningBackgroundJobsCommandHandler
    : ICommandHandler<GetRunningBackgroundJobsCommand, Result<List<JobStatusUpdate<string>>>>
{
    private readonly IScheduler _scheduler;
    private readonly PlexServerDeletionProgressStore _deletions;

    public GetRunningBackgroundJobsCommandHandler(IScheduler scheduler, PlexServerDeletionProgressStore deletions)
    {
        _scheduler = scheduler;
        _deletions = deletions;
    }

    public async Task<Result<List<JobStatusUpdate<string>>>> ExecuteAsync(
        GetRunningBackgroundJobsCommand command,
        CancellationToken cancellationToken
    )
    {
        var firings = await _scheduler.GetLocalExecutingFireInstances(cancellationToken);
        var jobKeys = firings.Where(x => x.JobKey is not null).Select(x => x.JobKey!).Distinct().ToArray();
        var details = await _scheduler.GetJobDetails(jobKeys, cancellationToken);
        var detailsByKey = details.ToDictionary(x => x.Key);

        return Result.Ok(
            firings
                .Where(x => x.JobKey is not null && detailsByKey.ContainsKey(x.JobKey!))
                .Select(firing => new JobStatusUpdate<string>(
                    JobStatusUpdateMapper.ToJobType(firing.JobKey!.Group),
                    JobStatus.Started,
                    GetPayloadAsJson(detailsByKey[firing.JobKey!], firing.FireInstanceId),
                    firing.FireInstanceId,
                    firing.FireTimeUtc.UtcDateTime
                ))
                .ToList()
        );
    }

    private string GetPayloadAsJson(IJobDetail job, string fireId)
    {
        return JobStatusUpdateMapper.ToJobType(job.Key.Group) switch
        {
            JobTypes.DownloadJob => JsonSerializer.Serialize(
                job.JobDataMap.GetPayload<DownloadJobPayload>(),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.MoveDownloadFileJob => JsonSerializer.Serialize(
                job.JobDataMap.GetPayload<MoveDownloadFileJobPayload>(),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.DeletePlexServerJob => JsonSerializer.Serialize(
                _deletions.Get(fireId) ?? job.JobDataMap.GetPayload<DeletePlexServerJobUpdateDTO>(),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.InspectPlexServerJob => JsonSerializer.Serialize(
                job.JobDataMap.GetPayload<InspectPlexServerJobPayload>(),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.LibrarySyncJob => JsonSerializer.Serialize(
                job.JobDataMap.GetPayload<LibrarySyncJobPayload>(),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.LibraryComparisonJob => JsonSerializer.Serialize(
                job.JobDataMap.GetPayload<PlexLibraryComparisonJobPayload>(),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.CheckAllConnectionsStatusByPlexServerJob => "{}",
            JobTypes.MetadataSyncJob
            or JobTypes.CheckForUpdateJob
            or JobTypes.CheckPlexLibrariesForUpdatesJob
            or JobTypes.RefreshPlexAccountAccessJob
            or JobTypes.MediaOverviewSnapshotJob
            or JobTypes.OptimizeDatabaseJob
            or JobTypes.UpdateScheduledDownloadLimitsJob => "{}",
            _ => throw new ArgumentOutOfRangeException(nameof(job), job.Key.Group, "Unknown job type"),
        };
    }
}
