namespace Reaparr.Application;

public record GetMovieDownloadPreviewCommand(List<DownloadMediaDTO> DownloadMedias)
    : ICommand<Result<IEnumerable<DownloadPreview>>>;

public class GetMovieDownloadPreviewCommandValidator : AbstractValidator<GetMovieDownloadPreviewCommand>
{
    public GetMovieDownloadPreviewCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.DownloadMedias).NotNull();
        RuleForEach(x => x.DownloadMedias).NotNull().SetValidator(new DownloadMediaDTOValidator());
        RuleForEach(x => x.DownloadMedias)
            .Must(x => x is null || x.Type == PlexMediaType.Movie)
            .WithMessage("Movie preview selections must contain only movie media.");
    }
}

public class GetMovieDownloadPreviewCommandHandler
    : ICommandHandler<GetMovieDownloadPreviewCommand, Result<IEnumerable<DownloadPreview>>>
{
    private readonly IReaparrDbContext _dbContext;

    public GetMovieDownloadPreviewCommandHandler(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Result<IEnumerable<DownloadPreview>>> ExecuteAsync(
        GetMovieDownloadPreviewCommand command,
        CancellationToken cancellationToken
    ) => CreateMoviePreviews(command.DownloadMedias, cancellationToken);

    private async Task<Result<IEnumerable<DownloadPreview>>> CreateMoviePreviews(
        List<DownloadMediaDTO> downloadMedias,
        CancellationToken cancellationToken
    )
    {
        var previews = new List<DownloadPreview>();
        foreach (var selection in downloadMedias.MergeAndGroupList())
        {
            var movies = await _dbContext
                .PlexMovies.Where(x =>
                    selection.MediaIds.Contains(x.Id)
                    && x.PlexLibraryId == selection.PlexLibraryId
                    && x.PlexServerId == selection.PlexServerId
                    && x.PlexLibrary!.PlexServerId == selection.PlexServerId
                    && x.PlexLibrary.Type == PlexMediaType.Movie
                    && x.PlexLibrary.PlexServer!.IsEnabled
                )
                .Include(x => x.MediaDataList)
                .ToListAsync(cancellationToken);
            if (movies.Count != selection.MediaIds.Count)
                return ResultExtensions
                    .Create400BadRequestResult("Every selected Movie must belong to the requested library and server.")
                    .LogError();

            var requested = selection.Qualities.ToLookup(x => x.MediaId);
            foreach (var movie in movies)
                previews.Add(
                    movie.ToMovieDownloadPreview(
                        MovieDownloadParts.Select(movie, requested[movie.Id].FirstOrDefault()?.DataId)
                    )
                );
        }
        return Result.Ok(previews.OrderByNatural(x => x.Title));
    }
}
