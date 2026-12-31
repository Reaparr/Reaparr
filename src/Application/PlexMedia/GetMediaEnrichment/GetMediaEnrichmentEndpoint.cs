namespace Reaparr.Application;

public sealed class GetMediaEnrichmentEndpointRequest
{
    [SetsRequiredMembers]
    public GetMediaEnrichmentEndpointRequest(int plexMediaId, PlexMediaType type)
    {
        PlexMediaId = plexMediaId;
        Type = type;
    }

    public required int PlexMediaId { get; init; }

    [QueryParam, BindFrom("type")]
    public required PlexMediaType Type { get; init; }
}

public sealed class GetMediaEnrichmentEndpointRequestValidator : Validator<GetMediaEnrichmentEndpointRequest>
{
    public GetMediaEnrichmentEndpointRequestValidator()
    {
        RuleFor(x => x.PlexMediaId).GreaterThan(0);
        RuleFor(x => x.Type)
            .Must(x =>
                x
                    is PlexMediaType.Movie
                        or PlexMediaType.TvShow
                        or PlexMediaType.MusicArtist
                        or PlexMediaType.OtherVideos
            );
    }
}

/// <summary>
/// Supplements the media details page with credits, ratings and external links from Plex.
/// If Plex is unavailable, the response can still include Radarr movie links or Sonarr series links and metadata.
/// </summary>
public sealed class GetMediaEnrichmentEndpoint
    : Endpoint<GetMediaEnrichmentEndpointRequest, ResultDTO<PlexMediaEnrichmentDTO>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetMediaEnrichmentEndpoint(IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexMediaController + "/enrichment/{PlexMediaId}");
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexMediaEnrichmentDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetMediaEnrichmentEndpointRequest req, CancellationToken ct)
    {
        IQueryable<T> Find<T>(IQueryable<T> items)
            where T : BasePlexMedia =>
            items.Where(x => x.Id == req.PlexMediaId && x.PlexLibrary != null && x.PlexServer != null);

        var item = req.Type switch
        {
            PlexMediaType.Movie => await Find(_dbContext.PlexMovies)
                .Select(x => new Title(
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexLibrary!.Key,
                    x.PlexApiRatingKey,
                    x.Guid_TMDB
                ))
                .SingleOrDefaultAsync(ct),
            PlexMediaType.TvShow => await Find(_dbContext.PlexTvShows)
                .Select(x => new Title(
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexLibrary!.Key,
                    x.PlexApiRatingKey,
                    x.Guid_TVDB
                ))
                .SingleOrDefaultAsync(ct),
            PlexMediaType.MusicArtist => await Find(_dbContext.PlexMusicArtists)
                .Select(x => new Title(x.PlexServerId, x.PlexLibraryId, x.PlexLibrary!.Key, x.PlexApiRatingKey, null))
                .SingleOrDefaultAsync(ct),
            PlexMediaType.OtherVideos => await Find(_dbContext.PlexOtherVideos)
                .Select(x => new Title(x.PlexServerId, x.PlexLibraryId, x.PlexLibrary!.Key, x.PlexApiRatingKey, null))
                .SingleOrDefaultAsync(ct),
            _ => null,
        };
        if (item is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(req.Type.ToString(), req.PlexMediaId), ct);
            return;
        }

        IEnumerable<ICommand<Result<ManagedTitle>>> lookups = req.Type switch
        {
            PlexMediaType.Movie when item.ProviderId is > 0 => await _dbContext
                .RadarrIntegrations.Where(x => x.ProvisioningState == IntegrationProvisioningState.Configured)
                .OrderBy(x => x.DisplayName)
                .Select(x => new GetRadarrMediaEnrichmentCommand(
                    x.DisplayName,
                    x.BaseUrl,
                    x.RadarrApiKey,
                    item.ProviderId.Value
                ))
                .ToListAsync(ct),
            PlexMediaType.TvShow when item.ProviderId is > 0 => await _dbContext
                .SonarrIntegrations.Where(x => x.ProvisioningState == IntegrationProvisioningState.Configured)
                .OrderBy(x => x.DisplayName)
                .Select(x => new GetSonarrMediaEnrichmentCommand(
                    x.DisplayName,
                    x.BaseUrl,
                    x.SonarrApiKey,
                    item.ProviderId.Value
                ))
                .ToListAsync(ct),
            _ => [],
        };
        var matchesTask = Task.WhenAll(lookups.Select(command => _commandExecutor.Send(command, ct)));
        var result = await _commandExecutor.Send(
            new GetMediaInspectionCommand(item.ServerId, item.LibraryId, item.Section, [item.RatingKey], false),
            ct
        );
        var titles = await matchesTask;
        if (ct.IsCancellationRequested)
            return;
        result.LogIfFailed();
        var details = result.IsSuccess
            ? result.Value.Title!
            : new PlexMediaEnrichmentDTO
            {
                Directors = null,
                Writers = null,
                Cast = null,
                CastPortraits = null,
                Creators = null,
                Members = null,
                OriginalTitle = null,
                EditionTitle = null,
                ImdbRating = null,
                TmdbRating = null,
                Status = null,
                Network = null,
                EndYear = null,
                EpisodeRuntimeMinutes = null,
                Links = [],
            };
        foreach (var match in titles)
        {
            if (match.IsCancelledOrFailed)
            {
                match.LogIfFailed();
                continue;
            }
            var title = match.Value;
            details.Links.Add(title.Link);
            details.Status ??= title.Status;
            details.Network ??= title.Network;
            details.EpisodeRuntimeMinutes ??= title.EpisodeRuntimeMinutes;
            details.EndYear ??= title.EndYear;
        }
        await Send.FluentResult(Result.Ok(details), ct);
    }

    private sealed record Title(int ServerId, int LibraryId, string Section, int RatingKey, int? ProviderId);
}
