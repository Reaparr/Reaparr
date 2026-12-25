namespace Reaparr.Application;

public record GenerateDownloadTaskTvShowSeasonsCommand(CreateDownloadTasksRequest Request)
    : ICommand<Result<DownloadTaskCreationReport>>;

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

        var episodesIds = new List<DownloadMediaDTO>();
        var seasonsToInsert = new List<DownloadTaskTvShowSeason>();
        var rootTaskIds = new HashSet<Guid>();
        var request = command.Request;

        foreach (var downloadMediaDto in plexSeasonList)
        {
            var plexLibrary = await _dbContext
                .PlexLibraries.Include(x => x.PlexServer)
                .Include(x => x.DefaultDestination)
                .GetAsync(downloadMediaDto.PlexLibraryId, cancellationToken);
            if (plexLibrary is null)
            {
                ResultExtensions.EntityNotFound(nameof(PlexLibrary), downloadMediaDto.PlexLibraryId).LogError();
                continue;
            }

            var plexServer = plexLibrary.PlexServer!;

            var plexTvShowSeasons = await _dbContext
                .PlexTvShowSeason.Include(x => x.TvShow)
                .Include(x => x.Episodes.Where(e => e.MediaDataList.Any()))
                .Where(x => downloadMediaDto.MediaIds.Contains(x.Id) && x.Episodes.Any(e => e.MediaDataList.Any()))
                .ToListAsync(cancellationToken);

            foreach (var season in plexTvShowSeasons)
            {
                // Check if the tvShowDownloadTask has already been created
                var downloadTaskTvShow = await _dbContext
                    .DownloadTaskTvShow.WhereIntegrationOwnershipMatches(request.Integration)
                    .Include(x => x.Children)
                    .SingleOrDefaultAsync(
                        x =>
                            x.PlexServerId == season.PlexServerId
                            && x.PlexApiRatingKey == season.TvShow!.PlexApiRatingKey,
                        cancellationToken
                    );
                if (downloadTaskTvShow is null)
                {
                    // Insert the tvShowDownloadTask into the database
                    downloadTaskTvShow = season.TvShow!.MapToDownloadTask(request.Integration);
                    _dbContext.DownloadTaskTvShow.Add(downloadTaskTvShow);
                    await _dbContext.SaveChangesAsync(cancellationToken);
                }
                rootTaskIds.Add(downloadTaskTvShow.Id);

                // Check if the SeasonDownloadTask has already been created
                var downloadTaskTvShowSeason = downloadTaskTvShow.Children.FirstOrDefault(x =>
                    x.PlexServerId == plexServer.Id && x.PlexApiRatingKey == season.PlexApiRatingKey
                );
                if (downloadTaskTvShowSeason is null)
                {
                    var seasonDownloadTask = season.MapToDownloadTask(request.Integration);
                    seasonDownloadTask.ParentId = downloadTaskTvShow.Id;
                    seasonsToInsert.Add(seasonDownloadTask);
                }

                var episodeRatingKeys = season.Episodes.Select(x => (long)x.PlexApiRatingKey).ToHashSet();
                var episodeIds = season.Episodes.Select(x => x.Id).ToHashSet();
                var directEpisodeSelections = request
                    .DownloadMedias.Where(x =>
                        x.Type == PlexMediaType.Episode
                        && x.PlexServerId == season.PlexServerId
                        && x.PlexLibraryId == season.PlexLibraryId
                    )
                    .Select(x =>
                        x with
                        {
                            MediaIds = x.MediaIds.Where(episodeIds.Contains).ToList(),
                            Qualities = x.Qualities.Where(quality => episodeIds.Contains(quality.MediaId)).ToList(),
                        }
                    )
                    .Where(x => x.MediaIds.Count > 0)
                    .ToList();
                var queuedEpisodeRatingKeys = await _dbContext
                    .DownloadTaskTvShowEpisodeFile.WhereIntegrationOwnershipMatches(request.Integration)
                    .Where(x =>
                        x.PlexServerId == season.PlexServerId
                        && x.PlexLibraryId == season.PlexLibraryId
                        && episodeRatingKeys.Contains(x.PlexApiRatingKey)
                        && x.DownloadStatus == DownloadStatus.Queued
                    )
                    .Select(x => x.PlexApiRatingKey)
                    .Distinct()
                    .ToListAsync(cancellationToken);
                episodesIds.AddRange(directEpisodeSelections);
                var inheritedEpisodeIds = season
                    .Episodes.Where(x =>
                        directEpisodeSelections.All(selection => !selection.MediaIds.Contains(x.Id))
                        && !queuedEpisodeRatingKeys.Contains(x.PlexApiRatingKey)
                    )
                    .Select(x => x.Id)
                    .ToList();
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
                        Qualities = [],
                        KeepCompletedInDownloadFolder = downloadMediaDto.KeepCompletedInDownloadFolder,
                    }
                );
            }
        }

        _dbContext.DownloadTaskTvShowSeason.AddRange(seasonsToInsert);
        await _dbContext.SaveChangesAsync(cancellationToken);

        // Create episodes downloadTasks
        if (episodesIds.Count == 0)
            return Result.Ok(
                new DownloadTaskCreationReport { Seasons = seasonsToInsert.Count, RootTaskIds = rootTaskIds.ToArray() }
            );

        var episodesResult = await _command.Send(
            new GenerateDownloadTaskTvShowEpisodesCommand(
                new CreateDownloadTasksRequest(
                    episodesIds,
                    destinationFolderPathId: command.Request.DestinationFolderPathId,
                    customDestinationFolderPath: command.Request.CustomDestinationFolderPath,
                    integration: request.Integration
                )
            ),
            cancellationToken
        );
        if (episodesResult.IsFailed)
            return episodesResult.LogError();

        return Result.Ok(
            new DownloadTaskCreationReport { Seasons = seasonsToInsert.Count, RootTaskIds = rootTaskIds.ToArray() }
                + episodesResult.Value
        );
    }
}
