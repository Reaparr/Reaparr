namespace Reaparr.Application;

public sealed class GetMediaFileInfoBatchEndpointRequest
{
    public required PlexMediaType RootType { get; init; }
    public required int RootId { get; init; }
    public required int[] MediaIds { get; init; }
}

public sealed class GetMediaFileInfoBatchEndpointRequestValidator : Validator<GetMediaFileInfoBatchEndpointRequest>
{
    public GetMediaFileInfoBatchEndpointRequestValidator()
    {
        RuleFor(x => x.RootType).Must(type => type is PlexMediaType.TvShow or PlexMediaType.MusicArtist);
        RuleFor(x => x.RootId).GreaterThan(0);
        RuleFor(x => x.MediaIds).Must(ids => ids is { Length: > 0 and <= GetMediaInspectionCommand.MaxBatchSize });
        RuleForEach(x => x.MediaIds).GreaterThan(0);
    }
}

public sealed record PlexMediaFileInfoBatchItemDTO
{
    public required int MediaId { get; init; }
    public required List<PlexMediaFileInfoDTO> Files { get; init; }
}

/// <summary>
/// Preloads file and stream details in one Plex request for up to 25 episodes of one show or tracks by one artist.
/// Match results by Reaparr media ID, not position: the response omits items outside that show or artist and items Plex skips.
/// </summary>
public sealed class GetMediaFileInfoBatchEndpoint
    : Endpoint<GetMediaFileInfoBatchEndpointRequest, ResultDTO<List<PlexMediaFileInfoBatchItemDTO>>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetMediaFileInfoBatchEndpoint(IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public override void Configure()
    {
        Post(ApiRoutes.PlexMediaController + "/file-info/batch");
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<List<PlexMediaFileInfoBatchItemDTO>>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status502BadGateway, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetMediaFileInfoBatchEndpointRequest req, CancellationToken ct)
    {
        Task<List<InspectionItem>> Find<T>(IQueryable<T> query)
            where T : BasePlexMedia =>
            query
                .Where(x => req.MediaIds.Contains(x.Id) && x.PlexServer != null && x.PlexLibrary != null)
                .Select(x => new InspectionItem(
                    x.Id,
                    x.PlexApiRatingKey,
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexLibrary!.Key
                ))
                .ToListAsync(ct);

        var items = req.RootType switch
        {
            PlexMediaType.TvShow => await Find(
                _dbContext.PlexTvShowEpisodes.Where(x =>
                    x.TvShowId == req.RootId
                    && x.TvShow != null
                    && x.PlexServerId == x.TvShow.PlexServerId
                    && x.PlexLibraryId == x.TvShow.PlexLibraryId
                )
            ),
            PlexMediaType.MusicArtist => await Find(
                _dbContext.PlexMusicTracks.Where(x =>
                    x.PlexAlbum != null
                    && x.PlexAlbum.PlexArtistId == req.RootId
                    && x.PlexAlbum.PlexArtist != null
                    && x.PlexServerId == x.PlexAlbum.PlexServerId
                    && x.PlexLibraryId == x.PlexAlbum.PlexLibraryId
                    && x.PlexServerId == x.PlexAlbum.PlexArtist.PlexServerId
                    && x.PlexLibraryId == x.PlexAlbum.PlexArtist.PlexLibraryId
                )
            ),
            _ => [],
        };
        if (items.Count == 0)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(req.RootType.ToString(), req.RootId), ct);
            return;
        }

        var scope = items[0];
        var result = await _commandExecutor.Send(
            new GetMediaInspectionCommand(
                scope.PlexServerId,
                scope.PlexLibraryId,
                scope.Key,
                items.Select(x => x.PlexApiRatingKey).Distinct().ToArray(),
                true
            ),
            ct
        );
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

        var available = new List<PlexMediaFileInfoBatchItemDTO>(items.Count);
        foreach (var item in items)
            if (result.Value.FilesByRatingKey.TryGetValue(item.PlexApiRatingKey, out var files))
                available.Add(new PlexMediaFileInfoBatchItemDTO { MediaId = item.Id, Files = files });
        await Send.FluentResult(Result.Ok(available), ct);
    }

    private sealed record InspectionItem(int Id, int PlexApiRatingKey, int PlexServerId, int PlexLibraryId, string Key);
}
