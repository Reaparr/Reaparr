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
        var newRoots = new List<DownloadTaskMovie>();
        var createdFiles = new List<DownloadTaskMovieFile>();
        var admittedMovies = 0;
        foreach (var downloadMediaDto in plexMoviesList)
        {
            var plexLibrary = await _dbContext
                .PlexLibraries.Include(x => x.PlexServer)
                .Include(x => x.DefaultDestination)
                .GetAsync(downloadMediaDto.PlexLibraryId, cancellationToken);
            if (
                plexLibrary is null
                || plexLibrary.PlexServerId != downloadMediaDto.PlexServerId
                || plexLibrary.Type != PlexMediaType.Movie
            )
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
                .DownloadTaskMovie.AsTracking()
                .AsSingleQuery()
                .WhereIntegrationOwnershipMatches(request.Integration)
                .Where(x => x.PlexServerId == plexServer.Id && movieRatingKeys.Contains(x.PlexApiRatingKey))
                .Select(task => new
                {
                    Root = task,
                    Files = task
                        .Children.Select(x => new
                        {
                            x.PlexApiMediaId,
                            x.PlexApiPartId,
                            x.DownloadStatus,
                            x.FileName,
                        })
                        .ToList(),
                    CanRestoreEmpty = !task.Children.Any()
                        && _dbContext.PlexMovies.Count(movie =>
                            movie.PlexLibraryId == plexLibrary.Id && movie.PlexApiRatingKey == task.PlexApiRatingKey
                        ) == 1,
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
            var existingRoots = existingMovieTasks.ToLookup(x => (x.Root.PlexApiRatingKey, x.SourceId));

            foreach (var plexMovie in plexMovies)
            {
                var requested = downloadMediaDto.Qualities.FirstOrDefault(x => x.MediaId == plexMovie.Id);
                var parts = request.TorrentPartId is { } partId
                    ? plexMovie
                        .MediaDataList.Where(x => x.Id == requested?.DataId && x.PlexApiPartId == partId)
                        .ToList()
                    : MovieDownloadParts.Select(plexMovie, requested?.DataId);
                if (request.TorrentPartId.HasValue && parts.Count == 0)
                    return ResultExtensions
                        .EntityNotFound(nameof(PlexMovieMediaData), $"PlexApiPartId={request.TorrentPartId}")
                        .LogError();
                var existing = existingRoots[(plexMovie.PlexApiRatingKey, plexMovie.Id)].FirstOrDefault()
                    ?? existingRoots[(plexMovie.PlexApiRatingKey, null)].FirstOrDefault();
                var root = existing?.Root ?? plexMovie.MapToDownloadTask(request.Integration);
                if (existing is null)
                    newRoots.Add(root);
                else
                {
                    rootTaskIds.Add(root.Id);
                    // A rating-key fallback alone does not identify a version or disambiguate sibling movies.
                    var matchedParts = parts.RemoveAll(part =>
                        existing.Files.Any(file =>
                            file.PlexApiMediaId == part.PlexApiMediaId && file.PlexApiPartId == part.PlexApiPartId
                        )
                    );
                    var canRestore =
                        matchedParts > 0
                        || request.TorrentPartId.HasValue && existing.SourceId == plexMovie.Id
                        || existing.CanRestoreEmpty && existingRoots[(plexMovie.PlexApiRatingKey, null)].Count() == 1;
                    if (root.PlexLibraryId != plexLibrary.Id || !canRestore || parts.Count == 0)
                    {
                        _log.Here()
                            .Debug(
                                "Skipping duplicate movie download task for {MovieTitle} ({MovieKey})",
                                plexMovie.Title,
                                plexMovie.PlexApiRatingKey
                            );
                        continue;
                    }
                    root.DownloadStatus = DownloadTaskActions.Aggregate([
                        .. existing.Files.Select(x => x.DownloadStatus),
                        DownloadStatus.Queued,
                    ]);
                }

                if (parts.Count == 0)
                {
                    _log.Here()
                        .Error(
                            "Failed to select quality for movie {MovieTitle} (ID: {MovieId})",
                            plexMovie.Title,
                            plexMovie.Id
                        );
                    continue;
                }

                admittedMovies++;
                foreach (var part in parts)
                    createdFiles.Add(
                        part.MapToDownloadTask(
                            root,
                            part.GetDownloadFileName(
                                plexMovie.MediaDataList,
                                existing?.Files.Select(x => x.FileName) ?? []
                            ),
                            request,
                            downloadRootPath,
                            downloadMediaDto.KeepCompletedInDownloadFolder
                        )
                    );
            }
        }

        if (newRoots.Count == 0 && createdFiles.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport { RootTaskIds = rootTaskIds.ToArray() });

        _dbContext.DownloadTaskMovie.AddRange(newRoots);
        _dbContext.DownloadTaskMovieFile.AddRange(createdFiles);
        rootTaskIds.UnionWith(newRoots.Select(x => x.Id));
        var logs = createdFiles.Select(file => new DownloadTaskMovieFileLog
        {
            Status = DownloadStatus.Queued,
            LogLevel = NotificationLevel.Information,
            Message = $"DownloadTask {file.FileName} was queued for downloading",
            DownloadTaskFileId = file.Id,
            CreatedAt = DateTime.UtcNow,
            DownloadTaskMovieId = file.ParentId,
        });

        _dbContext.DownloadTaskMovieFileLogs.AddRange(logs);
        var saved = await Result.Try(() => _dbContext.SaveChangesAsync(cancellationToken));
        if (saved.IsCancelledOrFailed)
            return saved.LogIfFailed().ToResult();

        return Result.Ok(
            new DownloadTaskCreationReport { Movies = admittedMovies, RootTaskIds = rootTaskIds.ToArray() }
        );
    }
}
