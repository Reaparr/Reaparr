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

        var seasons = new List<DownloadMediaDTO>();
        var request = command.Request;
        var seasonPlacement = new Dictionary<int, bool>();
        foreach (var selection in groupedList.Where(x => x.Type == PlexMediaType.Season))
        foreach (var id in selection.MediaIds)
            seasonPlacement[id] = selection.KeepCompletedInDownloadFolder;

        foreach (var downloadMediaDto in plexTvShowList)
        {
            var mediaIds = downloadMediaDto.MediaIds.Distinct().ToList();
            var plexTvShows = await _dbContext
                .PlexTvShows.Include(x => x.Seasons.Where(season => season.Episodes.Any(e => e.MediaDataList.Any())))
                .Where(x => mediaIds.Contains(x.Id))
                .ToListAsync(cancellationToken);
            foreach (var tvShow in plexTvShows)
            {
                if (tvShow.Seasons.Count == 0)
                    continue;

                foreach (
                    var placement in tvShow.Seasons.GroupBy(x =>
                        seasonPlacement.GetValueOrDefault(x.Id, downloadMediaDto.KeepCompletedInDownloadFolder)
                    )
                )
                {
                    seasons.Add(
                        new DownloadMediaDTO
                        {
                            MediaIds = placement.Select(x => x.Id).ToList(),
                            PlexLibraryId = tvShow.PlexLibraryId,
                            PlexServerId = tvShow.PlexServerId,
                            Type = PlexMediaType.Season,
                            SelectionKind = null,
                            Qualities = [],
                            KeepCompletedInDownloadFolder = placement.Key,
                        }
                    );
                }
            }
        }

        if (seasons.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport());

        // Dispatch every placement group together so a later failure cannot strand an earlier group.
        seasons.AddRange(request.DownloadMedias.Where(x => x.Type == PlexMediaType.Episode));
        return await _commandExecutor.Send(
            new GenerateDownloadTaskTvShowSeasonsCommand(request with { DownloadMedias = seasons })
            {
                SelectionType = PlexMediaType.TvShow,
            },
            cancellationToken
        );
    }
}
