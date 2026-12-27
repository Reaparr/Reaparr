using System.Collections.Frozen;

namespace Reaparr.Application;

/// <summary>
/// Periodically checks whether Plex libraries changed and queues full library syncs only when needed.
/// </summary>
[DisallowConcurrentExecution]
public class CheckPlexLibrariesForUpdatesJob : IJob
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public CheckPlexLibrariesForUpdatesJob(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<CheckPlexLibrariesForUpdatesJob>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    protected JobTypes JobType => JobTypes.CheckPlexLibrariesForUpdatesJob;

    public static JobKey GetJobKey() =>
        new(nameof(JobTypes.CheckPlexLibrariesForUpdatesJob), nameof(JobTypes.CheckPlexLibrariesForUpdatesJob));

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(
            TelemetryActivity.LibraryUpdateCheck,
            context.GetTelemetryContext()
        );

        _log.Here().Debug("Executing job: {JobName}", nameof(CheckPlexLibrariesForUpdatesJob));

        var result = await Result.Try(
            async Task<Result> () =>
            {
                var accountMappings = await _dbContext
                    .PlexAccountServers.WhereHasSyncToken()
                    .Where(x => x.PlexServer!.IsEnabled)
                    .OrderBy(x => x.PlexServerId)
                    .ThenBy(x => x.PlexAccountId)
                    .Select(x => new { x.PlexServerId, x.PlexAccountId })
                    .ToListAsync(cancellationToken);

                HashSet<int> refreshedIds = [];
                HashSet<int> grantedIds = [];
                foreach (var mapping in accountMappings)
                {
                    var refreshResult = await _commandExecutor.Send(
                        new RefreshLibraryAccessCommand(mapping.PlexAccountId, mapping.PlexServerId)
                        {
                            DeferLibrarySync = true,
                        },
                        cancellationToken
                    );

                    if (refreshResult.IsCancelledOrFailed)
                    {
                        if (refreshResult.IsCancelled)
                            return refreshResult.ToResult();

                        refreshResult.LogIfFailed();
                        _telemetry.CaptureErrors(refreshResult, TelemetryActivity.LibraryUpdateCheck);
                        continue;
                    }

                    // A successful account does not vouch for other accounts' stale grants on this server.
                    foreach (var row in refreshResult.Value.Reports.SelectMany(report => report.Data))
                    {
                        if (row.State == PlexAccessState.Revoked)
                            continue;

                        refreshedIds.Add(row.PlexLibraryId);
                        if (row.State == PlexAccessState.Granted)
                            grantedIds.Add(row.PlexLibraryId);
                    }
                }

                // Deferred grants persist ResumePending. A later cancellation can supersede the in-memory report.
                var pending = _dbContext.LibrarySyncJobQueues.WherePendingSync(FrozenSet<int>.Empty);
                var libraryIds = await _dbContext.ToListInIdBatchesAsync<int, int>(
                    refreshedIds,
                    (db, ids) =>
                        db
                            .PlexLibraries.WhereCanSync(db)
                            .Where(x => ids.Contains(x.Id))
                            .Where(x =>
                                x.Outdated
                                || (x.SyncedAt == null && grantedIds.Contains(x.Id))
                                || pending.Any(job => job.PlexLibraryId == x.Id)
                            )
                            .Select(x => x.Id),
                    cancellationToken
                );

                if (libraryIds.Count == 0)
                {
                    _log.Here().Debug("No Plex libraries need automatic sync");
                    context.SetResult(JobStatus.Completed);
                    return Result.Ok();
                }

                _log.Here().Information("Queueing {Count} Plex libraries for automatic sync", libraryIds.Count);
                var queueResult = await _commandExecutor.Send(
                    new QueueLibrarySyncJobCommand(
                        libraryIds,
                        Trigger: TelemetryTrigger.Scheduled,
                        CancelledLibraryIdsToResume: FrozenSet<int>.Empty
                    ),
                    cancellationToken
                );

                if (queueResult.IsCancelledOrFailed)
                    return queueResult;

                context.SetResult(JobStatus.Completed);
                return Result.Ok();
            },
            exception =>
                exception is OperationCanceledException && !cancellationToken.IsCancellationRequested
                    ? new Error(exception.Message).CausedBy(exception)
                    : new ExceptionalError(exception)
        );

        if (result.IsCancelledOrFailed)
        {
            context.SetResult(result.IsCancelled ? JobStatus.Cancelled : JobStatus.Failed, result);
            result.LogIfFailed();
            _telemetry.CaptureErrors(result, TelemetryActivity.LibraryUpdateCheck);
        }
    }
}
