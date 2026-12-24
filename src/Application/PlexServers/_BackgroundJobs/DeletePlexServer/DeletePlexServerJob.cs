namespace Reaparr.Application;

public sealed record DeletePlexServerJobUpdateDTO(
    int PlexServerId,
    int DeletedCount = 0,
    int TotalCount = 0,
    string ServerName = "",
    PlexServerDeletionCategory Category = PlexServerDeletionCategory.None
);

[DisallowConcurrentExecution]
public sealed class DeletePlexServerJob : IJob
{
    private const int BATCH_SIZE = 250;
    private const int SLOW_WRITE_MS = 250;
    private const int BROADCAST_INTERVAL_MS = 500;
    private readonly ILogger _log;
    private readonly IReaparrDbContext _db;
    private readonly ICommandExecutor _commands;
    private readonly IProgressHubService _progress;
    private readonly PlexServerDeletionProgressStore _snapshots;
    private readonly INotificationHubService _notifications;
    private readonly IEventPublisher _events;
    private readonly ITelemetry _telemetry;

    public DeletePlexServerJob(
        ILogger log,
        IReaparrDbContext db,
        ICommandExecutor commands,
        IProgressHubService progress,
        PlexServerDeletionProgressStore snapshots,
        INotificationHubService notifications,
        IEventPublisher events,
        ITelemetry telemetry
    )
    {
        _db = db;
        _commands = commands;
        _progress = progress;
        _snapshots = snapshots;
        _notifications = notifications;
        _events = events;
        _telemetry = telemetry;
        _log = log.ForContext<DeletePlexServerJob>();
    }

    public static JobKey GetJobKey(int serverId) =>
        new($"{nameof(JobTypes.DeletePlexServerJob)}_{serverId}", nameof(JobTypes.DeletePlexServerJob));

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(
            TelemetryActivity.DeletePlexServer,
            context.GetTelemetryContext()
        );
        try
        {
            await RunAsync(context, cancellationToken);
        }
        finally
        {
            _snapshots.Remove(context.FireInstanceId);
        }
    }

    private async Task RunAsync(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var input = context.GetRequiredPayload<DeletePlexServerJobUpdateDTO>();
        if (input.IsCancelledOrFailed)
        {
            context.SetResult(JobStatus.Failed, input);
            return;
        }

        var payload = input.Value;
        var serverId = payload.PlexServerId;
        var target = _db.PlexServers.IgnoreIsEnabledAndDeletionStateFilters().Where(x => x.Id == serverId);
        var pending = target.Where(x => x.DeletionState == PlexServerDeletionState.Deleting);
        var started = Stopwatch.GetTimestamp();
        var lastBroadcast = started;
        int total;
        var batches = 0;
        var slowestBatchMs = 0d;
        var batchWriteMs = 0d;
        var progressMs = 0d;
        var broadcasts = 0;
        var cascadeMs = 0d;
        PlexServer? deleted = null;
        var result = await Result.Try(async Task<Result> () =>
        {
            await target
                .Where(x => x.DeletionState == PlexServerDeletionState.Pending)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Deleting),
                    cancellationToken
                );
            var server = await pending.Include(x => x.PlexAccountServers).SingleOrDefaultAsync(cancellationToken);
            if (server is null)
                return Result.Fail("No matching server deletion is pending.").LogError();

            _log.Here()
                .Information(
                    "Started deletion for Plex server {PlexServerId}, fire {FireInstanceId}",
                    serverId,
                    context.FireInstanceId
                );
            await RefreshAsync();
            // Admission and the processing claim both check server visibility inside their write.
            // Drain jobs admitted before the deletion claim before counting or removing any media.
            var drainStart = Stopwatch.GetTimestamp();
            var activeSyncs = await _db
                .LibrarySyncJobQueues.Where(x =>
                    x.PlexServerId == serverId
                    && (x.Status == LibrarySyncJobStatus.Queued || x.Status == LibrarySyncJobStatus.Processing)
                )
                .Select(x => x.PlexLibraryId)
                .ToListAsync(cancellationToken);
            foreach (var id in activeSyncs)
            {
                var cancelled = await _commands.Send(new CancelLibrarySyncJobCommand(id), cancellationToken);
                if (cancelled.IsCancelledOrFailed)
                    return cancelled;
            }

            if (activeSyncs.Count > 0)
                _log.Here()
                    .Debug(
                        "Drained {SyncCount} library syncs for Plex server {PlexServerId} in {DrainMs} ms",
                        activeSyncs.Count,
                        serverId,
                        Stopwatch.GetElapsedTime(drainStart).TotalMilliseconds
                    );

            var inventoryStart = Stopwatch.GetTimestamp();
            var episodes = _db.PlexTvShowEpisodes.Where(x => x.PlexServerId == serverId);
            var seasons = _db.PlexTvShowSeason.Where(x => x.PlexServerId == serverId);
            var shows = _db.PlexTvShows.Where(x => x.PlexServerId == serverId);
            var movies = _db.PlexMovies.Where(x => x.PlexServerId == serverId);
            var tracks = _db.PlexMusicTracks.Where(x => x.PlexServerId == serverId);
            var albums = _db.PlexMusicAlbums.Where(x => x.PlexServerId == serverId);
            var artists = _db.PlexMusicArtists.Where(x => x.PlexServerId == serverId);
            var videos = _db.PlexOtherVideos.Where(x => x.PlexServerId == serverId);
            var photos = _db.PlexPhotoMediaData.Where(x => x.PlexServerId == serverId);
            var photoAlbums = _db.PlexPhotoAlbums.Where(x => x.PlexServerId == serverId);
            var folders = _db.PlexPhotoFolders.Where(x => x.PlexServerId == serverId);
            var episodeCount = await episodes.CountAsync(cancellationToken);
            var seasonCount = await seasons.CountAsync(cancellationToken);
            var showCount = await shows.CountAsync(cancellationToken);
            var movieCount = await movies.CountAsync(cancellationToken);
            var trackCount = await tracks.CountAsync(cancellationToken);
            var albumCount = await albums.CountAsync(cancellationToken);
            var artistCount = await artists.CountAsync(cancellationToken);
            var videoCount = await videos.CountAsync(cancellationToken);
            var photoCount = await photos.CountAsync(cancellationToken);
            var photoAlbumCount = await photoAlbums.CountAsync(cancellationToken);
            var folderCount = await folders.CountAsync(cancellationToken);
            total =
                episodeCount
                + seasonCount
                + showCount
                + movieCount
                + trackCount
                + albumCount
                + artistCount
                + videoCount
                + photoCount
                + photoAlbumCount
                + folderCount;
            _log.Here()
                .Debug(
                    "Inventoried {TotalCount} media rows for Plex server {PlexServerId} in {InventoryMs} ms",
                    total,
                    serverId,
                    Stopwatch.GetElapsedTime(inventoryStart).TotalMilliseconds
                );

            // Commit leaves before parents; never hold one write transaction across the entire catalog.
            var episodeResult = await DeleteBatchesAsync(episodes, PlexServerDeletionCategory.Episodes, episodeCount);
            if (episodeResult.IsCancelledOrFailed)
                return episodeResult;
            await DeleteBatchesAsync(seasons, PlexServerDeletionCategory.Seasons, seasonCount);
            await DeleteBatchesAsync(shows, PlexServerDeletionCategory.Shows, showCount);
            var movieResult = await DeleteBatchesAsync(movies, PlexServerDeletionCategory.Movies, movieCount);
            if (movieResult.IsCancelledOrFailed)
                return movieResult;
            await DeleteBatchesAsync(tracks, PlexServerDeletionCategory.Tracks, trackCount);
            await DeleteBatchesAsync(albums, PlexServerDeletionCategory.Albums, albumCount);
            await DeleteBatchesAsync(artists, PlexServerDeletionCategory.Artists, artistCount);
            await DeleteBatchesAsync(videos, PlexServerDeletionCategory.Videos, videoCount);
            await DeleteBatchesAsync(photos, PlexServerDeletionCategory.Photos, photoCount);
            await DeleteBatchesAsync(photoAlbums, PlexServerDeletionCategory.PhotoAlbums, photoAlbumCount);
            await DeleteBatchesAsync(
                folders.Where(x => !x.Children.Any()),
                PlexServerDeletionCategory.Folders,
                folderCount
            );

            await ReportAsync(PlexServerDeletionCategory.Finalizing);
            var cascadeStart = Stopwatch.GetTimestamp();
            var removed = await pending.ExecuteDeleteAsync(cancellationToken);
            cascadeMs = Stopwatch.GetElapsedTime(cascadeStart).TotalMilliseconds;
            WarnSlowWrite(cascadeMs);
            if (removed != 1)
                return Result.Fail("Server deletion lost its claim.").LogError();
            deleted = server;
            return Result.Ok();
        });

        var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var status =
            result.IsSuccess ? JobStatus.Completed
            : cancellationToken.IsCancellationRequested ? JobStatus.Cancelled
            : JobStatus.Failed;
        context.Result = new BackgroundJobResult(status, result.Errors.FirstOrDefault()?.Message)
        {
            CronUpdate = Update(status),
        };
        if (status == JobStatus.Cancelled)
        {
            _log.Here()
                .Information(
                    "Interrupted deletion for Plex server {PlexServerId} after {DeletedCount} rows; claim retained for restart",
                    serverId,
                    payload.DeletedCount
                );
            return;
        }

        if (status == JobStatus.Failed)
        {
            _telemetry.CaptureErrors(result, TelemetryActivity.DeletePlexServer);
            var error = result.Errors.FirstOrDefault()?.Message ?? "Cleanup was cancelled.";
            _log.Here()
                .Error(
                    "Plex server {PlexServerId} deletion failed during {Category} after {DeletedCount}/{TotalCount} rows in {ElapsedMs} ms: {ErrorMessage}",
                    serverId,
                    payload.Category,
                    payload.DeletedCount,
                    payload.TotalCount,
                    elapsedMs,
                    error
                );
            var markFailedResult = await Result.Try(() =>
                target
                    .Where(x =>
                        x.DeletionState == PlexServerDeletionState.Deleting
                        || x.DeletionState == PlexServerDeletionState.Pending
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Failed),
                        CancellationToken.None
                    )
            );
            markFailedResult.LogIfFailed();
            var failure = Result.Fail("Plex server {PlexServerId} deletion failed: {ErrorMessage}", serverId, error);
            var publishResult = await Result.Try(() =>
                _events.PublishAsync(new SendNotificationResult(failure), Mode.WaitForAll, CancellationToken.None)
            );
            publishResult.LogIfFailed();
        }
        else if (deleted is not null)
        {
            _log.Here()
                .Information(
                    "Deleted Plex server {PlexServerId} in {ElapsedMs} ms; deleted {DeletedCount}/{TotalCount} media rows in {BatchCount} batches, slowest {SlowestBatchMs} ms, final cascade {CascadeMs} ms; batch calls {BatchWriteMs} ms, {BroadcastCount} progress broadcasts in {ProgressMs} ms",
                    serverId,
                    elapsedMs,
                    payload.DeletedCount,
                    payload.TotalCount,
                    batches,
                    slowestBatchMs,
                    cascadeMs,
                    batchWriteMs,
                    broadcasts,
                    progressMs
                );
            _telemetry.PlexServerChanged(TelemetryAction.Delete, serverId, deleted);
        }
        var rebuild = await _commands.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None);
        rebuild.LogIfFailed();

        JobStatusUpdate<DeletePlexServerJobUpdateDTO> Update(JobStatus state) =>
            new(JobTypes.DeletePlexServerJob, state, payload, context.FireInstanceId, context.FireTimeUtc.UtcDateTime);

        async Task ReportAsync(PlexServerDeletionCategory category, int removed = 0, bool force = false)
        {
            payload = payload with
            {
                Category = category,
                TotalCount = total,
                DeletedCount = payload.DeletedCount + removed,
            };
            _snapshots.Set(context.FireInstanceId, payload);
            if (
                removed > 0
                && !force
                && Stopwatch.GetElapsedTime(lastBroadcast).TotalMilliseconds < BROADCAST_INTERVAL_MS
            )
                return;
            lastBroadcast = Stopwatch.GetTimestamp();
            var sent = await Result.Try(() => _progress.SendJobStatusUpdateAsync(Update(JobStatus.Started)));
            progressMs += Stopwatch.GetElapsedTime(lastBroadcast).TotalMilliseconds;
            broadcasts++;
            sent.LogIfFailed();
        }

        void WarnSlowWrite(double durationMs)
        {
            if (durationMs >= SLOW_WRITE_MS)
                _log.Here()
                    .Warning(
                        "Slow SQLite deletion write for Plex server {PlexServerId} during {Category}: {WriteMs} ms",
                        serverId,
                        payload.Category,
                        durationMs
                    );
        }

        async Task<Result> DeleteBatchesAsync<T>(IQueryable<T> rows, PlexServerDeletionCategory category, int expected)
            where T : BaseEntity
        {
            if (expected == 0)
                return Result.Ok();
            await ReportAsync(category);
            var categoryStart = Stopwatch.GetTimestamp();
            var batch = rows.OrderBy(x => x.Id).Take(BATCH_SIZE);
            var ids = batch.Select(x => x.Id);
            var removed = 0;
            while (removed < expected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var batchStart = Stopwatch.GetTimestamp();
                int count;
                if (category is PlexServerDeletionCategory.Movies or PlexServerDeletionCategory.Episodes)
                {
                    // The ordered subquery must identify the same parents until every child write commits.
                    var write = await _db.ExecuteTransactionAsync(
                        async (db, token) =>
                        {
                            if (category == PlexServerDeletionCategory.Movies)
                            {
                                await db
                                    .PlexMovieData.Where(x => ids.Contains(x.PlexMovieId))
                                    .ExecuteDeleteAsync(token);
                                await db
                                    .PlexMovieActors.Where(x => ids.Contains(x.PlexMovieId))
                                    .ExecuteDeleteAsync(token);
                                await db
                                    .PlexMovieCountries.Where(x => ids.Contains(x.PlexMovieId))
                                    .ExecuteDeleteAsync(token);
                                await db
                                    .PlexMovieGenres.Where(x => ids.Contains(x.PlexMovieId))
                                    .ExecuteDeleteAsync(token);
                                await db
                                    .MediaOverviewMovieSnapshots.Where(x => ids.Contains(x.PlexMovieId))
                                    .ExecuteDeleteAsync(token);
                                await db
                                    .PlexMovieComparisons.Where(x => ids.Contains(x.RemotePlexMediaId))
                                    .ExecuteDeleteAsync(token);
                            }
                            else
                            {
                                await db
                                    .PlexTvShowEpisodeData.Where(x => ids.Contains(x.PlexTvShowEpisodeId))
                                    .ExecuteDeleteAsync(token);
                                await db
                                    .PlexEpisodeComparisons.Where(x => ids.Contains(x.RemotePlexMediaId))
                                    .ExecuteDeleteAsync(token);
                            }
                            return await batch.ExecuteDeleteAsync(token);
                        },
                        cancellationToken
                    );
                    if (write.IsCancelledOrFailed)
                        return write.ToResult();
                    count = write.Value;
                }
                else
                    count = await batch.ExecuteDeleteAsync(cancellationToken);
                var duration = Stopwatch.GetElapsedTime(batchStart).TotalMilliseconds;
                WarnSlowWrite(duration);
                if (count == 0)
                    throw new InvalidOperationException(
                        $"Deletion stalled in {category} after {removed} of {expected} rows."
                    );
                batches++;
                batchWriteMs += duration;
                slowestBatchMs = Math.Max(slowestBatchMs, duration);
                removed += count;
                await ReportAsync(category, count, force: batches == 1 && removed < expected);
            }
            _log.Here()
                .Debug(
                    "Deleted {CategoryCount} {Category} for Plex server {PlexServerId} in {CategoryMs} ms",
                    removed,
                    category,
                    serverId,
                    Stopwatch.GetElapsedTime(categoryStart).TotalMilliseconds
                );
            return Result.Ok();
        }
    }

    private async Task RefreshAsync()
    {
        var sent = await Result.Try(() =>
            _notifications.SendRefreshNotificationAsync([
                RefreshDataType.PlexServer,
                RefreshDataType.PlexServerConnection,
                RefreshDataType.PlexLibrary,
                RefreshDataType.PlexLibrarySyncStatus,
                RefreshDataType.PlexAccount,
                RefreshDataType.DownloadTasks,
            ])
        );
        sent.LogIfFailed();
    }
}
