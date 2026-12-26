namespace Reaparr.Application;

public record GenerateDownloadTaskTvShowEpisodesCommand : ICommand<Result<DownloadTaskCreationReport>>
{
    public GenerateDownloadTaskTvShowEpisodesCommand(CreateDownloadTasksRequest request)
    {
        Request = request;
    }

    public GenerateDownloadTaskTvShowEpisodesCommand(List<DownloadMediaDTO> downloadMediaDtos)
    {
        Request = new CreateDownloadTasksRequest(downloadMediaDtos);
    }

    public CreateDownloadTasksRequest Request { get; }

    internal PlexMediaType SelectionType { get; init; } = PlexMediaType.Episode;
}

public class GenerateDownloadTaskTvShowEpisodesCommandValidator
    : AbstractValidator<GenerateDownloadTaskTvShowEpisodesCommand>
{
    public GenerateDownloadTaskTvShowEpisodesCommandValidator()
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

public class GenerateDownloadTaskTvShowEpisodesCommandHandler
    : ICommandHandler<GenerateDownloadTaskTvShowEpisodesCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    public GenerateDownloadTaskTvShowEpisodesCommandHandler(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<GenerateDownloadTaskTvShowEpisodesCommandHandler>();
        _dbContext = dbContext;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskTvShowEpisodesCommand command,
        CancellationToken ct
    )
    {
        var request = command.Request;
        var downloadRootPath = (await _dbContext.GetDownloadFolder(request.Integration)).DirectoryPath;
        var groupedList = command.Request.DownloadMedias.MergeAndGroupList();
        var downloadMediaList = groupedList.FindAll(x => x.Type == PlexMediaType.Episode);
        if (!downloadMediaList.Any())
            return ResultExtensions.IsEmpty(nameof(downloadMediaList)).LogWarning();

        var selectionByEpisodeId = new Dictionary<int, DownloadMediaDTO>();
        foreach (var selection in downloadMediaList)
        foreach (var episodeId in selection.MediaIds)
            selectionByEpisodeId.TryAdd(episodeId, selection);

        var episodeIds = selectionByEpisodeId.Keys;
        _log.Here().Debug("Processing {PlexEpisodeIdsCount} episodes download tasks", episodeIds.Count);

        // Get all unique library IDs to optimize database queries
        var libraryIds = downloadMediaList.Select(x => x.PlexLibraryId).Distinct().ToList();

        // The required server navigation must stay visible under its enabled-server query filter.
        var visibleLibraryIds = await _dbContext
            .PlexLibraries.Where(x => libraryIds.Contains(x.Id) && x.PlexServer!.IsEnabled)
            .Select(x => x.Id)
            .ToListAsync(ct);
        var missingLibraryIds = libraryIds.Except(visibleLibraryIds).ToList();
        if (missingLibraryIds.Any())
        {
            _log.Here()
                .Warning("Missing libraries with IDs: {MissingLibraryIds}", string.Join(", ", missingLibraryIds));
            return Result.Fail("Missing libraries with IDs: {Join}", string.Join(", ", missingLibraryIds)).LogError();
        }

        var scope = await TvDownloadScope.ValidateAsync(_dbContext, downloadMediaList, ct);
        if (scope.IsCancelledOrFailed)
            return scope.LogIfFailed();

        var plexEpisodes = await _dbContext
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.TvShow)
            .Include(x => x.TvShowSeason)
            .Include(x => x.MediaDataList)
            .Where(x => episodeIds.Contains(x.Id))
            .ToListAsync(ct);

        if (!plexEpisodes.Any())
        {
            _log.Here().Warning("No episodes found for media IDs: {MediaIds}", string.Join(", ", episodeIds));
        }

        var tvShowDownloads = new List<DownloadTaskTvShow>();
        var rootTaskIds = new HashSet<Guid>();
        var downloadTasks = new List<DownloadTaskTvShowEpisodeFile>();
        var changedSeasons = new HashSet<DownloadTaskTvShowSeason>();
        var changedShows = new HashSet<DownloadTaskTvShow>();
        foreach (var tvShowEpisode in plexEpisodes)
        {
            var selection = selectionByEpisodeId[tvShowEpisode.Id];
            var requested = selection.Qualities.FirstOrDefault(x => x.MediaId == tvShowEpisode.Id);
            var parts = request.TorrentPartId is { } partId
                ? tvShowEpisode
                    .MediaDataList.Where(x => x.Id == requested?.DataId && x.PlexApiPartId == partId)
                    .ToList()
                : EpisodeDownloadParts.Select(tvShowEpisode, requested?.DataId);
            if (request.TorrentPartId.HasValue && parts.Count == 0)
                return ResultExtensions
                    .EntityNotFound(nameof(PlexTvShowEpisodeMediaData), $"PlexApiPartId={request.TorrentPartId}")
                    .LogError();
            if (parts.Count == 0)
            {
                _log.Here().Error("Failed to select quality for episode {EpisodeKey}", tvShowEpisode.PlexApiRatingKey);
                continue;
            }

            var plexTvShow = tvShowEpisode.TvShow!;
            var plexSeason = tvShowEpisode.TvShowSeason!;

            _log.Here()
                .Debug(
                    "Processing episode \"{EpisodeTitle}\" with key: {EpisodeKey} from season \"{SeasonTitle}\" with key: {SeasonKey} of show \"{TvShowTitle}\" with key: {ShowKey}",
                    tvShowEpisode.Title,
                    tvShowEpisode.PlexApiRatingKey,
                    plexSeason.Title,
                    plexSeason.PlexApiRatingKey,
                    plexTvShow.Title,
                    plexTvShow.PlexApiRatingKey
                );

            // Get or create Tv-show download tasks
            var downloadTaskTvShow = await GetOrCreateTvShowDownloadTaskAsync(
                plexTvShow,
                request.Integration,
                tvShowDownloads,
                ct
            );
            if (downloadTaskTvShow is null)
            {
                return Result.Fail("Failed to create or retrieve TV Show download task for {Title}", plexTvShow.Title);
            }
            rootTaskIds.Add(downloadTaskTvShow.Id);

            // Get or create season download task
            var downloadTaskTvShowSeason = GetOrCreateSeasonDownloadTask(plexSeason, downloadTaskTvShow);

            // Get or create episode download task
            var episodeDownloadTask = downloadTaskTvShowSeason
                .Children.AsQueryable()
                .WhereIntegrationOwnershipMatches(request.Integration)
                .FirstOrDefault(x => x.PlexApiRatingKey == tvShowEpisode.PlexApiRatingKey);
            if (episodeDownloadTask is null)
            {
                _log.Here()
                    .Debug(
                        "Creating new episode download task for episode {EpisodeKey}",
                        tvShowEpisode.PlexApiRatingKey
                    );
                episodeDownloadTask = tvShowEpisode.MapToDownloadTask(request.Integration);
                episodeDownloadTask.ParentId = downloadTaskTvShowSeason.Id;
                downloadTaskTvShowSeason.Children.Add(episodeDownloadTask);
                _dbContext.DownloadTaskTvShowEpisode.Add(episodeDownloadTask);
            }
            else
            {
                _log.Here()
                    .Debug(
                        "Found existing episode download task for episode {EpisodeKey} with ID {EpisodeId}",
                        tvShowEpisode.PlexApiRatingKey,
                        episodeDownloadTask.Id
                    );
            }

            var files = ProcessEpisodeMediaData(
                tvShowEpisode,
                episodeDownloadTask,
                selection,
                request,
                downloadRootPath,
                parts
            );
            if (files.Count > 0)
            {
                episodeDownloadTask.DownloadStatus = DownloadTaskActions.Aggregate(
                    episodeDownloadTask.Children.Select(x => x.DownloadStatus).ToList()
                );
                changedSeasons.Add(downloadTaskTvShowSeason);
                changedShows.Add(downloadTaskTvShow);
            }

            downloadTasks.AddRange(files);
        }

        foreach (var season in changedSeasons)
            season.DownloadStatus = DownloadTaskActions.Aggregate(
                season.Children.Select(x => x.DownloadStatus).ToList()
            );
        foreach (var show in changedShows)
            show.DownloadStatus = DownloadTaskActions.Aggregate(show.Children.Select(x => x.DownloadStatus).ToList());

        // Count only levels requested by the caller, before the save accepts the new parents.
        var createdShows =
            command.SelectionType == PlexMediaType.TvShow
                ? changedShows.Count(x => _dbContext.Entry(x).State == EntityState.Added)
                : 0;
        var createdSeasons =
            command.SelectionType != PlexMediaType.Episode
                ? changedSeasons.Count(x => _dbContext.Entry(x).State == EntityState.Added)
                : 0;
        if (downloadTasks.Count > 0)
        {
            var saveResult = await _dbContext.ExecuteTransactionOnceAsync(
                async (db, token) =>
                {
                    await db.SaveChangesAsync(token);
                    var logs = downloadTasks.ConvertAll(file => new DownloadTaskTvShowEpisodeFileLog
                    {
                        Status = DownloadStatus.Queued,
                        LogLevel = NotificationLevel.Information,
                        Message = $"DownloadTask {file.FileName} was queued for downloading",
                        DownloadTaskFileId = file.Id,
                        DownloadTaskTvShowEpisodeId = file.ParentId,
                        DownloadTaskTvShowSeasonId = file.Parent!.ParentId,
                        DownloadTaskTvShowId = file.Parent.Parent!.ParentId,
                        CreatedAt = DateTime.UtcNow,
                    });
                    await db.CreateDownloadClientLogs(logs, token);
                },
                ct
            );
            if (saveResult.IsCancelledOrFailed)
                return saveResult.LogIfFailed();
        }

        return Result.Ok(
            new DownloadTaskCreationReport
            {
                TvShows = createdShows,
                Seasons = createdSeasons,
                Episodes = downloadTasks.DistinctBy(x => x.ParentId).Count(),
                RootTaskIds = rootTaskIds.ToArray(),
            }
        );
    }

    private async Task<DownloadTaskTvShow?> GetOrCreateTvShowDownloadTaskAsync(
        PlexTvShow plexTvShow,
        IntegrationIdentity? integration,
        List<DownloadTaskTvShow> tvShowDownloads,
        CancellationToken ct
    )
    {
        // Check if the tvShowDownloadTask has already been created this run
        var downloadTaskTvShow = tvShowDownloads
            .AsQueryable()
            .WhereIntegrationOwnershipMatches(integration)
            .FirstOrDefault(x =>
                x.PlexServerId == plexTvShow.PlexServerId
                && x.PlexLibraryId == plexTvShow.PlexLibraryId
                && x.PlexApiRatingKey == plexTvShow.PlexApiRatingKey
            );

        // Check if the tvShowDownloadTask has already been created in the database
        if (downloadTaskTvShow is null)
        {
            downloadTaskTvShow = await _dbContext
                .DownloadTaskTvShow.AsTracking()
                .WhereIntegrationOwnershipMatches(integration)
                .IncludeAll()
                .SingleOrDefaultAsync(
                    x =>
                        x.PlexServerId == plexTvShow.PlexServerId
                        && x.PlexLibraryId == plexTvShow.PlexLibraryId
                        && x.PlexApiRatingKey == plexTvShow.PlexApiRatingKey,
                    ct
                );
            if (downloadTaskTvShow is not null)
                tvShowDownloads.Add(downloadTaskTvShow);
        }

        // Create a new TV Show download task if none exists
        if (downloadTaskTvShow is null)
        {
            downloadTaskTvShow = plexTvShow.MapToDownloadTask(integration);
            tvShowDownloads.Add(downloadTaskTvShow);
            _dbContext.DownloadTaskTvShow.Add(downloadTaskTvShow);
        }

        return downloadTaskTvShow;
    }

    private DownloadTaskTvShowSeason GetOrCreateSeasonDownloadTask(
        PlexTvShowSeason plexSeason,
        DownloadTaskTvShow downloadTaskTvShow
    )
    {
        // Check if the SeasonDownloadTask has already been created
        var integration = (
            downloadTaskTvShow.SonarrIntegrationId,
            downloadTaskTvShow.RadarrIntegrationId
        ).ToIntegrationIdentity();
        var downloadTaskTvShowSeason = downloadTaskTvShow
            .Children.AsQueryable()
            .WhereIntegrationOwnershipMatches(integration)
            .FirstOrDefault(x => x.PlexApiRatingKey == plexSeason.PlexApiRatingKey);

        if (downloadTaskTvShowSeason is null)
        {
            downloadTaskTvShowSeason = plexSeason.MapToDownloadTask(integration);
            downloadTaskTvShowSeason.ParentId = downloadTaskTvShow.Id;
            downloadTaskTvShow.Children.Add(downloadTaskTvShowSeason);
            _dbContext.DownloadTaskTvShowSeason.Add(downloadTaskTvShowSeason);
        }

        return downloadTaskTvShowSeason;
    }

    private List<DownloadTaskTvShowEpisodeFile> ProcessEpisodeMediaData(
        PlexTvShowEpisode tvShowEpisode,
        DownloadTaskTvShowEpisode episodeDownloadTask,
        DownloadMediaDTO downloadMediaDto,
        CreateDownloadTasksRequest request,
        string downloadRootPath,
        ICollection<PlexTvShowEpisodeMediaData> parts
    )
    {
        var downloadFiles = parts
            .Where(mediaData =>
                !episodeDownloadTask.Children.Any(existing =>
                    existing.PlexApiMediaId == mediaData.PlexApiMediaId
                    && existing.PlexApiPartId == mediaData.PlexApiPartId
                )
            )
            .Select(x =>
                x.MapToDownloadTask(
                    tvShowEpisode,
                    x.GetDownloadFileName(
                        tvShowEpisode.MediaDataList,
                        episodeDownloadTask.Children.Select(file => file.FileName)
                    ),
                    request,
                    downloadRootPath,
                    downloadMediaDto.KeepCompletedInDownloadFolder
                )
            )
            .ToList();

        episodeDownloadTask.Children.AddRange(downloadFiles);
        _dbContext.DownloadTaskTvShowEpisodeFile.AddRange(downloadFiles);

        return downloadFiles;
    }
}
