namespace Reaparr.Application;

public record GenerateDownloadTaskOtherVideosCommand : ICommand<Result<DownloadTaskCreationReport>>
{
    public GenerateDownloadTaskOtherVideosCommand(CreateDownloadTasksRequest request) => Request = request;

    public GenerateDownloadTaskOtherVideosCommand(List<DownloadMediaDTO> downloadMediaDtos)
        : this(new CreateDownloadTasksRequest(downloadMediaDtos)) { }

    public CreateDownloadTasksRequest Request { get; }
}

public class GenerateDownloadTaskOtherVideosCommandValidator : AbstractValidator<GenerateDownloadTaskOtherVideosCommand>
{
    public GenerateDownloadTaskOtherVideosCommandValidator()
    {
        RuleFor(x => x.Request)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.Request.DownloadMedias).NotNull().NotEmpty();
                RuleForEach(x => x.Request.DownloadMedias).NotNull().SetValidator(new DownloadMediaDTOValidator());
            });
    }
}

public class GenerateDownloadTaskOtherVideosCommandHandler
    : ICommandHandler<GenerateDownloadTaskOtherVideosCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    public GenerateDownloadTaskOtherVideosCommandHandler(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<GenerateDownloadTaskOtherVideosCommandHandler>();
        _dbContext = dbContext;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskOtherVideosCommand command,
        CancellationToken cancellationToken
    )
    {
        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GenerateDownloadTaskOtherVideosCommand)).LogWarning();

        var request = command.Request;
        var selections = request.DownloadMedias.MergeAndGroupList().FindAll(x => x.Type == PlexMediaType.OtherVideos);
        if (selections.Count == 0)
            return ResultExtensions.IsEmpty(nameof(selections)).LogWarning();
        if (request.Integration is not null)
            return ResultExtensions
                .Create400BadRequestResult("Other Video downloads do not support Sonarr or Radarr integrations.")
                .LogError();

        // Older dialogs used zero for a one-off directory, not a saved FolderPath.
        if (request.DestinationFolderPathId == 0 && !string.IsNullOrWhiteSpace(request.CustomDestinationFolderPath))
            request = request with { DestinationFolderPathId = null };
        if (
            request.DestinationFolderPathId is { } destinationId
            && !await _dbContext.FolderPaths.AnyAsync(x => x.Id == destinationId, cancellationToken)
        )
            return ResultExtensions.Create400BadRequestResult("The selected destination folder does not exist.");

        _log.Here().Debug("Creating {MediaCount} Other Video download tasks", selections.Sum(x => x.MediaIds.Count));
        var rootTaskIds = new HashSet<Guid>();
        var allDownloadTasks = new List<DownloadTaskOtherVideo>();
        foreach (var selection in selections)
        {
            var library = await _dbContext
                .PlexLibraries.Include(x => x.PlexServer)
                .GetAsync(selection.PlexLibraryId, cancellationToken);
            if (
                library is null
                || library.PlexServerId != selection.PlexServerId
                || library.Type != PlexMediaType.OtherVideos
            )
                return ResultExtensions
                    .Create400BadRequestResult(
                        "The selected library does not match the requested server or media type."
                    )
                    .LogError();

            var videos = await _dbContext
                .PlexOtherVideos.Where(x =>
                    selection.MediaIds.Contains(x.Id)
                    && x.PlexLibraryId == library.Id
                    && x.PlexServerId == library.PlexServerId
                )
                .Include(x => x.MediaDataList)
                .ToListAsync(cancellationToken);
            if (videos.Count != selection.MediaIds.Count)
                return ResultExtensions
                    .Create400BadRequestResult(
                        "Every selected Other Video must belong to the requested library and server."
                    )
                    .LogError();

            var downloadRootPath = (await _dbContext.GetDownloadFolder(request.Integration)).DirectoryPath;

            var videoRatingKeys = videos.Select(x => x.PlexApiRatingKey).ToArray();
            var existingVideoTasks = await _dbContext
                .DownloadTaskOtherVideos.WhereIntegrationOwnershipMatches(request.Integration)
                .Where(x =>
                    x.PlexServerId == library.PlexServerId
                    && x.PlexLibraryId == library.Id
                    && videoRatingKeys.Contains(x.PlexApiRatingKey)
                )
                .Select(x => new { x.Id, x.PlexApiRatingKey })
                .ToListAsync(cancellationToken);
            var existingRoots = existingVideoTasks.ToLookup(x => x.PlexApiRatingKey, x => x.Id);

            var downloadTasks = new List<DownloadTaskOtherVideo>();
            foreach (var video in videos)
            {
                if (existingRoots.Contains(video.PlexApiRatingKey))
                {
                    rootTaskIds.UnionWith(existingRoots[video.PlexApiRatingKey]);
                    _log.Here()
                        .Debug(
                            "Skipping duplicate Other Video download task for {Title} ({RatingKey})",
                            video.Title,
                            video.PlexApiRatingKey
                        );
                    continue;
                }

                var requestedQuality = selection.Qualities.FirstOrDefault(x => x.MediaId == video.Id);
                var parts = OtherVideoDownloadParts.Select(video, requestedQuality?.DataId);
                if (parts.Count == 0)
                {
                    _log.Here()
                        .Warning("Other Video {Title} (ID: {Id}) has no suitable media data", video.Title, video.Id);
                    continue;
                }

                if (parts.Any(x => x.PlexLibraryId != library.Id || x.PlexServerId != library.PlexServerId))
                    return ResultExtensions
                        .Create400BadRequestResult("The selected original ownership is invalid.")
                        .LogError();

                var task = video.MapToDownloadTask(request.Integration);
                task.Children.AddRange(
                    parts.Select(x =>
                        x.MapToDownloadTask(
                            video,
                            x.GetDownloadFileName(parts, []),
                            request,
                            downloadRootPath,
                            selection.KeepCompletedInDownloadFolder
                        )
                    )
                );
                task.Calculate();
                downloadTasks.Add(task);
            }

            downloadTasks.SetRelationshipIds(library.PlexServerId, library.Id);
            allDownloadTasks.AddRange(downloadTasks);
        }

        if (allDownloadTasks.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport { RootTaskIds = rootTaskIds.ToArray() });

        _dbContext.DownloadTaskOtherVideos.AddRange(allDownloadTasks);
        var logs = allDownloadTasks
            .SelectMany(task =>
                task.Children.Select(file => new DownloadTaskOtherVideoFileLog
                {
                    DownloadTaskFileId = file.Id,
                    DownloadTaskOtherVideoId = file.ParentId,
                    CreatedAt = DateTime.UtcNow,
                    Status = DownloadStatus.Queued,
                    LogLevel = NotificationLevel.Information,
                    Message = $"DownloadTask {file.FileName} was queued for downloading",
                })
            )
            .ToList();
        _dbContext.DownloadTaskOtherVideoFileLogs.AddRange(logs);
        var saved = await Result.Try(() => _dbContext.SaveChangesAsync(cancellationToken));
        if (saved.IsCancelledOrFailed)
            return saved.LogIfFailed().ToResult();
        foreach (var downloadTask in allDownloadTasks)
            rootTaskIds.Add(downloadTask.Id);
        return Result.Ok(
            new DownloadTaskCreationReport { OtherVideos = allDownloadTasks.Count, RootTaskIds = rootTaskIds.ToArray() }
        );
    }
}
