namespace Reaparr.PlexApi;

public class GetAllMediaEpisodesCommandHandler
    : ICommandHandler<GetAllMediaEpisodesCommand, Result<List<PlexTvShowEpisode>>>
{
    private readonly ICommandExecutor _commandExecutor;

    public GetAllMediaEpisodesCommandHandler(ICommandExecutor commandExecutor)
    {
        _commandExecutor = commandExecutor;
    }

    public async Task<Result<List<PlexTvShowEpisode>>> ExecuteAsync(
        GetAllMediaEpisodesCommand command,
        CancellationToken ct
    )
    {
        var plexLibrary = command.PlexLibrary;

        var mediaListResult = await _commandExecutor.Send(
            new GetAllMediaByTypeFromPlexApiCommand(plexLibrary, PlexMediaType.Episode),
            ct
        );

        if (mediaListResult.IsFailed)
            return mediaListResult.ToResult().LogIfFailed();

        var mediaList = mediaListResult.Value.ConsumePlexTvShowEpisodes();
        return Result.Ok(mediaList);
    }
}
