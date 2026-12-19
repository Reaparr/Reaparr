namespace Reaparr.Application;

/// <summary>
/// Schedules comparisons for every compatible remote-to-owned library pair affected by one library.
/// </summary>
/// <param name="PlexLibraryId">
/// The library whose sync, ownership, or access change should refresh comparison cache rows.
/// </param>
public record ScheduleAffectedLibraryComparisonJobsCommand(int PlexLibraryId) : ICommand<Result>;

/// <summary>
/// Validates requests to discover comparison pairs affected by one library.
/// </summary>
public class ScheduleAffectedLibraryComparisonJobsCommandValidator
    : AbstractValidator<ScheduleAffectedLibraryComparisonJobsCommand>
{
    public ScheduleAffectedLibraryComparisonJobsCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.PlexLibraryId).GreaterThan(0);
    }
}

/// <summary>
/// Discovers compatible remote-to-owned library pairs for one changed library and schedules each affected comparison.
/// </summary>
public class ScheduleAffectedLibraryComparisonJobsCommandHandler
    : ICommandHandler<ScheduleAffectedLibraryComparisonJobsCommand, Result>
{
    private static readonly TimeSpan _comparisonJobDelay = TimeSpan.FromMinutes(2);

    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;

    public ScheduleAffectedLibraryComparisonJobsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IScheduler scheduler
    )
    {
        _log = log.ForContext<ScheduleAffectedLibraryComparisonJobsCommandHandler>();
        _dbContext = dbContext;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(
        ScheduleAffectedLibraryComparisonJobsCommand command,
        CancellationToken cancellationToken
    )
    {
        var sourceLibrary = await _dbContext
            .PlexLibraries.Where(x => x.Id == command.PlexLibraryId)
            .SelectOwnership()
            .SingleOrDefaultAsync(cancellationToken);

        if (sourceLibrary is null)
            return Result.Fail("Library {PlexLibraryId} was not found or was disabled", command.PlexLibraryId);

        if (!sourceLibrary.Type.SupportsComparison())
            return Result.Ok();

        var candidates = _dbContext.PlexLibraries.Where(x => x.Type == sourceLibrary.Type);
        if (sourceLibrary.Type == PlexMediaType.MusicArtist)
        {
            candidates = _dbContext.QueryComparableMusicLibraries();
            if (!await candidates.AnyAsync(x => x.Id == sourceLibrary.Id, cancellationToken))
                return Result.Ok();
        }

        var targetLibraries = await candidates
            .Where(x => x.Id != sourceLibrary.Id)
            .SelectOwnership()
            .ToListAsync(cancellationToken);

        // Comparison always flows remote-to-owned, regardless of which side changed.
        var pairs = (
            sourceLibrary.IsOwned
                ? targetLibraries
                    .Where(x => !x.IsOwned)
                    .Select(x => (OwnedLibraryId: sourceLibrary.Id, RemoteLibraryId: x.Id))
                : targetLibraries
                    .Where(x => x.IsOwned)
                    .Select(x => (OwnedLibraryId: x.Id, RemoteLibraryId: sourceLibrary.Id))
        ).ToList();

        if (sourceLibrary.Type == PlexMediaType.MusicArtist && pairs.Count != 0)
        {
            var currentMusicComparisonKeys = await _dbContext
                .QueryCurrentMusicComparisonScopes()
                .Where(x => x.OwnedPlexLibraryId == sourceLibrary.Id || x.RemotePlexLibraryId == sourceLibrary.Id)
                .Select(x => new ValueTuple<int, int>(x.OwnedPlexLibraryId, x.RemotePlexLibraryId))
                .ToHashSetAsync(cancellationToken);
            pairs.RemoveAll(currentMusicComparisonKeys.Contains);
        }

        if (pairs.Count == 0)
            return Result.Ok();

        var activeComparisonJobKeys = (
            await _scheduler.GetJobKeys(JobTypes.LibraryComparisonJob, cancellationToken)
        ).ToHashSet();
        var executeAt = DateTimeOffset.UtcNow.Add(_comparisonJobDelay);
        var comparisonJobs = new List<(JobKey, PlexLibraryComparisonJobPayload)>();
        foreach (var (ownedId, remoteId) in pairs)
        {
            var key = PlexLibraryComparisonJob.GetJobKey(ownedId, remoteId);
            if (activeComparisonJobKeys.Contains(key))
            {
                if (sourceLibrary.Type == PlexMediaType.Movie)
                    continue;

                // A running comparison may have read the previous sync. Its one-shot trigger is
                // spent, unlike a pending (including blocked) trigger that will read the new data.
                var triggers = await _scheduler.QueryTriggers(new TriggerQuery { Job = key }, cancellationToken);
                if (triggers.Items.Any(x => x.NextFireTimeUtc.HasValue || x.State == TriggerState.Paused))
                    continue;

                var triggerKey = new TriggerKey(key.Name, key.Group);
                var replacement = TriggerBuilder
                    .Create()
                    .WithIdentity(triggerKey)
                    .ForJob(key)
                    .StartAt(executeAt)
                    .WithSimpleSchedule(x => x.WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow))
                    .Build();
                if (await _scheduler.RescheduleJob(triggerKey, replacement, cancellationToken) is not null)
                    continue;
                // The old firing completed during lookup. Schedule a new pair if it is now absent.
            }
            comparisonJobs.Add((key, new PlexLibraryComparisonJobPayload(ownedId, remoteId)));
        }

        if (comparisonJobs.Count == 0)
            return Result.Ok();

        var schedulingResult = await _scheduler.ExecuteJobs<PlexLibraryComparisonJob, PlexLibraryComparisonJobPayload>(
            comparisonJobs,
            cancellationToken,
            executeAt
        );

        if (schedulingResult.IsFailed)
            return schedulingResult.ToResult().LogError();

        _log.Here()
            .Debug(
                "Scheduled {ScheduledCount} library comparison jobs affected by library {PlexLibraryId}",
                comparisonJobs.Count,
                sourceLibrary.Id
            );

        return Result.Ok();
    }
}
