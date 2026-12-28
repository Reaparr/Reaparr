namespace Reaparr.Application;

public record QueueInspectPlexServerJobCommand(List<int> PlexServerIds) : ICommand<Result>;

public class QueueInspectPlexServerJobCommandValidator : AbstractValidator<QueueInspectPlexServerJobCommand>
{
    public QueueInspectPlexServerJobCommandValidator()
    {
        RuleFor(x => x.PlexServerIds).NotNull().NotEmpty();
    }
}

public class QueueInspectPlexServerJobCommandHandler : ICommandHandler<QueueInspectPlexServerJobCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;

    public QueueInspectPlexServerJobCommandHandler(ILogger log, IReaparrDbContext dbContext, IScheduler scheduler)
    {
        _log = log.ForContext<QueueInspectPlexServerJobCommandHandler>();
        _dbContext = dbContext;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(
        QueueInspectPlexServerJobCommand command,
        CancellationToken cancellationToken
    )
    {
        var plexServerIds = command.PlexServerIds;
        var plexServers = await _dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => plexServerIds.Contains(x.Id))
            .Select(x => new { x.Id, x.IsEnabled })
            .ToListAsync(cancellationToken);

        if (plexServers.Count == 0)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), string.Join(", ", plexServerIds)).LogWarning();

        var disabledServerIds = plexServers.Where(x => !x.IsEnabled).Select(x => x.Id).ToList();
        if (disabledServerIds.Any())
        {
            _log.Here()
                .Warning(
                    "Skipping disabled PlexServerIds when queueing InspectPlexServerJob: {PlexServerIds}",
                    disabledServerIds
                );
        }

        var foundServerIds = plexServers.Select(x => x.Id).ToHashSet();
        var notFoundServerIds = plexServerIds.Where(x => !foundServerIds.Contains(x)).ToList();
        if (notFoundServerIds.Any())
            _log.Here().Warning("No Plex servers found for ids {PlexServerIds}", notFoundServerIds);

        var enabledServerIds = plexServers.Where(x => x.IsEnabled).Select(x => x.Id).ToList();
        if (enabledServerIds.Count == 0)
            return ResultExtensions
                .Create400BadRequestResult(
                    $"No enabled Plex servers were found for the requested ids: {string.Join(", ", plexServerIds)}"
                )
                .LogWarning();

        var queuedServerIds = new List<int>();
        foreach (var serverId in enabledServerIds)
        {
            if (await _scheduler.IsJobScheduledOrExecuting(InspectPlexServerJob.GetJobKey(serverId), cancellationToken))
            {
                _log.Here()
                    .Debug("Inspection already scheduled or executing for PlexServerId {PlexServerId}", serverId);
                continue;
            }

            queuedServerIds.Add(serverId);
        }

        if (queuedServerIds.Count == 0)
            return Result.Ok();

        var schedulingResults = await Task.WhenAll(queuedServerIds.Select(id => Result.Try(() => ScheduleAsync(id))));
        return schedulingResults.Merge().LogIfFailed();

        async Task<Result> ScheduleAsync(int serverId)
        {
            var key = InspectPlexServerJob.GetJobKey(serverId);
            var scheduled = await _scheduler.ExecuteJob<InspectPlexServerJob, InspectPlexServerJobPayload>(
                key,
                new InspectPlexServerJobPayload([serverId]),
                cancellationToken
            );

            var skipped = scheduled.IsSuccess && scheduled.Value == DateTimeOffset.MinValue;
            if (!skipped && !scheduled.HasException<ObjectAlreadyExistsException>())
                return scheduled.ToResult();

            // A competing request only covers this server if its inspection is still live.
            if (await _scheduler.IsJobScheduledOrExecuting(key, cancellationToken))
                return Result.Ok();

            return skipped
                ? Result.Fail("Quartz job {JobKey} exists but is not queued or executing", key)
                : scheduled.ToResult();
        }
    }
}
