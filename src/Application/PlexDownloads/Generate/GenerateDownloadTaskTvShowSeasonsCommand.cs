namespace Reaparr.Application;

public record GenerateDownloadTaskTvShowSeasonsCommand(CreateDownloadTasksRequest Request)
    : ICommand<Result<DownloadTaskCreationReport>>
{
    internal PlexMediaType SelectionType { get; init; } = PlexMediaType.Season;
}

public class GenerateDownloadTaskTvShowSeasonsCommandValidator
    : AbstractValidator<GenerateDownloadTaskTvShowSeasonsCommand>
{
    public GenerateDownloadTaskTvShowSeasonsCommandValidator()
    {
        RuleFor(x => x.Request)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.Request.DownloadMedias).NotNull();
                RuleFor(x => x.Request.DownloadMedias).NotEmpty();
                RuleForEach(x => x.Request.DownloadMedias).SetValidator(new DownloadMediaDTOValidator());
            });
    }
}

public class GenerateDownloadTaskTvShowSeasonsCommandHandler
    : ICommandHandler<GenerateDownloadTaskTvShowSeasonsCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _command;

    public GenerateDownloadTaskTvShowSeasonsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor command
    )
    {
        _log = log.ForContext<GenerateDownloadTaskTvShowSeasonsCommandHandler>();
        _dbContext = dbContext;
        _command = command;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskTvShowSeasonsCommand command,
        CancellationToken cancellationToken
    )
    {
        var groupedList = command.Request.DownloadMedias.MergeAndGroupList();
        var plexSeasonList = groupedList.FindAll(x => x.Type == PlexMediaType.Season);
        if (!plexSeasonList.Any())
            return ResultExtensions.IsEmpty(nameof(plexSeasonList)).LogWarning();

        var scope = await TvDownloadScope.ValidateAsync(_dbContext, groupedList, cancellationToken);
        if (scope.IsCancelledOrFailed)
            return scope.LogIfFailed();

        _log.Here()
            .Debug(
                "Creating {PlexTvShowIdsCount} season download tasks",
                plexSeasonList.SelectMany(x => x.MediaIds).ToList().Count
            );

        // Show expansion already applied explicit season placement for overlapping selections.
        var expandedShowIds = groupedList
            .Where(x => x.Type == PlexMediaType.TvShow)
            .SelectMany(x => x.MediaIds)
            .ToHashSet();
        var episodesIds = new List<DownloadMediaDTO>();
        var rootTaskIds = new HashSet<Guid>();
        var request = command.Request;

        foreach (var downloadMediaDto in plexSeasonList)
        {
            if (
                !await _dbContext.PlexLibraries.AnyAsync(
                    x => x.Id == downloadMediaDto.PlexLibraryId && x.PlexServer!.IsEnabled,
                    cancellationToken
                )
            )
            {
                ResultExtensions.EntityNotFound(nameof(PlexLibrary), downloadMediaDto.PlexLibraryId).LogError();
                continue;
            }

            var seasons = _dbContext.PlexTvShowSeason.Where(x =>
                downloadMediaDto.MediaIds.Contains(x.Id) && x.Episodes.Any(e => e.MediaDataList.Any())
            );
            if (expandedShowIds.Count > 0)
                seasons = seasons.Where(x => !expandedShowIds.Contains(x.TvShowId));
            var plexTvShowSeasons = await seasons
                .Include(x => x.Episodes.Where(e => e.MediaDataList.Any()))
                .ToListAsync(cancellationToken);

            foreach (var season in plexTvShowSeasons)
            {
                var episodeIds = season.Episodes.Select(x => x.Id).ToHashSet();
                var directEpisodeSelections = groupedList
                    .Where(x =>
                        x.Type == PlexMediaType.Episode
                        && x.PlexServerId == season.PlexServerId
                        && x.PlexLibraryId == season.PlexLibraryId
                    )
                    .Select(x =>
                        x with
                        {
                            MediaIds = x.MediaIds.Where(episodeIds.Contains).ToList(),
                            Qualities = x
                                .Qualities.Where(quality =>
                                    episodeIds.Contains(quality.MediaId) && x.MediaIds.Contains(quality.MediaId)
                                )
                                .ToList(),
                        }
                    )
                    .Where(x => x.MediaIds.Count > 0)
                    .ToList();
                var queuedEpisodes = await EpisodeDownloadParts.GetQueuedVersionsAsync(
                    _dbContext,
                    _dbContext.PlexTvShowEpisodes.Where(x => x.TvShowSeasonId == season.Id && x.MediaDataList.Any()),
                    request.Integration,
                    cancellationToken
                );
                rootTaskIds.UnionWith(queuedEpisodes.SelectMany(x => x).Select(x => x.RootId));
                episodesIds.AddRange(directEpisodeSelections);
                var directIds = directEpisodeSelections.SelectMany(x => x.MediaIds).ToHashSet();
                var inheritedEpisodeIds = new List<int>();
                var inheritedQualities = new List<PlexMediaQualityDTO>();
                foreach (var episode in season.Episodes)
                {
                    if (directIds.Contains(episode.Id))
                        continue;
                    if (queuedEpisodes.Contains(episode.Id))
                    {
                        var missing = queuedEpisodes[episode.Id].FirstOrDefault(x => x.MissingDataId != null);
                        if (missing?.MissingDataId is not { } dataId)
                            continue;
                        inheritedQualities.Add(
                            new PlexMediaQualityDTO
                            {
                                MediaId = episode.Id,
                                DataId = dataId,
                                MediaDataType = PlexMediaType.Episode,
                                VideoQuality = missing.VideoQuality,
                            }
                        );
                    }
                    inheritedEpisodeIds.Add(episode.Id);
                }
                if (inheritedEpisodeIds.Count == 0)
                    continue;

                episodesIds.Add(
                    new DownloadMediaDTO
                    {
                        MediaIds = inheritedEpisodeIds,
                        PlexLibraryId = season.PlexLibraryId,
                        PlexServerId = season.PlexServerId,
                        Type = PlexMediaType.Episode,
                        SelectionKind = null,
                        Qualities = inheritedQualities,
                        KeepCompletedInDownloadFolder = downloadMediaDto.KeepCompletedInDownloadFolder,
                    }
                );
            }
        }

        if (episodesIds.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport { RootTaskIds = rootTaskIds.ToArray() });

        var episodesResult = await _command.Send(
            new GenerateDownloadTaskTvShowEpisodesCommand(request with { DownloadMedias = episodesIds })
            {
                SelectionType = command.SelectionType,
            },
            cancellationToken
        );
        if (episodesResult.IsCancelledOrFailed || rootTaskIds.Count == 0)
            return episodesResult;

        rootTaskIds.UnionWith(episodesResult.Value.RootTaskIds);
        return Result.Ok(episodesResult.Value with { RootTaskIds = rootTaskIds.ToArray() });
    }
}
