namespace Reaparr.Application;

/// <summary>
/// Queues one or more library sync job for the specified Plex library IDs.
/// </summary>
public record QueueLibrarySyncJobCommand(
    List<int> PlexLibraryIds,
    bool ForceLibrarySync = false,
    bool ForceMediaRefresh = false,
    TelemetryTrigger Trigger = TelemetryTrigger.Manual,
    IReadOnlySet<int>? CancelledLibraryIdsToResume = null
) : ICommand<Result>;

public class QueueLibrarySyncJobCommandValidator : AbstractValidator<QueueLibrarySyncJobCommand>
{
    public QueueLibrarySyncJobCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.PlexLibraryIds).NotEmpty();
    }
}

public class QueueLibrarySyncJobCommandHandler : ICommandHandler<QueueLibrarySyncJobCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly INotificationHubService _notificationHubService;
    private readonly ITelemetry _telemetry;

    public QueueLibrarySyncJobCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        INotificationHubService notificationHubService,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<QueueLibrarySyncJobCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _notificationHubService = notificationHubService;
        _telemetry = telemetry;
    }

    public async Task<Result> ExecuteAsync(QueueLibrarySyncJobCommand command, CancellationToken cancellationToken)
    {
        var result = await _dbContext.ExecuteTransactionAsync(
            (ctx, ct) => AdmitAsync(ctx, command, ct),
            cancellationToken
        );
        if (result.IsCancelledOrFailed)
            return result.ToResult().LogIfFailed();

        var (admissions, shouldDispatch) = result.Value;
        foreach (var (item, type) in admissions)
        {
            _telemetry.LibrarySyncQueued(
                (
                    item.PlexLibraryId,
                    item.PlexServerId,
                    item.CreatedAt,
                    item.ForceMediaRefresh || command.ForceMediaRefresh
                ),
                type,
                command.ForceLibrarySync,
                command.Trigger
            );
        }

        if (admissions.Count > 0)
        {
            _log.Here().Debug("Admitted {LibraryCount} libraries for sync", admissions.Count);
            var notificationResult = await Result.Try(() =>
                _notificationHubService.SendRefreshNotificationAsync([RefreshDataType.PlexLibrarySyncStatus])
            );
            notificationResult.LogIfFailed();
        }

        if (shouldDispatch)
        {
            var dispatchResult = await _commandExecutor.Send(
                new CheckQueuedPlexLibraryToSyncCommand(),
                cancellationToken
            );
            dispatchResult.LogIfFailed();
        }

        return Result.Ok();
    }

    private static async Task<(
        List<(LibrarySyncJobQueue Item, PlexMediaType Type)> Admissions,
        bool ShouldDispatch
    )> AdmitAsync(IReaparrDbContext dbContext, QueueLibrarySyncJobCommand command, CancellationToken cancellationToken)
    {
        // Read eligibility only after entering the SQLite write transaction that owns the queue changes.
        var libraries = await dbContext
            .PlexLibraries.WhereCanSync(dbContext)
            .Where(x => command.PlexLibraryIds.Contains(x.Id))
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.Type,
                x.SyncedAt,
            })
            .ToListAsync(cancellationToken);
        if (libraries.Count == 0)
            return ([], false);

        var libraryIds = libraries.Select(x => x.Id).ToList();
        var queue = (
            await dbContext
                .LibrarySyncJobQueues.IgnoreIsEnabledFilter()
                .Where(x => libraryIds.Contains(x.PlexLibraryId))
                .ToListAsync(cancellationToken)
        ).ToDictionary(x => (x.PlexServerId, x.PlexLibraryId));

        var now = DateTime.UtcNow;
        var cutoff = now.AddHours(-3);
        var itemsToAdd = new List<LibrarySyncJobQueue>();
        var itemsToReset = new List<int>();
        var itemsToPromote = new List<int>();
        var shouldDispatch = false;
        foreach (var library in libraries)
        {
            if (!queue.TryGetValue((library.PlexServerId, library.Id), out var item))
            {
                if (command.ForceLibrarySync || library.SyncedAt is null || library.SyncedAt <= cutoff)
                {
                    itemsToAdd.Add(
                        new LibrarySyncJobQueue
                        {
                            PlexLibraryId = library.Id,
                            PlexServerId = library.PlexServerId,
                            Priority = GetPriority(library.Type),
                            Status = LibrarySyncJobStatus.Queued,
                            CreatedAt = now,
                            ForceMediaRefresh = command.ForceMediaRefresh,
                        }
                    );
                }
                continue;
            }

            if (item.Status is LibrarySyncJobStatus.Queued or LibrarySyncJobStatus.Processing)
                shouldDispatch = true;

            var reset =
                item.Status == LibrarySyncJobStatus.Failed
                || (
                    item.Status == LibrarySyncJobStatus.Cancelled
                    && (
                        item.ResumePending
                        || command.CancelledLibraryIdsToResume is null
                        || command.CancelledLibraryIdsToResume.Contains(library.Id)
                    )
                )
                || (
                    item.Status == LibrarySyncJobStatus.Completed
                    && (command.ForceLibrarySync || item.CompletedAt <= cutoff || library.SyncedAt is null)
                );
            if (reset)
                itemsToReset.Add(library.Id);
            if (
                command.ForceMediaRefresh
                && !item.ForceMediaRefresh
                && (reset || item.Status == LibrarySyncJobStatus.Queued)
            )
                itemsToPromote.Add(library.Id);
        }

        var resetAdmissions =
            itemsToReset.Count == 0
                ? []
                : await dbContext.LibrarySyncJobQueues.ResetLibrarySyncJobQueue(itemsToReset, cancellationToken);
        if (itemsToPromote.Count > 0)
        {
            await dbContext
                .LibrarySyncJobQueues.Where(x =>
                    itemsToPromote.Contains(x.PlexLibraryId) && x.Status == LibrarySyncJobStatus.Queued
                )
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.ForceMediaRefresh, true), cancellationToken);
        }

        if (itemsToAdd.Count > 0)
        {
            dbContext.LibrarySyncJobQueues.AddRange(itemsToAdd);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        itemsToAdd.AddRange(resetAdmissions);
        if (command.ForceLibrarySync && itemsToAdd.Count > 0)
        {
            var admittedIds = itemsToAdd.Select(x => x.PlexLibraryId).ToList();
            await dbContext
                .PlexLibraries.Where(x => admittedIds.Contains(x.Id))
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.Outdated, true), cancellationToken);
        }

        var mediaTypes = libraries.ToDictionary(x => x.Id, x => x.Type);
        return (
            itemsToAdd.Select(x => (x, mediaTypes[x.PlexLibraryId])).ToList(),
            shouldDispatch || itemsToAdd.Count > 0
        );
    }

    private static int GetPriority(PlexMediaType type)
    {
        return type switch
        {
            PlexMediaType.Movie => 1,
            PlexMediaType.TvShow => 2,
            _ => 3,
        };
    }
}
