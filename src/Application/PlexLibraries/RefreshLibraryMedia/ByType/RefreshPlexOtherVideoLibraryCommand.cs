namespace Reaparr.Application;

public record RefreshPlexOtherVideoLibraryCommand(
    InsertMediaMetaDataCommandResponse LibraryMetadata,
    bool ForceMediaRefresh = false
) : ICommand<Result<PlexLibrary>>;

public class RefreshPlexOtherVideoLibraryCommandValidator : AbstractValidator<RefreshPlexOtherVideoLibraryCommand>
{
    public RefreshPlexOtherVideoLibraryCommandValidator()
    {
        RuleFor(x => x.LibraryMetadata).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibraryId).GreaterThan(0);
        RuleFor(x => x.LibraryMetadata.PlexLibrary.Type).Equal(PlexMediaType.OtherVideos);
    }
}

public class RefreshPlexOtherVideoLibraryCommandHandler
    : ICommandHandler<RefreshPlexOtherVideoLibraryCommand, Result<PlexLibrary>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContext _dbContext;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly INotificationIntegration _notifications;

    public RefreshPlexOtherVideoLibraryCommandHandler(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        ILibrarySyncProgressStore librarySyncProgressStore,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<RefreshPlexOtherVideoLibraryCommandHandler>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _librarySyncProgressStore = librarySyncProgressStore;
        _notifications = notifications;
    }

    public async Task<Result<PlexLibrary>> ExecuteAsync(
        RefreshPlexOtherVideoLibraryCommand command,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        var plexLibrary = command.LibraryMetadata.PlexLibrary;
        var plexLibraryId = command.LibraryMetadata.PlexLibraryId;
        var syncResult = await Result.Try(() =>
            _commandExecutor.Send(
                new SyncPlexOtherVideosCommand(command.LibraryMetadata, command.ForceMediaRefresh),
                cancellationToken
            )
        );

        if (syncResult.IsCancelled)
            return syncResult.ToResult().LogIfFailed();

        if (syncResult.IsFailed)
        {
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, syncResult.ToResult());
            return syncResult.ToResult().LogIfFailed();
        }

        _notifications.TrackLibraryMediaChanged(syncResult.Value);

        var optimizationResult = await _commandExecutor.Send(
            new ScheduleOptimizeDatabaseJobCommand { ChangedItemCount = syncResult.Value.ChangedItemCount },
            cancellationToken
        );
        optimizationResult.LogIfFailed();

        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.OtherVideos,
                Received = plexLibrary.OtherVideos.Count,
                Total = plexLibrary.OtherVideos.Count,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        var rebuildResult = await _commandExecutor.Send(
            new QueueMediaOverviewRebuildCommand(PlexMediaType.OtherVideos),
            cancellationToken
        );
        rebuildResult.LogIfFailed();

        var plexLibraryDb = await _dbContext.PlexLibraries.GetAsync(plexLibraryId, cancellationToken);
        if (plexLibraryDb is null)
            return ResultExtensions.EntityNotFound(nameof(PlexLibrary), plexLibraryId);

        var report = syncResult.Value;
        _log.ForContext("EventName", "LibrarySynchronized")
            .Here()
            .Information(
                "Synchronized {MediaType} library {PlexLibraryId} in {DurationMs} ms: received {Received}, created {Created}, updated {Updated}, deleted {Deleted}, unchanged {Unchanged}",
                PlexMediaType.OtherVideos,
                plexLibraryId,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                plexLibrary.OtherVideos.Count,
                report.CreatedOtherVideos,
                report.UpdatedOtherVideos,
                report.DeletedOtherVideos,
                report.UnchangedOtherVideos
            );
        return Result.Ok(plexLibraryDb);
    }
}
