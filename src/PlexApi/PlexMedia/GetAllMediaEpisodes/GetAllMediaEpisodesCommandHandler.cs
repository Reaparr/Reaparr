namespace Reaparr.PlexApi;

public class GetAllMediaEpisodesCommandValidator : Validator<GetAllMediaEpisodesCommand>
{
    public GetAllMediaEpisodesCommandValidator()
    {
        RuleFor(x => x.PlexLibrary).NotNull();
    }
}

public class GetAllMediaEpisodesCommandHandler
    : ICommandHandler<GetAllMediaEpisodesCommand, Result<List<PlexTvShowEpisode>>>
{
    private readonly ILogger _log;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetAllMediaEpisodesCommandHandler(
        ILogger log,
        ILibrarySyncProgressStore librarySyncProgressStore,
        IPlexApiClientFactory plexApiClientFactory
    )
    {
        _log = log.ForContext<GetAllMediaEpisodesCommandHandler>();
        _librarySyncProgressStore = librarySyncProgressStore;
        _plexApiClientFactory = plexApiClientFactory;
    }

    public Task<Result<List<PlexTvShowEpisode>>> ExecuteAsync(GetAllMediaEpisodesCommand command, CancellationToken ct)
    {
        var inventory = new GetAllMediaByTypeFromPlexApiCommand(command.PlexLibrary, PlexMediaType.Episode);
        var paging = new LibraryPaging(inventory, _log, _librarySyncProgressStore);
        return paging.ReadAsync(_plexApiClientFactory, static item => item.ToPlexTvShowEpisode(), ct);
    }
}
