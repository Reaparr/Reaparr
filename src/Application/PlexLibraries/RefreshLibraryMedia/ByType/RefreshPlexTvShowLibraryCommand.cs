namespace Reaparr.Application;

public record RefreshPlexTvShowLibraryCommand(
    InsertMediaMetaDataCommandResponse LibraryMetadata,
    bool ForceMediaRefresh = false
) : ICommand<Result<PlexLibrary>>;

public class RefreshPlexTvShowLibraryCommandValidator : AbstractValidator<RefreshPlexTvShowLibraryCommand>
{
    public RefreshPlexTvShowLibraryCommandValidator()
    {
        RuleFor(x => x.LibraryMetadata).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary.Type)
            .Equal(PlexMediaType.TvShow)
            .WithMessage("PlexLibrary must be of type TvShow to continue with the refresh process.");
        RuleFor(x => x.LibraryMetadata.PlexLibrary.TvShows).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibraryId).GreaterThan(0);
    }
}

public class RefreshPlexTvShowLibraryCommandHandler
    : ICommandHandler<RefreshPlexTvShowLibraryCommand, Result<PlexLibrary>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IReaparrDbContext _dbContext;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly INotificationIntegration _notifications;

    public RefreshPlexTvShowLibraryCommandHandler(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContext dbContext,
        ILibrarySyncProgressStore librarySyncProgressStore,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<RefreshPlexTvShowLibraryCommandHandler>();
        _commandExecutor = commandExecutor;
        _dbContext = dbContext;
        _librarySyncProgressStore = librarySyncProgressStore;
        _notifications = notifications;
    }

    public async Task<Result<PlexLibrary>> ExecuteAsync(
        RefreshPlexTvShowLibraryCommand command,
        CancellationToken cancellationToken
    )
    {
        var plexLibrary = command.LibraryMetadata.PlexLibrary;
        var plexLibraryId = plexLibrary.Id;

        var started = Stopwatch.GetTimestamp();

        // Phase 2 of 5: Season data was retrieved successfully.
        var rawSeasonDataResult = await Result.Try(() =>
            _commandExecutor.Send(new GetAllMediaSeasonsCommand(plexLibrary), cancellationToken)
        );

        if (rawSeasonDataResult.IsCancelled)
            return rawSeasonDataResult.ToResult();

        if (rawSeasonDataResult.IsFailed)
        {
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, rawSeasonDataResult.ToResult());
            return rawSeasonDataResult.ToResult();
        }

        // Phase 3 of 5: Episode data was retrieved successfully.
        var rawEpisodesDataResult = await Result.Try(() =>
            _commandExecutor.Send(new GetAllMediaEpisodesCommand(plexLibrary), cancellationToken)
        );
        if (rawEpisodesDataResult.IsCancelled)
            return rawEpisodesDataResult.ToResult();

        if (rawEpisodesDataResult.IsFailed)
        {
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, rawEpisodesDataResult.ToResult());
            return rawEpisodesDataResult.ToResult();
        }

        // Phase 4 of 5: PlexLibrary media data was parsed successfully.
        var rawSeasonData = rawSeasonDataResult.Value;
        var rawEpisodesData = rawEpisodesDataResult.Value;

        _log.Here().Verbose("Merging all data received from PlexApi for library {PlexLibraryName}", plexLibrary.Name);
        BuildTvShowTree(plexLibrary, plexLibrary.TvShows, rawSeasonData, rawEpisodesData);

        // Write all the tv-show, season and episode to the database
        var syncResult = await Result.Try(() =>
            _commandExecutor.Send(
                new SyncPlexTvShowsCommand(command.LibraryMetadata, command.ForceMediaRefresh),
                cancellationToken
            )
        );
        if (syncResult.IsCancelled)
            return syncResult.ToResult();

        if (syncResult.IsFailed)
        {
            await _librarySyncProgressStore.UpdateErrorAsync(plexLibraryId, syncResult.ToResult());
            return syncResult.ToResult().LogIfFailed();
        }

        _notifications.TrackLibraryMediaChanged(syncResult.Value);

        var optimizationResult = await _commandExecutor.Send(
            new ScheduleOptimizeDatabaseJobCommand
            {
                ChangedItemCount = new List<int>
                {
                    syncResult.Value.CreatedTvShows,
                    syncResult.Value.UpdatedTvShows,
                    syncResult.Value.DeletedTvShows,
                    syncResult.Value.CreatedSeasons,
                    syncResult.Value.UpdatedSeasons,
                    syncResult.Value.DeletedSeasons,
                    syncResult.Value.CreatedEpisodes,
                    syncResult.Value.UpdatedEpisodes,
                    syncResult.Value.DeletedEpisodes,
                }.Sum(),
            },
            cancellationToken
        );

        optimizationResult.LogIfFailed();

        // This is updated in the BuildTvShowTree method
        var totalTvShows = plexLibrary.TvShows.Count;
        var totalSeasons = plexLibrary.TvShows.Sum(x => x.ChildCount);
        var totalEpisodes = plexLibrary.TvShows.Sum(x => x.GrandChildCount);
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.TvShow,
                Received = totalTvShows,
                Total = totalTvShows,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Season,
                Received = totalSeasons,
                Total = totalSeasons,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Episode,
                Received = totalEpisodes,
                Total = totalEpisodes,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        var rebuildResult = await _commandExecutor.Send(
            new QueueMediaOverviewRebuildCommand(PlexMediaType.TvShow),
            cancellationToken
        );
        rebuildResult.LogIfFailed();

        // Refresh the PlexLibrary from the database to ensure we have the latest data
        var plexLibraryDb = await _dbContext.PlexLibraries.GetAsync(plexLibraryId, cancellationToken);
        if (plexLibraryDb is null)
            return ResultExtensions.EntityNotFound(nameof(PlexLibrary), plexLibraryId);

        var report = syncResult.Value;
        _log.ForContext("EventName", "LibrarySynchronized")
            .Here()
            .Information(
                "Synchronized {MediaType} library {PlexLibraryId} in {DurationMs} ms: received {Received}, created {Created}, updated {Updated}, deleted {Deleted}, unchanged {Unchanged}",
                PlexMediaType.TvShow,
                plexLibraryId,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                totalTvShows + totalSeasons + totalEpisodes,
                report.CreatedTvShows + report.CreatedSeasons + report.CreatedEpisodes,
                report.UpdatedTvShows + report.UpdatedSeasons + report.UpdatedEpisodes,
                report.DeletedTvShows + report.DeletedSeasons + report.DeletedEpisodes,
                report.UnchangedTvShows + report.UnchangedSeasons + report.UnchangedEpisodes
            );
        return Result.Ok(plexLibraryDb);
    }

    private void BuildTvShowTree(
        PlexLibrary plexLibrary,
        ICollection<PlexTvShow> rawTvShowData,
        ICollection<PlexTvShowSeason> rawSeasonData,
        ICollection<PlexTvShowEpisode> rawEpisodesData
    )
    {
        var (validSeasons, validEpisodes) = Filter(rawSeasonData, rawEpisodesData, plexLibrary);

        // Plex GUIDs can be shared by distinct library entries; rating keys identify their actual parents.
        var seasonsByTvShowKey = validSeasons.Where(x => x.ParentKey > 0).ToLookup(x => x.ParentKey);
        var seasonsByTvShowGuid = validSeasons
            .Where(x => x.ParentKey <= 0)
            .GroupBy(x => x.ParentGuid!)
            .ToDictionary(x => x.Key, x => x.ToList());
        var episodesBySeasonKey = validEpisodes.Where(x => x.ParentKey > 0).ToLookup(x => x.ParentKey);
        var episodesBySeasonGuid = validEpisodes
            .Where(x => x.ParentKey <= 0)
            .GroupBy(x => x.ParentGuid!)
            .ToDictionary(x => x.Key, x => x.ToList());

        foreach (var plexTvShow in rawTvShowData)
        {
            plexTvShow.PlexLibraryId = plexLibrary.Id;
            plexTvShow.PlexServerId = plexLibrary.PlexServerId;

            // Retrieve and assign seasons for this TV show.
            plexTvShow.Seasons = seasonsByTvShowKey[plexTvShow.PlexApiRatingKey].ToList();
            if (seasonsByTvShowGuid.Remove(plexTvShow.Guid, out var legacySeasons))
                plexTvShow.Seasons.AddRange(legacySeasons);
            plexTvShow.ChildCount = plexTvShow.Seasons.Count;

            foreach (var plexTvShowSeason in plexTvShow.Seasons)
            {
                plexTvShowSeason.PlexLibraryId = plexLibrary.Id;
                plexTvShowSeason.PlexServerId = plexLibrary.PlexServerId;
                plexTvShowSeason.TvShow = plexTvShow;

                // Retrieve and assign episodes for this season.
                var episodes = episodesBySeasonKey[plexTvShowSeason.PlexApiRatingKey].ToList();
                if (episodesBySeasonGuid.Remove(plexTvShowSeason.Guid, out var legacyEpisodes))
                    episodes.AddRange(legacyEpisodes);

                // Set library ID in each episode
                episodes.ForEach(
                    (x) =>
                    {
                        x.PlexLibraryId = plexLibrary.Id;
                        x.PlexServerId = plexLibrary.PlexServerId;
                    }
                );

                plexTvShowSeason.Episodes = episodes;
                plexTvShowSeason.ChildCount = episodes.Count;

                if (plexTvShowSeason.SeasonNumber < 0)
                {
                    var expectedSeasonNumbers = episodes
                        .Where(x => x.ExpectedSeasonNumber >= 0)
                        .Select(x => x.ExpectedSeasonNumber)
                        .Distinct()
                        .ToList();
                    if (expectedSeasonNumbers.Count == 1)
                        plexTvShowSeason.SeasonNumber = expectedSeasonNumbers[0];
                    else if (expectedSeasonNumbers.Count > 1)
                        _log.Here()
                            .Warning(
                                "Season {PlexApiRatingKey} in library {PlexLibraryId} has conflicting episode parent indexes: {ParentIndexes}",
                                plexTvShowSeason.PlexApiRatingKey,
                                plexLibrary.Id,
                                expectedSeasonNumbers
                            );
                }

                // Set the season's year based on the first episode's year
                if (plexTvShowSeason.Year == 0 && episodes.Any())
                    plexTvShowSeason.Year = episodes.First().Year;

                plexTvShowSeason.MediaSize = episodes.Sum(x => x.MediaSize);
                plexTvShowSeason.Duration = episodes.Sum(x => x.Duration);
            }

            plexTvShow.MediaSize = plexTvShow.Seasons.Sum(x => x.MediaSize);
            plexTvShow.Duration = plexTvShow.Seasons.Sum(x => x.Duration);
            plexTvShow.GrandChildCount = plexTvShow.Seasons.Sum(x => x.ChildCount);
        }

        var unresolvedSeasonCount = rawTvShowData.SelectMany(x => x.Seasons).Count(x => x.SeasonNumber < 0);
        var unresolvedEpisodeCount = rawTvShowData
            .SelectMany(x => x.Seasons)
            .SelectMany(x => x.Episodes)
            .Count(x => x.EpisodeNumber < 0);
        if (unresolvedSeasonCount > 0 || unresolvedEpisodeCount > 0)
            _log.Here()
                .Warning(
                    "Library {PlexLibraryId} contains {UnresolvedSeasonCount} unresolved seasons and {UnresolvedEpisodeCount} unresolved episodes",
                    plexLibrary.Id,
                    unresolvedSeasonCount,
                    unresolvedEpisodeCount
                );
    }

    private (List<PlexTvShowSeason> validSeasons, List<PlexTvShowEpisode> validEpisodes) Filter(
        ICollection<PlexTvShowSeason> rawSeasonData,
        ICollection<PlexTvShowEpisode> rawEpisodesData,
        PlexLibrary library
    )
    {
        var validSeasons = new List<PlexTvShowSeason>();
        var inValidSeasons = new List<PlexTvShowSeason>();

        var validEpisodes = new List<PlexTvShowEpisode>();
        var inValidEpisodes = new List<PlexTvShowEpisode>();

        foreach (var plexTvShowSeason in rawSeasonData)
        {
            if (plexTvShowSeason.ParentKey > 0 || plexTvShowSeason.ParentGuid != null)
            {
                validSeasons.Add(plexTvShowSeason);
                continue;
            }

            inValidSeasons.Add(plexTvShowSeason);
        }

        foreach (var episode in rawEpisodesData)
        {
            if (episode.ParentKey > 0 || episode.ParentGuid != null)
            {
                validEpisodes.Add(episode);
                continue;
            }

            inValidEpisodes.Add(episode);
        }

        // Log invalid seasons and episodes
        if (inValidSeasons.Any())
        {
            _log.Here()
                .Warning(
                    "Found {Count} invalid seasons which are missing a parent rating key and ParentGUID in library {PlexLibraryName} with id: {PlexLibraryId}",
                    inValidSeasons.Count,
                    library.Title,
                    library.Id
                );
        }

        if (inValidEpisodes.Any())
        {
            _log.Here()
                .Warning(
                    "Found {Count} invalid episodes which are missing a parent rating key and ParentGUID in library {PlexLibraryName} with id: {PlexLibraryId}",
                    inValidEpisodes.Count,
                    library.Title,
                    library.Id
                );
        }

        return (validSeasons, validEpisodes);
    }
}
