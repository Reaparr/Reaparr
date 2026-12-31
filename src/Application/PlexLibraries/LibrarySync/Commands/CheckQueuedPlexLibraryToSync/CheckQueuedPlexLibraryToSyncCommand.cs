namespace Reaparr.Application;

public record CheckQueuedPlexLibraryToSyncCommand : ICommand<Result>;

public class CheckQueuedPlexLibraryToSyncCommandValidator : AbstractValidator<CheckQueuedPlexLibraryToSyncCommand>
{
    public CheckQueuedPlexLibraryToSyncCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class CheckQueuedPlexLibraryToSyncCommandHandler : ICommandHandler<CheckQueuedPlexLibraryToSyncCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;

    public CheckQueuedPlexLibraryToSyncCommandHandler(ILogger log, IReaparrDbContext dbContext, IScheduler scheduler)
    {
        _log = log.ForContext<CheckQueuedPlexLibraryToSyncCommandHandler>();
        _dbContext = dbContext;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(
        CheckQueuedPlexLibraryToSyncCommand command,
        CancellationToken cancellationToken
    )
    {
        // Group queued libraries by server
        var queued = _dbContext
            .LibrarySyncJobQueues.WhereCanSync(_dbContext)
            .Where(x => x.Status == LibrarySyncJobStatus.Queued);
        var librariesByServer = await queued
            .GroupBy(x => x.PlexServerId)
            .ToListAsync(cancellationToken: cancellationToken);

        if (!librariesByServer.Any())
        {
            _log.Here().Debug("No queued libraries found to sync the media for");
            return Result.Ok();
        }

        var totalLibraries = librariesByServer.Sum(g => g.Count());
        _log.Here()
            .Debug(
                "Found {Count} queued libraries across {ServerCount} servers to sync",
                totalLibraries,
                librariesByServer.Count
            );

        foreach (var serverGroup in librariesByServer)
        {
            var serverId = serverGroup.Key;
            var isServerOnline = await _dbContext.IsServerOnline(serverId);

            if (!isServerOnline)
            {
                _log.Here()
                    .Warning(
                        "Skipping {Count} library syncs for server {ServerId} because it is offline",
                        serverGroup.Count(),
                        serverId
                    );

                // Mark all queued libraries for this server as waiting for the server to come online
                await queued
                    .Where(x => x.PlexServerId == serverId)
                    .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsServerOffline, true), cancellationToken);

                continue;
            }
            var hasProcessingLibrary = await _dbContext.LibrarySyncJobQueues.AnyAsync(
                x =>
                    x.PlexServerId == serverId
                    && x.Status == LibrarySyncJobStatus.Processing
                    && x.PlexLibrary!.IsEnabled
                    && _dbContext.PlexServers.Any(server => server.Id == x.PlexServerId),
                cancellationToken
            );

            if (hasProcessingLibrary)
            {
                _log.Here()
                    .Debug(
                        "Skipping queued library syncs for server {ServerId} because another library is already processing",
                        serverId
                    );
                continue;
            }
            await queued
                .Where(x => x.PlexServerId == serverId && x.IsServerOffline)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsServerOffline, false), cancellationToken);

            var nextLibrary = serverGroup.OrderBy(x => x.Priority).First();

            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (
                    cancellationToken.IsCancellationRequested
                    || _scheduler.Status is SchedulerStatus.ShuttingDown or SchedulerStatus.Shutdown
                )
                    return ResultExtensions.TaskIsCancelled(nameof(CheckQueuedPlexLibraryToSyncCommand));

                var scheduled = await ScheduleLibrarySyncJob(nextLibrary, cancellationToken);
                if (scheduled.IsCancelled)
                    return scheduled;
                if (scheduled.IsSuccess)
                    break;
            }
        }

        return Result.Ok();
    }

    // Only return a retryable failure if this dispatcher holds no claim.
    private async Task<Result> ScheduleLibrarySyncJob(
        LibrarySyncJobQueue admission,
        CancellationToken cancellationToken
    )
    {
        var serverId = admission.PlexServerId;
        var libraryId = admission.PlexLibraryId;
        var jobKey = LibrarySyncJob.GetJobKey(serverId, libraryId, admission.CreatedAt);

        var lookup = await Result.Try(() => _scheduler.IsQueued(jobKey, cancellationToken));
        if (lookup.IsCancelledOrFailed)
            return lookup.LogIfFailed().ToResult();

        if (lookup.Value)
        {
            var serverName = await _dbContext.GetPlexServerNameById(serverId);
            var libraryName = await _dbContext.GetPlexLibraryNameById(libraryId);
            _log.Here()
                .Warning(
                    "Library sync job already queued for server: {ServerName} with id: {ServerId}, library {LibraryName} with id: {LibraryId}",
                    serverName,
                    serverId,
                    libraryName,
                    libraryId
                );
            return Result.Ok();
        }

        var request = _dbContext.LibrarySyncJobQueues.Where(x =>
            x.PlexServerId == serverId && x.PlexLibraryId == libraryId && x.CreatedAt == admission.CreatedAt
        );
        var startedAt = DateTime.UtcNow;
        var claimed = await request
            .WhereCanSync(_dbContext)
            .Where(x =>
                x.Status == LibrarySyncJobStatus.Queued
                && !_dbContext.LibrarySyncJobQueues.Any(other =>
                    other.PlexServerId == x.PlexServerId
                    && other.Status == LibrarySyncJobStatus.Processing
                    && other.PlexLibrary!.IsEnabled
                    && _dbContext.PlexServers.Any(server => server.Id == other.PlexServerId)
                )
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, LibrarySyncJobStatus.Processing)
                        .SetProperty(x => x.StartedAt, startedAt),
                cancellationToken
            );
        if (claimed != 1)
            return Result.Ok();

        var scheduleResult = await Result.Try(() =>
            _scheduler.ExecuteJob<LibrarySyncJob, LibrarySyncJobPayload>(
                jobKey,
                new LibrarySyncJobPayload(serverId, libraryId),
                cancellationToken
            )
        );

        // ExecuteJob also succeeds without scheduling when the job key already exists.
        if (scheduleResult.IsCancelledOrFailed || scheduleResult.Value == DateTimeOffset.MinValue)
        {
            // A worker or another dispatcher may already own this admission.
            var released = await request
                .Where(x => x.Status == LibrarySyncJobStatus.Processing && x.StartedAt == startedAt)
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.Status, LibrarySyncJobStatus.Queued)
                            .SetProperty(x => x.StartedAt, (DateTime?)null),
                    CancellationToken.None
                );
            scheduleResult.LogIfFailed();
            if (scheduleResult.IsCancelled && cancellationToken.IsCancellationRequested)
                return scheduleResult.ToResult();
            return released == 1 && scheduleResult.IsFailed && !scheduleResult.IsCancelled
                ? scheduleResult.ToResult()
                : Result.Ok();
        }

        _log.Here()
            .Debug("Scheduled library sync job for server {ServerId} and library {LibraryId}", serverId, libraryId);
        return Result.Ok();
    }
}
