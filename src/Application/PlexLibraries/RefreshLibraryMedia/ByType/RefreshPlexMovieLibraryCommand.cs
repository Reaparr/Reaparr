namespace Reaparr.Application;

public record RefreshPlexMovieLibraryCommand(
    InsertMediaMetaDataCommandResponse LibraryMetadata,
    bool ForceMediaRefresh = false
) : ICommand<Result<PlexLibrary>>;

public class RefreshPlexMovieLibraryCommandValidator : AbstractValidator<RefreshPlexMovieLibraryCommand>
{
    public RefreshPlexMovieLibraryCommandValidator()
    {
        RuleFor(x => x.LibraryMetadata).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibraryId).GreaterThan(0);
    }
}

public class RefreshPlexMovieLibraryCommandHandler
    : ICommandHandler<RefreshPlexMovieLibraryCommand, Result<PlexLibrary>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContext _dbContext;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly INotificationIntegration _notifications;

    public RefreshPlexMovieLibraryCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ILibrarySyncProgressStore librarySyncProgressStore,
        ICommandExecutor commandExecutor,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<RefreshPlexMovieLibraryCommandHandler>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _librarySyncProgressStore = librarySyncProgressStore;
        _notifications = notifications;
    }

    public async Task<Result<PlexLibrary>> ExecuteAsync(
        RefreshPlexMovieLibraryCommand command,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        var plexLibrary = command.LibraryMetadata.PlexLibrary;
        var plexLibraryId = command.LibraryMetadata.PlexLibraryId;
        var movieCount = plexLibrary.Movies.Count;

        var syncResult = await _commandExecutor.Send(
            new SyncPlexMoviesCommand(command.LibraryMetadata, command.ForceMediaRefresh),
            cancellationToken
        );

        if (syncResult.IsCancelled)
            return syncResult.ToResult();

        if (syncResult.IsFailed)
        {
            // Report movies as not yet synced on failure
            await _librarySyncProgressStore.UpdateItemAsync(
                plexLibraryId,
                new LibraryProgressItem
                {
                    MediaType = PlexMediaType.Movie,
                    Received = 0,
                    Total = movieCount,
                    TimeRemaining = TimeSpan.Zero,
                }
            );

            return syncResult.ToResult().LogIfFailed();
        }

        var report = syncResult.Value;
        _notifications.TrackLibraryMediaChanged(report);

        var optimizationResult = await _commandExecutor.Send(
            new ScheduleOptimizeDatabaseJobCommand
            {
                ChangedItemCount = report.CreatedMovies + report.UpdatedMovies + report.DeletedMovies,
            },
            cancellationToken
        );
        optimizationResult.LogIfFailed();

        // Report movies as successfully synced
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Movie,
                Received = movieCount,
                Total = movieCount,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        var rebuildResult = await _commandExecutor.Send(
            new QueueMediaOverviewRebuildCommand(PlexMediaType.Movie),
            cancellationToken
        );
        rebuildResult.LogIfFailed();

        // Refresh the PlexLibrary from the database to ensure we have the latest data
        var plexLibraryDb = await _dbContext.PlexLibraries.GetAsync(plexLibraryId, cancellationToken);
        if (plexLibraryDb is null)
            return ResultExtensions.EntityNotFound(nameof(PlexLibrary), plexLibraryId);

        _log.ForContext("EventName", "LibrarySynchronized")
            .Here()
            .Information(
                "Synchronized {MediaType} library {PlexLibraryId} in {DurationMs} ms: received {Received}, created {Created}, updated {Updated}, deleted {Deleted}, unchanged {Unchanged}",
                PlexMediaType.Movie,
                plexLibraryId,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                movieCount,
                report.CreatedMovies,
                report.UpdatedMovies,
                report.DeletedMovies,
                report.UnchangedMovies
            );
        return Result.Ok(plexLibraryDb);
    }
}
