namespace Reaparr.Application;

public record GetTvShowDownloadPreviewCommand(List<DownloadMediaDTO> DownloadMedias)
    : ICommand<Result<IEnumerable<DownloadPreview>>>;

public class GetTvShowDownloadPreviewCommandValidator : AbstractValidator<GetTvShowDownloadPreviewCommand>
{
    public GetTvShowDownloadPreviewCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.DownloadMedias).NotNull();
        RuleForEach(x => x.DownloadMedias).NotNull().SetValidator(new DownloadMediaDTOValidator());
        RuleForEach(x => x.DownloadMedias)
            .Must(x => x is null || x.Type is PlexMediaType.TvShow or PlexMediaType.Season or PlexMediaType.Episode)
            .WithMessage("TV preview selections must contain only TV media.");
    }
}

public class GetTvShowDownloadPreviewCommandHandler
    : ICommandHandler<GetTvShowDownloadPreviewCommand, Result<IEnumerable<DownloadPreview>>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ILogger _log;

    public GetTvShowDownloadPreviewCommandHandler(IReaparrDbContext dbContext, ILogger log)
    {
        _dbContext = dbContext;
        _log = log.ForContext<GetTvShowDownloadPreviewCommandHandler>();
    }

    public Task<Result<IEnumerable<DownloadPreview>>> ExecuteAsync(
        GetTvShowDownloadPreviewCommand command,
        CancellationToken cancellationToken
    ) =>
        Result.Try(
            () => CreateTvShowPreviews(command.DownloadMedias, cancellationToken),
            ex =>
            {
                _log.Here().Error(ex, "Failed to create TV show previews");
                return new ExceptionalError(ex);
            }
        );

    private async Task<Result<IEnumerable<DownloadPreview>>> CreateTvShowPreviews(
        List<DownloadMediaDTO> downloadMedias,
        CancellationToken cancellationToken
    )
    {
        if (downloadMedias.Count == 0)
            return Result.Ok<IEnumerable<DownloadPreview>>([]);

        var selections = downloadMedias.MergeAndGroupList();
        var scope = await TvDownloadScope.ValidateAsync(_dbContext, selections, cancellationToken);
        if (scope.IsCancelledOrFailed)
            return scope.LogIfFailed();

        var showIds = downloadMedias.Where(x => x.Type == PlexMediaType.TvShow).SelectMany(x => x.MediaIds).ToHashSet();
        var seasonIds = downloadMedias
            .Where(x => x.Type == PlexMediaType.Season)
            .SelectMany(x => x.MediaIds)
            .ToHashSet();
        var direct = selections.Where(x => x.Type == PlexMediaType.Episode).ToList();
        var episodeIds = direct.SelectMany(x => x.MediaIds).ToHashSet();
        var requested = direct
            .SelectMany(x => x.Qualities, (s, quality) => (s.PlexServerId, s.PlexLibraryId, Quality: quality))
            .ToLookup(x => (x.PlexServerId, x.PlexLibraryId, x.Quality.MediaId), x => x.Quality);

        // The same episode can be selected directly and through either parent.
        var selectedEpisodes = _dbContext.PlexTvShowEpisodes.Where(x =>
            (showIds.Contains(x.TvShowId) || seasonIds.Contains(x.TvShowSeasonId) || episodeIds.Contains(x.Id))
            && x.MediaDataList.Any()
        );
        var episodes = await selectedEpisodes.Include(x => x.MediaDataList).ToListAsync(cancellationToken);
        if (episodes.Count == 0)
            return Result.Ok<IEnumerable<DownloadPreview>>([]);

        var queued =
            showIds.Count > 0 || seasonIds.Count > 0
                ? await EpisodeDownloadParts.GetQueuedVersionsAsync(
                    _dbContext,
                    selectedEpisodes,
                    null,
                    cancellationToken
                )
                : null;
        var previews = new List<DownloadPreview>(episodes.Count);
        var matchedShows = new HashSet<int>();
        var matchedSeasons = new HashSet<int>();
        foreach (var episode in episodes)
        {
            var requestedDataId = episodeIds.Contains(episode.Id)
                ? requested[(episode.PlexServerId, episode.PlexLibraryId, episode.Id)].FirstOrDefault()?.DataId
                : queued?[episode.Id].FirstOrDefault(x => x.MissingDataId != null)?.MissingDataId;
            var parts = EpisodeDownloadParts.Select(episode, requestedDataId);
            previews.Add(episode.ToEpisodeDownloadPreview(parts));
            matchedShows.Add(episode.TvShowId);
            matchedSeasons.Add(episode.TvShowSeasonId);
        }

        var tvShows = await _dbContext
            .PlexTvShows.Where(x => matchedShows.Contains(x.Id))
            .ProjectToDownloadPreview()
            .ToListAsync(cancellationToken);
        var seasons = await _dbContext
            .PlexTvShowSeason.Where(x => matchedSeasons.Contains(x.Id))
            .ProjectToDownloadPreview()
            .ToListAsync(cancellationToken);
        BuildHierarchy(tvShows, seasons, previews);
        return Result.Ok(tvShows.OrderByNatural(x => x.Title));
    }

    /// <summary>
    /// Builds the TV show hierarchy by adding episodes to seasons and seasons to TV shows.
    /// </summary>
    private static void BuildHierarchy(
        List<DownloadPreview> tvShows,
        List<DownloadPreview> seasons,
        List<DownloadPreview> episodes
    )
    {
        // Group episodes by season for an efficient lookup
        var episodesBySeasonId = episodes
            .GroupBy(x => x.SeasonId)
            .ToDictionary(g => g.Key, g => g.OrderByNatural(x => x.Title).ToList());

        // Add episodes to seasons
        foreach (var season in seasons)
        {
            if (episodesBySeasonId.TryGetValue(season.Id, out var seasonEpisodes))
            {
                season.Children.AddRange(seasonEpisodes);
                season.Size = season.Children.Sum(x => x.Size);
                season.ChildCount = season.Children.Count;
                season.Qualities.AddRange(seasonEpisodes.SelectMany(x => x.Qualities).DistinctBy(x => x.VideoQuality));
            }
        }

        // Group seasons by TV show for efficient lookup
        var seasonsByTvShowId = seasons
            .GroupBy(x => x.TvShowId)
            .ToDictionary(g => g.Key, g => g.OrderByNatural(x => x.Title).ToList());

        // Add seasons to TV shows
        foreach (var tvShow in tvShows)
        {
            if (seasonsByTvShowId.TryGetValue(tvShow.Id, out var tvShowSeasons))
            {
                tvShow.Children.AddRange(tvShowSeasons);
                tvShow.Size = tvShow.Children.Sum(x => x.Size);
                tvShow.ChildCount = tvShow.Children.Count;
                tvShow.Qualities.AddRange(tvShowSeasons.SelectMany(x => x.Qualities).DistinctBy(x => x.VideoQuality));
            }
        }
    }
}
