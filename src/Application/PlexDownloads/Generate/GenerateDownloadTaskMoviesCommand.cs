namespace Reaparr.Application;

/// <summary>
/// Creates <see cref="DownloadTaskMovie">DownloadTaskMovies</see> from <see cref="PlexMovie">PlexMovies</see> and inserts it into Database.
/// </summary>
/// <returns>The created <see cref="DownloadTaskGeneric"/>.</returns>
public record GenerateDownloadTaskMoviesCommand : ICommand<Result<DownloadTaskCreationReport>>
{
    public GenerateDownloadTaskMoviesCommand(CreateDownloadTasksRequest request)
    {
        Request = request;
    }

    public GenerateDownloadTaskMoviesCommand(List<DownloadMediaDTO> downloadMediaDtos)
    {
        Request = new CreateDownloadTasksRequest(downloadMediaDtos);
    }

    public CreateDownloadTasksRequest Request { get; }
}

public class GenerateDownloadTaskMoviesCommandValidator : AbstractValidator<GenerateDownloadTaskMoviesCommand>
{
    public GenerateDownloadTaskMoviesCommandValidator()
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

public class GenerateDownloadTaskMoviesCommandHandler
    : ICommandHandler<GenerateDownloadTaskMoviesCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    public GenerateDownloadTaskMoviesCommandHandler(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<GenerateDownloadTaskMoviesCommandHandler>();
        _dbContext = dbContext;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskMoviesCommand command,
        CancellationToken cancellationToken
    )
    {
        var groupedList = command.Request.DownloadMedias.MergeAndGroupList();
        var request = command.Request;
        var plexMoviesList = groupedList.FindAll(x => x.Type == PlexMediaType.Movie);
        if (!plexMoviesList.Any())
            return ResultExtensions.IsEmpty(nameof(plexMoviesList)).LogWarning();

        _log.Here()
            .Debug(
                "Creating {PlexMovieIdsCount} movie download tasks",
                plexMoviesList.SelectMany(x => x.MediaIds).ToList().Count
            );

        var rootTaskIds = new HashSet<Guid>();
        var allDownloadTasks = new List<DownloadTaskMovie>();
        foreach (var downloadMediaDto in plexMoviesList)
        {
            var downloadTasks = new List<DownloadTaskMovie>();

            var plexLibrary = await _dbContext
                .PlexLibraries.Include(x => x.PlexServer)
                .Include(x => x.DefaultDestination)
                .GetAsync(downloadMediaDto.PlexLibraryId, cancellationToken);
            if (plexLibrary is null)
            {
                ResultExtensions.EntityNotFound(nameof(PlexLibrary), downloadMediaDto.PlexLibraryId).LogError();
                continue;
            }

            if (plexLibrary.PlexServerId != downloadMediaDto.PlexServerId || plexLibrary.Type != PlexMediaType.Movie)
                return ResultExtensions
                    .Create400BadRequestResult(
                        "The selected Movie library does not match the requested server or media type."
                    )
                    .LogError();

            var plexServer = plexLibrary.PlexServer!;
            var downloadRootPath = (await _dbContext.GetDownloadFolder(request.Integration)).DirectoryPath;

            var plexMovies = await _dbContext
                .PlexMovies.Where(x =>
                    downloadMediaDto.MediaIds.Contains(x.Id)
                    && x.PlexLibraryId == plexLibrary.Id
                    && x.PlexServerId == plexLibrary.PlexServerId
                )
                .IncludeAll()
                .ToListAsync(cancellationToken);

            if (plexMovies.Count != downloadMediaDto.MediaIds.Count)
                return ResultExtensions
                    .Create400BadRequestResult("Every selected Movie must belong to the requested library and server.")
                    .LogError();

            var movieRatingKeys = plexMovies.Select(x => x.PlexApiRatingKey).ToArray();
            var existingMovieTasks = await _dbContext
                .DownloadTaskMovie.WhereIntegrationOwnershipMatches(request.Integration)
                .Where(x => x.PlexServerId == plexServer.Id && movieRatingKeys.Contains(x.PlexApiRatingKey))
                .Select(task => new
                {
                    task.Id,
                    task.PlexApiRatingKey,
                    // A persisted part can distinguish two source movies sharing a rating key.
                    SourceId = _dbContext
                        .PlexMovieData.Where(part =>
                            part.PlexLibraryId == plexLibrary.Id
                            && part.PlexApiRatingKey == task.PlexApiRatingKey
                            && task.Children.Any(file =>
                                file.PlexApiMediaId == part.PlexApiMediaId && file.PlexApiPartId == part.PlexApiPartId
                            )
                        )
                        .OrderBy(part => part.PlexMovieId)
                        .Select(part => (int?)part.PlexMovieId)
                        .FirstOrDefault(),
                })
                .ToListAsync(cancellationToken);
            var existingRoots = new Dictionary<(int RatingKey, int? SourceId), Guid>(existingMovieTasks.Count);
            foreach (var task in existingMovieTasks)
                existingRoots.TryAdd((task.PlexApiRatingKey, task.SourceId), task.Id);

            foreach (var plexMovie in plexMovies)
            {
                // Preserve rating-key deduplication when the original parts are no longer in the library.
                if (
                    existingRoots.TryGetValue((plexMovie.PlexApiRatingKey, plexMovie.Id), out var rootId)
                    || existingRoots.TryGetValue((plexMovie.PlexApiRatingKey, null), out rootId)
                )
                {
                    rootTaskIds.Add(rootId);
                    _log.Here()
                        .Debug(
                            "Skipping duplicate movie download task for {MovieTitle} ({MovieKey})",
                            plexMovie.Title,
                            plexMovie.PlexApiRatingKey
                        );
                    continue;
                }

                var movieDownloadTask = plexMovie.MapToDownloadTask(request.Integration);

                var requested = downloadMediaDto.Qualities.FirstOrDefault(x => x.MediaId == plexMovie.Id);
                var allPartsForSelectedMedia = MovieDownloadParts.Select(plexMovie, requested?.DataId);
                if (allPartsForSelectedMedia.Count == 0)
                {
                    _log.Here()
                        .Error(
                            "Failed to select quality for movie {MovieTitle} (ID: {MovieId})",
                            plexMovie.Title,
                            plexMovie.Id
                        );
                    movieDownloadTask.Calculate();
                    downloadTasks.Add(movieDownloadTask);
                    continue;
                }

                // Map all parts to DownloadTaskMovieFile and add to movieDownloadTask
                movieDownloadTask.Children.AddRange(
                    allPartsForSelectedMedia.Select(x =>
                        x.MapToDownloadTask(
                            plexMovie,
                            request,
                            downloadRootPath,
                            downloadMediaDto.KeepCompletedInDownloadFolder
                        )
                    )
                );
                movieDownloadTask.Calculate();
                downloadTasks.Add(movieDownloadTask);
            }

            if (downloadTasks.Count > 0)
                downloadTasks.SetRelationshipIds(plexServer.Id, plexLibrary.Id);
            allDownloadTasks.AddRange(downloadTasks);
        }

        if (allDownloadTasks.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport { RootTaskIds = rootTaskIds.ToArray() });

        _dbContext.DownloadTaskMovie.AddRange(allDownloadTasks);

        var logs = new List<DownloadTaskMovieFileLog>();
        foreach (var downloadTaskMovie in allDownloadTasks)
        {
            rootTaskIds.Add(downloadTaskMovie.Id);
            logs.AddRange(
                downloadTaskMovie.Children.Select(downloadTaskMovieFile => new DownloadTaskMovieFileLog
                {
                    Status = DownloadStatus.Queued,
                    LogLevel = NotificationLevel.Information,
                    Message = $"DownloadTask {downloadTaskMovieFile.FileName} was queued for downloading",
                    DownloadTaskFileId = downloadTaskMovieFile.Id,
                    CreatedAt = DateTime.UtcNow,
                    DownloadTaskMovieId = downloadTaskMovieFile.ParentId,
                })
            );
        }

        _dbContext.DownloadTaskMovieFileLogs.AddRange(logs);
        var saved = await Result.Try(() => _dbContext.SaveChangesAsync(cancellationToken));
        if (saved.IsCancelledOrFailed)
            return saved.LogIfFailed().ToResult();

        return Result.Ok(
            new DownloadTaskCreationReport
            {
                Movies = allDownloadTasks.Count(x => x.Children.Count > 0),
                RootTaskIds = rootTaskIds.ToArray(),
            }
        );
    }
}
