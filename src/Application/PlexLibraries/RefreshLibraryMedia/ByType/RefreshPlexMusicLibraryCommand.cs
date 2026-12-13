namespace Reaparr.Application;

public record RefreshPlexMusicLibraryCommand(
    InsertMediaMetaDataCommandResponse LibraryMetadata,
    bool ForceMediaRefresh = false
) : ICommand<Result<PlexLibrary>>;

public class RefreshPlexMusicLibraryCommandValidator : AbstractValidator<RefreshPlexMusicLibraryCommand>
{
    public RefreshPlexMusicLibraryCommandValidator()
    {
        RuleFor(x => x.LibraryMetadata).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibraryId).GreaterThan(0);
        RuleFor(x => x.LibraryMetadata.PlexLibrary.Type).Equal(PlexMediaType.MusicArtist);
    }
}

public class RefreshPlexMusicLibraryCommandHandler
    : ICommandHandler<RefreshPlexMusicLibraryCommand, Result<PlexLibrary>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContext _dbContext;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly INotificationIntegration _notifications;

    public RefreshPlexMusicLibraryCommandHandler(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        ILibrarySyncProgressStore librarySyncProgressStore,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<RefreshPlexMusicLibraryCommandHandler>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _librarySyncProgressStore = librarySyncProgressStore;
        _notifications = notifications;
    }

    public async Task<Result<PlexLibrary>> ExecuteAsync(
        RefreshPlexMusicLibraryCommand command,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        var plexLibrary = command.LibraryMetadata.PlexLibrary;
        var plexLibraryId = command.LibraryMetadata.PlexLibraryId;

        var albumsResult = await Result.Try(() =>
            _commandExecutor.Send(
                new GetLibraryMediaFromPlexApiCommand(plexLibrary, PlexMediaType.MusicAlbum),
                cancellationToken
            )
        );

        if (albumsResult.IsCancelledOrFailed)
            return await PublishMusicRefreshFailureAsync(plexLibraryId, albumsResult.ToResult());

        var albumMetadataResult = await Result.Try(() =>
            _commandExecutor.Send(
                new InsertMediaMetaDataCommand(
                    new LibraryMetadata(plexLibrary) { Countries = albumsResult.Value.Countries }
                ),
                cancellationToken
            )
        );

        if (albumMetadataResult.IsCancelledOrFailed)
            return await PublishMusicRefreshFailureAsync(plexLibraryId, albumMetadataResult.ToResult());

        foreach (var (key, country) in albumMetadataResult.Value.PlexCountries)
            command.LibraryMetadata.PlexCountries[key] = country;

        var tracksResult = await Result.Try(() =>
            _commandExecutor.Send(
                new GetLibraryMediaFromPlexApiCommand(plexLibrary, PlexMediaType.MusicTrack),
                cancellationToken
            )
        );

        if (tracksResult.IsCancelledOrFailed)
            return await PublishMusicRefreshFailureAsync(plexLibraryId, tracksResult.ToResult());

        var albums = albumsResult.Value.Library.Albums;
        var tracks = tracksResult.Value.Library.Tracks;
        var treeResult = BuildMusicTree(plexLibrary, albums, tracks);
        if (treeResult.IsFailed)
        {
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, treeResult);
            return treeResult.LogIfFailed();
        }

        var artistCount = plexLibrary.Music.Count;
        var albumCount = albums.Count;
        var trackCount = tracks.Count;
        var syncResult = await Result.Try(() =>
            _commandExecutor.Send(
                new SyncPlexMusicCommand(command.LibraryMetadata, command.ForceMediaRefresh),
                cancellationToken
            )
        );

        if (syncResult.IsCancelledOrFailed)
            return await PublishMusicRefreshFailureAsync(plexLibraryId, syncResult.ToResult());

        _notifications.TrackLibraryMediaChanged(syncResult.Value);

        var comparisonResult = await ReconcileMusicComparisonStateAsync(command, syncResult.Value, cancellationToken);
        if (comparisonResult.IsCancelledOrFailed)
            return comparisonResult;

        var optimizationResult = await _commandExecutor.Send(
            new ScheduleOptimizeDatabaseJobCommand { ChangedItemCount = syncResult.Value.ChangedItemCount },
            cancellationToken
        );
        optimizationResult.LogIfFailed();

        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.MusicArtist,
                Received = artistCount,
                Total = artistCount,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.MusicAlbum,
                Received = albumCount,
                Total = albumCount,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.MusicTrack,
                Received = trackCount,
                Total = trackCount,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        var rebuildResult = await _commandExecutor.Send(
            new QueueMediaOverviewRebuildCommand(PlexMediaType.MusicArtist),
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
                PlexMediaType.MusicArtist,
                plexLibraryId,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                artistCount + albumCount + trackCount,
                report.CreatedArtists + report.CreatedAlbums + report.CreatedTracks,
                report.UpdatedArtists + report.UpdatedAlbums + report.UpdatedTracks,
                report.DeletedArtists + report.DeletedAlbums + report.DeletedTracks,
                report.UnchangedArtists + report.UnchangedAlbums + report.UnchangedTracks
            );
        return Result.Ok(plexLibraryDb);
    }

    private async Task<Result> PublishMusicRefreshFailureAsync(int plexLibraryId, Result result)
    {
        if (!result.IsCancelled)
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, result);
        return result.LogIfFailed();
    }

    private async Task<Result> ReconcileMusicComparisonStateAsync(
        RefreshPlexMusicLibraryCommand command,
        CrudMusicReport report,
        CancellationToken cancellationToken
    )
    {
        var plexLibraryId = command.LibraryMetadata.PlexLibraryId;
        var requiresInvalidation = command.ForceMediaRefresh || report.ChangedItemCount > 0;
        if (!requiresInvalidation)
        {
            // Failed invalidation leaves committed media outdated, even when the retry changes no rows.
            requiresInvalidation = await _dbContext
                .PlexLibraries.Where(x => x.Id == plexLibraryId)
                .AnyAsync(x => x.Outdated, CancellationToken.None);
        }
        if (!requiresInvalidation)
            return Result.Ok();

        var comparisonResult = await Result.Try(() =>
            _commandExecutor.Send(new InvalidateLibraryComparisonJobsCommand([plexLibraryId]), cancellationToken)
        );
        if (!comparisonResult.IsCancelledOrFailed)
            return comparisonResult;

        using var finalizationCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var finalizationToken = finalizationCancellation.Token;
        var optimizationAfterFailure = await Result.Try(() =>
            _commandExecutor.Send(
                new ScheduleOptimizeDatabaseJobCommand { ChangedItemCount = report.ChangedItemCount },
                finalizationToken
            )
        );
        optimizationAfterFailure.LogIfFailed();
        var rebuildAfterFailure = await Result.Try(() =>
            _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(PlexMediaType.MusicArtist), finalizationToken)
        );
        rebuildAfterFailure.LogIfFailed();
        var progressAfterFailure = await Result.Try(async Task () =>
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, comparisonResult)
        );
        progressAfterFailure.LogIfFailed();
        return comparisonResult.LogIfFailed();
    }

    private static Result BuildMusicTree(
        PlexLibrary library,
        ICollection<PlexMusicAlbum> albums,
        ICollection<PlexMusicTrack> tracks
    )
    {
        var artistKeys = library.Music.Select(x => x.PlexApiRatingKey).ToHashSet();
        var missingAlbum = albums.FirstOrDefault(x => !artistKeys.Contains(x.ParentKey));
        if (missingAlbum is not null)
            return Result.Fail(
                "Album {PlexApiRatingKey} has an unknown artist {ParentKey}",
                missingAlbum.PlexApiRatingKey,
                missingAlbum.ParentKey
            );

        var albumKeys = albums.Select(x => x.PlexApiRatingKey).ToHashSet();
        var missingTrack = tracks.FirstOrDefault(x => !albumKeys.Contains(x.ParentKey));
        if (missingTrack is not null)
            return Result.Fail(
                "Track {PlexApiRatingKey} has an unknown album {ParentKey}",
                missingTrack.PlexApiRatingKey,
                missingTrack.ParentKey
            );

        var albumsByArtist = albums.GroupBy(x => x.ParentKey).ToDictionary(x => x.Key, x => x.ToList());
        var tracksByAlbum = tracks.GroupBy(x => x.ParentKey).ToDictionary(x => x.Key, x => x.ToList());

        foreach (var artist in library.Music)
        {
            artist.Albums.Clear();
            if (albumsByArtist.TryGetValue(artist.PlexApiRatingKey, out var artistAlbums))
            {
                foreach (var album in artistAlbums)
                {
                    album.PlexArtist = artist;
                    album.Tracks.Clear();

                    if (tracksByAlbum.TryGetValue(album.PlexApiRatingKey, out var albumTracks))
                    {
                        foreach (var track in albumTracks)
                        {
                            track.PlexAlbum = album;
                            album.Tracks.Add(track);
                        }
                    }

                    album.ChildCount = album.Tracks.Count;
                    album.Duration = album.Tracks.Sum(x => x.Duration);
                    album.MediaSize = album.Tracks.Sum(x => x.MediaSize);
                    artist.Albums.Add(album);
                }
            }

            artist.ChildCount = artist.Albums.Count;
            artist.Duration = artist.Albums.Sum(x => x.Duration);
            artist.MediaSize = artist.Albums.Sum(x => x.MediaSize);
        }

        return Result.Ok();
    }
}
