namespace Reaparr.Application;

public record GenerateDownloadTaskTvShowsCommand : ICommand<Result<DownloadTaskCreationReport>>
{
    public GenerateDownloadTaskTvShowsCommand(CreateDownloadTasksRequest request)
    {
        Request = request;
    }

    public GenerateDownloadTaskTvShowsCommand(List<DownloadMediaDTO> downloadMediaDtos)
    {
        Request = new CreateDownloadTasksRequest(downloadMediaDtos);
    }

    public CreateDownloadTasksRequest Request { get; }
}

public class GenerateDownloadTaskTvShowsCommandValidator : AbstractValidator<GenerateDownloadTaskTvShowsCommand>
{
    public GenerateDownloadTaskTvShowsCommandValidator()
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

public class GenerateDownloadTaskTvShowsCommandHandler
    : ICommandHandler<GenerateDownloadTaskTvShowsCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GenerateDownloadTaskTvShowsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor
    )
    {
        _log = log.ForContext<GenerateDownloadTaskTvShowsCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskTvShowsCommand command,
        CancellationToken cancellationToken
    )
    {
        var groupedList = command.Request.DownloadMedias.MergeAndGroupList();
        var plexTvShowList = groupedList.FindAll(x => x.Type == PlexMediaType.TvShow);
        if (!plexTvShowList.Any())
            return ResultExtensions.IsEmpty(nameof(plexTvShowList)).LogWarning();

        var scope = await TvDownloadScope.ValidateAsync(_dbContext, groupedList, cancellationToken);
        if (scope.IsCancelledOrFailed)
            return scope.LogIfFailed();

        _log.Here()
            .Debug(
                "Creating {PlexTvShowIdsCount} TvShow download tasks",
                plexTvShowList.SelectMany(x => x.MediaIds).Distinct().Count()
            );

        var report = new DownloadTaskCreationReport();
        var request = command.Request;

        foreach (var downloadMediaDto in plexTvShowList)
        {
            var mediaIds = downloadMediaDto.MediaIds.Distinct().ToList();
            var plexTvShows = await _dbContext
                .PlexTvShows.Include(x => x.Seasons.Where(season => season.Episodes.Any(e => e.MediaDataList.Any())))
                .Where(x => mediaIds.Contains(x.Id))
                .ToListAsync(cancellationToken);
            if (plexTvShows.Count == 0)
                continue;

            var seasonsIds = new List<DownloadMediaDTO>();
            var tvShowsToInsert = new List<DownloadTaskTvShow>();

            foreach (var tvShow in plexTvShows)
            {
                if (tvShow.Seasons.Count == 0)
                    continue;

                // Check if the tvShowDownloadTask has already been created
                var downloadTaskTvShow = await _dbContext
                    .DownloadTaskTvShow.AsTracking()
                    .WhereIntegrationOwnershipMatches(request.Integration)
                    .SingleOrDefaultAsync(
                        x => x.PlexServerId == tvShow.PlexServerId && x.PlexApiRatingKey == tvShow.PlexApiRatingKey,
                        cancellationToken
                    );

                if (downloadTaskTvShow is null)
                {
                    tvShowsToInsert.Add(tvShow.MapToDownloadTask(request.Integration));
                }

                var seasonIds = tvShow.Seasons.Select(x => x.Id).ToList();
                var directEpisodeSelections = request
                    .DownloadMedias.Where(x =>
                        x.Type == PlexMediaType.Episode
                        && x.PlexServerId == tvShow.PlexServerId
                        && x.PlexLibraryId == tvShow.PlexLibraryId
                    )
                    .ToList();
                seasonsIds.AddRange(directEpisodeSelections);
                seasonsIds.Add(
                    new DownloadMediaDTO
                    {
                        MediaIds = seasonIds,
                        PlexLibraryId = tvShow.PlexLibraryId,
                        PlexServerId = tvShow.PlexServerId,
                        Type = PlexMediaType.Season,
                        SelectionKind = null,
                        Qualities = [],
                        KeepCompletedInDownloadFolder = downloadMediaDto.KeepCompletedInDownloadFolder,
                    }
                );
            }
            if (seasonsIds.Count == 0)
                continue;

            // Insert the tvShowDownloadTask into the database
            _dbContext.DownloadTaskTvShow.AddRange(tvShowsToInsert);
            await _dbContext.SaveChangesAsync(cancellationToken);
            report = report with
            {
                TvShows = report.TvShows + tvShowsToInsert.Count,
                RootTaskIds = report.RootTaskIds.Concat(tvShowsToInsert.Select(x => x.Id)).Distinct().ToArray(),
            };

            // Create seasons downloadTasks
            var seasonsResult = await _commandExecutor.Send(
                new GenerateDownloadTaskTvShowSeasonsCommand(
                    new CreateDownloadTasksRequest(
                        seasonsIds,
                        request.DestinationFolderPathId,
                        request.CustomDestinationFolderPath,
                        request.Integration
                    )
                ),
                cancellationToken
            );
            if (seasonsResult.IsFailed)
                return seasonsResult.LogError();

            report += seasonsResult.Value;
        }

        return Result.Ok(report);
    }
}
