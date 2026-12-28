using EFCore.BulkExtensions;

namespace Reaparr.Application;

/// <summary>
/// Incrementally syncs the PlexTvShows of a PlexLibrary.
/// In addition to syncing the PlexTvShows, also syncs the related entities such as actors, genres and countries.
/// </summary>
public record SyncPlexTvShowsCommand(InsertMediaMetaDataCommandResponse LibraryMetadata, bool ForceMediaRefresh = false)
    : ICommand<Result<BulkInsertTvShowsRapport>>;

public class SyncPlexTvShowsCommandValidator : AbstractValidator<SyncPlexTvShowsCommand>
{
    public SyncPlexTvShowsCommandValidator(ILogger log)
    {
        var stopWatch = Stopwatch.StartNew();
        RuleFor(x => x.LibraryMetadata).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary.PlexServerId).GreaterThan(0);
        RuleFor(x => x.LibraryMetadata.PlexLibraryId).GreaterThan(0);

        RuleFor(x => x.LibraryMetadata.PlexLibrary.TvShows).NotNull();

        RuleForEach(x => x.LibraryMetadata.PlexLibrary.TvShows)
            .ChildRules(tvShow =>
            {
                tvShow.RuleFor(x => x.PlexApiRatingKey).GreaterThan(0);
                tvShow.RuleForEach(y => y.Seasons).NotNull();
                tvShow.RuleForEach(a => a.Seasons).NotEmpty();

                tvShow
                    .RuleForEach(y => y.Seasons)
                    .ChildRules(season =>
                    {
                        season.RuleFor(a => a.PlexApiRatingKey).GreaterThan(0);

                        season.RuleForEach(a => a.Episodes).NotNull();
                        season.RuleForEach(a => a.Episodes).NotEmpty();
                        season
                            .RuleForEach(a => a.Episodes)
                            .ChildRules(episode =>
                            {
                                episode.RuleFor(c => c.PlexApiRatingKey).GreaterThan(0);
                            });
                    });
            });

        stopWatch.Stop();
        log.Here()
            .Verbose(
                "Finished validating {ClassName} in {TotalMilliseconds} milliseconds",
                nameof(SyncPlexTvShowsCommandValidator),
                stopWatch.Elapsed.TotalMilliseconds
            );
    }
}

public class SyncPlexTvShowsCommandHandler : ICommandHandler<SyncPlexTvShowsCommand, Result<BulkInsertTvShowsRapport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    private static BulkConfig CreateBulkConfig() =>
        new()
        {
            BatchSize = 1000,
            SetOutputIdentity = true,
            PreserveInsertOrder = true,
            CalculateStats = true,
            EnableStreaming = true,
        };

    public SyncPlexTvShowsCommandHandler(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<SyncPlexTvShowsCommandHandler>();
        _dbContext = dbContext;
    }

    public async Task<Result<BulkInsertTvShowsRapport>> ExecuteAsync(
        SyncPlexTvShowsCommand command,
        CancellationToken cancellationToken
    )
    {
        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(SyncPlexTvShowsCommand)).LogWarning();

        var plexLibraryId = command.LibraryMetadata.PlexLibraryId;

        var plexLibraryName = command.LibraryMetadata.PlexLibrary.Title;
        var plexServerId = command.LibraryMetadata.PlexLibrary.PlexServerId;

        _log.Here()
            .Verbose(
                "Starting incremental sync of TV shows in library: {PlexLibraryName} with id: {PlexLibraryId}",
                plexLibraryName,
                plexLibraryId
            );

        var stopWatch = Stopwatch.StartNew();
        var plexTvShows = command.LibraryMetadata.PlexLibrary.TvShows.ToList();
        var bulkInsertRapport = new BulkInsertTvShowsRapport();
        var reconcileResult = await ReconcileTvShows(
            plexTvShows,
            plexServerId,
            plexLibraryId,
            bulkInsertRapport,
            command.LibraryMetadata,
            command.ForceMediaRefresh,
            cancellationToken
        );

        if (reconcileResult.IsCancelledOrFailed)
            return reconcileResult.LogIfFailed();

        stopWatch.Stop();
        _log.Here()
            .Debug(
                "Finished media syncing plexLibrary: {PlexLibraryName} with id: {PlexLibraryId} - Execution Time: took {ElapsedTime}",
                plexLibraryName,
                plexLibraryId,
                stopWatch.Elapsed.ToFormattedString()
            );

        _log.Here().Debug("Bulk insert report: {@BulkInsertRapport}", bulkInsertRapport);

        return Result.Ok(bulkInsertRapport);
    }

    private async Task<Result> ReconcileTvShows(
        List<PlexTvShow> incomingShows,
        int plexServerId,
        int plexLibraryId,
        BulkInsertTvShowsRapport report,
        InsertMediaMetaDataCommandResponse metadata,
        bool forceMediaRefresh,
        CancellationToken cancellationToken
    )
    {
        var incomingShowKeys = new HashSet<int>(incomingShows.Count);
        incomingShows.RemoveAll(show => !incomingShowKeys.Add(show.PlexApiRatingKey));
        var incomingSeasonKeys = new HashSet<int>();
        var incomingEpisodeKeys = new HashSet<int>();
        var filteredShowKeys = new HashSet<int>();
        var filteredSeasonKeys = new HashSet<int>();
        foreach (var show in incomingShows)
        {
            var seasons = show.Seasons.Where(season => incomingSeasonKeys.Add(season.PlexApiRatingKey)).ToList();
            var filtered = seasons.Count != show.Seasons.Count;
            show.Seasons = seasons;
            foreach (var season in seasons)
            {
                var episodes = season
                    .Episodes.Where(episode => incomingEpisodeKeys.Add(episode.PlexApiRatingKey))
                    .ToList();
                if (episodes.Count == season.Episodes.Count)
                    continue;

                filtered = true;
                filteredSeasonKeys.Add(season.PlexApiRatingKey);
                season.Episodes = episodes;
                season.ChildCount = episodes.Count;
                season.MediaSize = episodes.Sum(episode => episode.MediaSize);
                season.Duration = episodes.Sum(episode => episode.Duration);
            }
            if (filtered)
            {
                filteredShowKeys.Add(show.PlexApiRatingKey);
                show.ChildCount = seasons.Count;
                show.GrandChildCount = seasons.Sum(season => season.ChildCount);
                show.MediaSize = seasons.Sum(season => season.MediaSize);
                show.Duration = seasons.Sum(season => season.Duration);
            }
        }
        var incomingSeasons = incomingShows.SelectMany(show => show.Seasons).ToList();
        var incomingEpisodes = incomingSeasons.SelectMany(season => season.Episodes).ToList();

        return await Result.Try(async Task<Result> () =>
        {
            var currentShows = forceMediaRefresh
                ? []
                : await _dbContext
                    .PlexTvShows.Where(x => x.PlexLibraryId == plexLibraryId)
                    .Select(x => new CurrentShow(x.Id, x.PlexApiRatingKey, x.UpdatedAt))
                    .ToListAsync(cancellationToken);
            var currentSeasons = forceMediaRefresh
                ? []
                : await _dbContext
                    .PlexTvShowSeason.Where(x => x.PlexLibraryId == plexLibraryId)
                    .Select(x => new CurrentSeason(x.Id, x.PlexApiRatingKey, x.UpdatedAt))
                    .ToListAsync(cancellationToken);
            var currentEpisodes = forceMediaRefresh
                ? []
                : await _dbContext
                    .PlexTvShowEpisodes.Where(x => x.PlexLibraryId == plexLibraryId)
                    .Select(x => new CurrentEpisode(
                        x.Id,
                        x.PlexApiRatingKey,
                        x.UpdatedAt,
                        x.MediaSize,
                        x.MediaDataList.Count
                    ))
                    .ToListAsync(cancellationToken);
            Dictionary<int, CurrentEpisode>? currentEpisodeByKey = null;

            var createdShows = new List<PlexTvShow>();
            var updatedShows = new List<PlexTvShow>();
            var createdSeasons = new List<PlexTvShowSeason>();
            var updatedSeasons = new List<PlexTvShowSeason>();
            var createdEpisodes = new List<PlexTvShowEpisode>();
            var updatedEpisodes = new List<PlexTvShowEpisode>();
            List<int> deletedShowIds = [];
            List<int> deletedSeasonIds = [];
            List<int> deletedEpisodeIds = [];

            if (
                !forceMediaRefresh
                && (
                    currentShows.Select(x => x.PlexApiRatingKey).ToHashSet().Count != currentShows.Count
                    || currentSeasons.Select(x => x.PlexApiRatingKey).ToHashSet().Count != currentSeasons.Count
                    || currentEpisodes.Select(x => x.PlexApiRatingKey).ToHashSet().Count != currentEpisodes.Count
                )
            )
            {
                _log.Here()
                    .Warning(
                        "Rebuilding TV library {PlexLibraryId} because cached rating keys are duplicated",
                        plexLibraryId
                    );
                forceMediaRefresh = true;
            }

            if (forceMediaRefresh)
            {
                createdShows = incomingShows;
                createdSeasons = incomingSeasons;
                createdEpisodes = incomingEpisodes;
            }
            else
            {
                deletedShowIds = currentShows
                    .Where(x => !incomingShowKeys.Contains(x.PlexApiRatingKey))
                    .Select(x => x.Id)
                    .ToList();
                deletedSeasonIds = currentSeasons
                    .Where(x => !incomingSeasonKeys.Contains(x.PlexApiRatingKey))
                    .Select(x => x.Id)
                    .ToList();
                deletedEpisodeIds = currentEpisodes
                    .Where(x => !incomingEpisodeKeys.Contains(x.PlexApiRatingKey))
                    .Select(x => x.Id)
                    .ToList();
                var currentShowByKey = currentShows.ToDictionary(x => x.PlexApiRatingKey);
                var currentSeasonByKey = currentSeasons.ToDictionary(x => x.PlexApiRatingKey);
                currentEpisodeByKey = currentEpisodes.ToDictionary(x => x.PlexApiRatingKey);

                foreach (var show in incomingShows)
                {
                    if (!currentShowByKey.TryGetValue(show.PlexApiRatingKey, out var current))
                    {
                        createdShows.Add(show);
                        continue;
                    }

                    show.Id = current.Id;
                    if (show.UpdatedAt != current.UpdatedAt || filteredShowKeys.Contains(show.PlexApiRatingKey))
                        updatedShows.Add(show);
                }

                foreach (var season in incomingSeasons)
                {
                    if (!currentSeasonByKey.TryGetValue(season.PlexApiRatingKey, out var current))
                    {
                        createdSeasons.Add(season);
                        continue;
                    }

                    season.Id = current.Id;
                    if (season.UpdatedAt != current.UpdatedAt || filteredSeasonKeys.Contains(season.PlexApiRatingKey))
                        updatedSeasons.Add(season);
                }

                foreach (var episode in incomingEpisodes)
                {
                    if (!currentEpisodeByKey.TryGetValue(episode.PlexApiRatingKey, out var current))
                    {
                        createdEpisodes.Add(episode);
                        continue;
                    }

                    episode.Id = current.Id;
                    if (episode.UpdatedAt != current.UpdatedAt)
                        updatedEpisodes.Add(episode);
                }
            }

            var changedShows = createdShows.Concat(updatedShows).ToList();
            foreach (var show in changedShows)
                show.VideoQuality = show.Seasons.SelectMany(x => x.Episodes)
                    .SelectMany(x => x.MediaDataList)
                    .Select(x => (VideoQuality?)x.VideoQuality)
                    .Max()
                    ?? VideoQuality.Unknown;

            report.CreatedTvShows = createdShows.Count;
            report.UpdatedTvShows = updatedShows.Count;
            report.DeletedTvShows = deletedShowIds.Count;
            report.UnchangedTvShows = incomingShows.Count - createdShows.Count - updatedShows.Count;
            report.CreatedSeasons = createdSeasons.Count;
            report.UpdatedSeasons = updatedSeasons.Count;
            report.DeletedSeasons = deletedSeasonIds.Count;
            report.UnchangedSeasons = incomingSeasons.Count - createdSeasons.Count - updatedSeasons.Count;
            report.CreatedEpisodes = createdEpisodes.Count;
            report.UpdatedEpisodes = updatedEpisodes.Count;
            report.DeletedEpisodes = deletedEpisodeIds.Count;
            report.UnchangedEpisodes = incomingEpisodes.Count - createdEpisodes.Count - updatedEpisodes.Count;

            var changedEpisodeKeys = forceMediaRefresh
                ? null
                : createdEpisodes.Concat(updatedEpisodes).Select(x => x.PlexApiRatingKey).ToHashSet();
            var mediaSize = 0L;
            var episodeMediaDataCount = 0;
            foreach (var episode in incomingEpisodes)
            {
                if (changedEpisodeKeys is not null && !changedEpisodeKeys.Contains(episode.PlexApiRatingKey))
                {
                    var current = currentEpisodeByKey![episode.PlexApiRatingKey];
                    mediaSize += current.MediaSize;
                    episodeMediaDataCount += current.MediaDataCount;
                    continue;
                }

                mediaSize += episode.MediaSize;
                episodeMediaDataCount += episode.MediaDataList.Count;
            }
            incomingShows.SetRelationshipIds(plexServerId, plexLibraryId);

            return await _dbContext.ExecuteTransactionOnceAsync(PersistShowsAsync, cancellationToken);

            async Task PersistShowsAsync(IReaparrDbContext dbContext, CancellationToken ct)
            {
                if (forceMediaRefresh)
                {
                    report.DeletedSeasons = await dbContext.PlexTvShowSeason.CountAsync(
                        x => x.PlexLibraryId == plexLibraryId,
                        ct
                    );
                    report.DeletedEpisodes = await dbContext.PlexTvShowEpisodes.CountAsync(
                        x => x.PlexLibraryId == plexLibraryId,
                        ct
                    );
                    report.DeletedTvShows = await dbContext
                        .PlexTvShows.Where(x => x.PlexLibraryId == plexLibraryId)
                        .ExecuteDeleteAsync(ct);
                }

                var changedSeasonIds = updatedSeasons.Select(x => x.Id).ToList();
                await dbContext.BulkDeleteByIdsAsync(
                    changedSeasonIds,
                    (db, ids) => db.PlexTvShowSeasonMediaQualities.Where(x => ids.Contains(x.PlexTvShowSeasonId)),
                    ct
                );

                var changedShowIds = updatedShows.Select(x => x.Id).ToList();
                await dbContext.BulkDeleteByIdsAsync(
                    changedShowIds,
                    (db, ids) => db.PlexTvShowMediaQualities.Where(x => ids.Contains(x.PlexTvShowId)),
                    ct
                );

                var updatedEpisodeIds = updatedEpisodes.Select(x => x.Id).ToList();
                await dbContext.BulkDeleteByIdsAsync(
                    updatedEpisodeIds,
                    (db, ids) => db.PlexTvShowEpisodeData.Where(x => ids.Contains(x.PlexTvShowEpisodeId)),
                    ct
                );

                await dbContext.BulkDeleteByIdsAsync(
                    deletedEpisodeIds,
                    (db, ids) => db.PlexTvShowEpisodes.Where(x => ids.Contains(x.Id)),
                    ct
                );

                if (updatedShows.Count > 0)
                    await dbContext.BulkUpdateAsync(updatedShows, BulkConfigPreset.Default, ct);
                if (createdShows.Count > 0)
                    await dbContext.BulkInsertAsync(createdShows, BulkConfigPreset.Default, ct);

                foreach (var show in incomingShows)
                foreach (var season in show.Seasons)
                    season.TvShowId = show.Id;

                if (updatedSeasons.Count > 0)
                    await dbContext.BulkUpdateAsync(updatedSeasons, BulkConfigPreset.Default, ct);
                if (createdSeasons.Count > 0)
                    await dbContext.BulkInsertAsync(createdSeasons, BulkConfigPreset.Default, ct);

                foreach (var show in incomingShows)
                foreach (var season in show.Seasons)
                foreach (var episode in season.Episodes)
                {
                    episode.TvShowId = show.Id;
                    episode.TvShowSeasonId = season.Id;
                }

                if (updatedEpisodes.Count > 0)
                    await dbContext.BulkUpdateAsync(updatedEpisodes, BulkConfigPreset.Default, ct);
                if (createdEpisodes.Count > 0)
                    await dbContext.BulkInsertAsync(createdEpisodes, BulkConfigPreset.Default, ct);

                var changedMediaData = createdEpisodes
                    .Concat(updatedEpisodes)
                    .SelectMany(episode =>
                    {
                        episode.MediaDataList.SetRelationshipIds(
                            episode.PlexServerId,
                            episode.PlexLibraryId,
                            episode.Id
                        );
                        return episode.MediaDataList;
                    })
                    .ToList();
                if (changedMediaData.Count > 0)
                    await dbContext.BulkInsertAsync(changedMediaData, BulkConfigPreset.Default, ct);

                // Re-parent surviving children before deleting obsolete parents with cascading foreign keys.
                await dbContext.BulkDeleteByIdsAsync(
                    deletedSeasonIds,
                    (db, ids) => db.PlexTvShowSeason.Where(x => ids.Contains(x.Id)),
                    ct
                );
                await dbContext.BulkDeleteByIdsAsync(
                    deletedShowIds,
                    (db, ids) => db.PlexTvShows.Where(x => ids.Contains(x.Id)),
                    ct
                );
                await ReconcileTvShowEpisodeStreamsAsync(dbContext, changedMediaData, ct);

                var seasonQualities = createdSeasons
                    .Concat(updatedSeasons)
                    .SelectMany(season =>
                        season
                            .Episodes.SelectMany(episode => episode.MediaDataList)
                            .Select(mediaData => new PlexTvShowSeasonMediaQuality
                            {
                                VideoQuality = mediaData.VideoQuality,
                                PlexLibraryId = plexLibraryId,
                                PlexTvShowSeasonId = season.Id,
                                PlexTvShowSeason = season,
                            })
                    )
                    .DistinctBy(x => (Quality: x.VideoQuality, x.PlexTvShowSeasonId))
                    .ToList();
                if (seasonQualities.Count > 0)
                    await dbContext.BulkInsertAsync(seasonQualities, BulkConfigPreset.Default, ct);

                var tvShowQualities = createdShows
                    .Concat(updatedShows)
                    .SelectMany(show =>
                        show.Seasons.SelectMany(season => season.Episodes)
                            .SelectMany(episode => episode.MediaDataList)
                            .Select(mediaData => new PlexTvShowMediaQuality
                            {
                                VideoQuality = mediaData.VideoQuality,
                                PlexLibraryId = plexLibraryId,
                                PlexTvShowId = show.Id,
                            })
                    )
                    .DistinctBy(x => (Quality: x.VideoQuality, x.PlexTvShowId))
                    .ToList();
                if (tvShowQualities.Count > 0)
                    await dbContext.BulkInsertAsync(tvShowQualities, BulkConfigPreset.Default, ct);

                await dbContext.SetTvShowMediaMetrics(
                    plexLibraryId,
                    incomingShows.Count,
                    incomingSeasons.Count,
                    incomingEpisodes.Count,
                    episodeMediaDataCount,
                    mediaSize
                );
                if (changedShows.Count > 0)
                {
                    var name = metadata.PlexLibrary.Title;
                    await SyncTvShowGenres(dbContext, changedShows, metadata.PlexGenresVideo, plexLibraryId, name, ct);
                    await SyncTvShowCountries(dbContext, changedShows, metadata.PlexCountries, plexLibraryId, name, ct);
                    await SyncTvShowActors(dbContext, changedShows, metadata.PlexActors, plexLibraryId, name, ct);
                }
            }
        });
    }

    private static Task ReconcileTvShowEpisodeStreamsAsync(
        IReaparrDbContext dbContext,
        IReadOnlyCollection<PlexTvShowEpisodeMediaData> mediaData,
        CancellationToken cancellationToken
    ) =>
        PlexMediaStreamReconciler.SyncDataStreamsAsync(
            dbContext,
            mediaData,
            static data => data.Streams,
            static context => context.PlexTvShowEpisodeDataStreams,
            static (sourceStream, ownerId, languageId) =>
                new PlexTvShowEpisodeDataStream
                {
                    MediaDataId = ownerId,
                    PlexApiStreamId = sourceStream.PlexApiStreamId,
                    StreamType = sourceStream.StreamType,
                    LanguageId = languageId,
                    IsExternal = sourceStream.IsExternal,
                    SidecarFormat = sourceStream.SidecarFormat,
                },
            cancellationToken
        );

    private sealed record CurrentShow(int Id, int PlexApiRatingKey, DateTime? UpdatedAt);

    private sealed record CurrentSeason(int Id, int PlexApiRatingKey, DateTime? UpdatedAt);

    private sealed record CurrentEpisode(
        int Id,
        int PlexApiRatingKey,
        DateTime? UpdatedAt,
        long MediaSize,
        int MediaDataCount
    );

    private async Task SyncTvShowGenres(
        IReaparrDbContext dbContext,
        List<PlexTvShow> plexTvShows,
        Dictionary<string, PlexGenreVideo> genreDict,
        int plexLibraryId,
        string libraryName,
        CancellationToken cancellationToken
    )
    {
        _log.Here()
            .Verbose(
                "Starting syncing of TV show genres for library: {LibraryName} with id: {LibraryId}",
                libraryName,
                plexLibraryId
            );
        var stopWatch = Stopwatch.StartNew();

        var plexTvShowGenres = new List<PlexTvShowGenres>();
        var keyToIdDict = genreDict.ToDictionary(kv => kv.Value.Key, kv => kv.Value.Id);

        foreach (var plexTvShow in plexTvShows)
        {
            foreach (var plexGenre in plexTvShow.Genres)
            {
                if (keyToIdDict.TryGetValue(plexGenre.Key, out var genreId))
                    plexTvShowGenres.Add(new PlexTvShowGenres(genreId, plexLibraryId, plexTvShow.Id));
            }
        }

        var distinctGenres = plexTvShowGenres.DistinctBy(x => new { x.PlexTvShowId, x.GenresId }).ToList();
        var showIds = plexTvShows.Select(show => show.Id).ToList();
        await dbContext
            .PlexTvShowGenres.Where(x => x.PlexLibraryId == plexLibraryId && showIds.Contains(x.PlexTvShowId))
            .ExecuteDeleteAsync(cancellationToken);
        if (distinctGenres.Count > 0)
            await dbContext.BulkInsertAsync(distinctGenres, CreateBulkConfig(), cancellationToken);

        stopWatch.StopAndLog(
            $"Synced {plexTvShowGenres.Count} {nameof(PlexTvShowGenres)} for library: {libraryName} with id: {plexLibraryId}"
        );
    }

    private async Task SyncTvShowCountries(
        IReaparrDbContext dbContext,
        List<PlexTvShow> plexTvShows,
        Dictionary<string, PlexCountry> countryDict,
        int plexLibraryId,
        string libraryName,
        CancellationToken cancellationToken
    )
    {
        _log.Here()
            .Verbose(
                "Starting syncing of TV show countries for library: {LibraryName} with id: {LibraryId}",
                libraryName,
                plexLibraryId
            );
        var stopWatch = Stopwatch.StartNew();

        var plexTvShowCountries = new List<PlexTvShowCountries>();
        var keyToIdDict = countryDict.ToDictionary(kv => kv.Value.Key, kv => kv.Value.Id);

        foreach (var plexTvShow in plexTvShows)
        {
            foreach (var plexCountry in plexTvShow.Countries)
            {
                if (keyToIdDict.TryGetValue(plexCountry.Key, out var countryId))
                    plexTvShowCountries.Add(new PlexTvShowCountries(countryId, plexLibraryId, plexTvShow.Id));
            }
        }

        var distinctCountries = plexTvShowCountries.DistinctBy(x => new { x.PlexTvShowId, x.CountryId }).ToList();
        var showIds = plexTvShows.Select(show => show.Id).ToList();

        await dbContext
            .PlexTvShowCountries.Where(x => x.PlexLibraryId == plexLibraryId && showIds.Contains(x.PlexTvShowId))
            .ExecuteDeleteAsync(cancellationToken);
        if (distinctCountries.Count > 0)
            await dbContext.BulkInsertAsync(distinctCountries, CreateBulkConfig(), cancellationToken);

        stopWatch.StopAndLog(
            $"Synced {plexTvShowCountries.Count} {nameof(PlexTvShowCountries)} for library: {libraryName} with id: {plexLibraryId}"
        );
    }

    private async Task SyncTvShowActors(
        IReaparrDbContext dbContext,
        List<PlexTvShow> plexTvShows,
        Dictionary<string, PlexActor> actorDict,
        int plexLibraryId,
        string libraryName,
        CancellationToken cancellationToken
    )
    {
        _log.Here()
            .Verbose(
                "Starting syncing of TV show actors for library: {LibraryName} with id: {LibraryId}",
                libraryName,
                plexLibraryId
            );
        var stopWatch = Stopwatch.StartNew();

        var plexTvShowRoles = new List<PlexTvShowActors>();
        var keyToIdDict = actorDict.ToDictionary(kv => kv.Value.Key, kv => kv.Value.Id);

        foreach (var plexTvShow in plexTvShows)
        {
            foreach (var actor in plexTvShow.Actors)
            {
                if (keyToIdDict.TryGetValue(actor.Key, out var plexActorId))
                    plexTvShowRoles.Add(new PlexTvShowActors(plexActorId, plexLibraryId, plexTvShow.Id));
            }
        }

        var distinctActors = plexTvShowRoles.DistinctBy(x => new { x.PlexTvShowId, RolesId = x.PlexActorId }).ToList();
        var showIds = plexTvShows.Select(show => show.Id).ToList();
        await dbContext
            .PlexTvShowActors.Where(x => x.PlexLibraryId == plexLibraryId && showIds.Contains(x.PlexTvShowId))
            .ExecuteDeleteAsync(cancellationToken);
        if (distinctActors.Count > 0)
            await dbContext.BulkInsertAsync(distinctActors, CreateBulkConfig(), cancellationToken);

        stopWatch.StopAndLog(
            $"Synced {plexTvShowRoles.Count} {nameof(PlexTvShowActors)} for library: {libraryName} with id: {plexLibraryId}"
        );
    }
}
