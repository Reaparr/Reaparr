namespace Reaparr.Application;

public sealed class GetMediaFileInfoEndpointRequest
{
    [SetsRequiredMembers]
    public GetMediaFileInfoEndpointRequest(int plexMediaId, PlexMediaType type)
    {
        PlexMediaId = plexMediaId;
        Type = type;
    }

    public required int PlexMediaId { get; init; }

    [QueryParam, BindFrom("type")]
    public required PlexMediaType Type { get; init; }
}

public sealed class GetMediaFileInfoEndpointRequestValidator : Validator<GetMediaFileInfoEndpointRequest>
{
    public GetMediaFileInfoEndpointRequestValidator()
    {
        RuleFor(x => x.PlexMediaId).GreaterThan(0);
        RuleFor(x => x.Type)
            .Must(x =>
                x
                    is PlexMediaType.Movie
                        or PlexMediaType.Episode
                        or PlexMediaType.MusicTrack
                        or PlexMediaType.OtherVideos
            );
    }
}

/// <summary>
/// Reads current file availability and stream details from Plex for one movie, episode, music track or other video.
/// A single Reaparr media ID covers all versions of the item, with one result per file part.
/// </summary>
public sealed class GetMediaFileInfoEndpoint
    : Endpoint<GetMediaFileInfoEndpointRequest, ResultDTO<List<PlexMediaFileInfoDTO>>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetMediaFileInfoEndpoint(IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexMediaController + "/file-info/{PlexMediaId}");
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<List<PlexMediaFileInfoDTO>>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status502BadGateway, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetMediaFileInfoEndpointRequest req, CancellationToken ct)
    {
        Task<GetMediaInspectionCommand?> Find<T>(IQueryable<T> items)
            where T : BasePlexMedia =>
            items
                .Where(x => x.Id == req.PlexMediaId && x.PlexLibrary != null && x.PlexServer != null)
                .Select(x => new GetMediaInspectionCommand(
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexLibrary!.Key,
                    new[] { x.PlexApiRatingKey },
                    true
                ))
                .SingleOrDefaultAsync(ct);

        var command = req.Type switch
        {
            PlexMediaType.Movie => await Find(_dbContext.PlexMovies),
            PlexMediaType.Episode => await Find(_dbContext.PlexTvShowEpisodes),
            PlexMediaType.MusicTrack => await Find(_dbContext.PlexMusicTracks),
            PlexMediaType.OtherVideos => await Find(_dbContext.PlexOtherVideos),
            _ => null,
        };
        if (command is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(req.Type.ToString(), req.PlexMediaId), ct);
            return;
        }

        var result = await _commandExecutor.Send(command, ct);
        if (result.IsCancelledOrFailed)
        {
            result.LogIfFailed();
            if (!ct.IsCancellationRequested)
                await Send.FluentResult(
                    ResultExtensions.Create502BadGatewayResult("Plex file information is unavailable."),
                    ct
                );
            return;
        }
        await Send.FluentResult(Result.Ok(result.Value.FilesByRatingKey[command.RatingKeys[0]]), ct);
    }
}
