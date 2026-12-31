using FlexQuery.NET.Models;

namespace Reaparr.Application;

public record GetAllMediaByTypeRequest
{
    [QueryParam, BindFrom("mediaType")]
    public required PlexMediaType MediaType { get; init; }

    /// <summary>
    /// Is > 0 when a specific <see cref="PlexLibrary" /> is requested, and 0 when all are requested.
    /// </summary>
    [QueryParam, BindFrom("plexLibraryId")]
    public int? PlexLibraryId { get; init; }

    /// <summary>The page number (1-indexed).</summary>
    [QueryParam, BindFrom("page")]
    public int? Page { get; init; }

    /// <summary>The number of items per page.</summary>
    [QueryParam, BindFrom("size")]
    public int? PageSize { get; init; }

    [QueryParam, BindFrom("q")]
    public string? Search { get; init; }

    [QueryParam, BindFrom("countryId")]
    public int? CountryId { get; init; }

    [QueryParam, BindFrom("genreId")]
    public int? GenreId { get; init; }

    [QueryParam, BindFrom("roleId")]
    public int? RoleId { get; init; }

    [QueryParam, BindFrom("qualityId")]
    public int? QualityId { get; init; }

    [QueryParam, BindFrom("audioLanguage")]
    public string? AudioLanguage { get; init; }

    [QueryParam, BindFrom("subtitleLanguage")]
    public string? SubtitleLanguage { get; init; }

    [QueryParam, BindFrom("lyricsLanguage")]
    public string? LyricsLanguage { get; init; }

    [QueryParam, BindFrom("comparisonState")]
    public PlexMediaComparisonState? ComparisonState { get; init; }

    /// <summary>The sorting expression (e.g., "title:asc").</summary>
    [QueryParam, BindFrom("sort")]
    public string? Sort { get; init; }

    [QueryParam, BindFrom("filterOfflineMedia")]
    [DefaultValue(false)]
    public bool FilterOfflineMedia { get; init; }

    [QueryParam, BindFrom("filterOwnedMedia")]
    [DefaultValue(false)]
    public bool FilterOwnedMedia { get; init; }
}

public class GetAllMediaByTypeRequestValidator : Validator<GetAllMediaByTypeRequest>
{
    public GetAllMediaByTypeRequestValidator()
    {
        RuleFor(x => x.MediaType)
            .Must(type =>
                type
                    is PlexMediaType.TvShow
                        or PlexMediaType.Movie
                        or PlexMediaType.MusicArtist
                        or PlexMediaType.PhotoAlbum
                        or PlexMediaType.OtherVideos
            )
            .WithMessage(x => $"Media type {x.MediaType} is not allowed.");
        RuleFor(x => x.PlexLibraryId).GreaterThanOrEqualTo(0).When(x => x.PlexLibraryId.HasValue);
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).When(x => x.Page.HasValue);
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).When(x => x.PageSize.HasValue);
        RuleFor(x => x.Page)
            .Must(
                (request, page) =>
                    MediaOverviewSnapshotQueryExtensions.IsPageOffsetRepresentable(page, request.PageSize)
            )
            .WithMessage("The requested page offset is too large.");
        RuleFor(x => x.CountryId).GreaterThan(0).When(x => x.CountryId.HasValue);
        RuleFor(x => x.GenreId).GreaterThan(0).When(x => x.GenreId.HasValue);
        RuleFor(x => x.RoleId).GreaterThan(0).When(x => x.RoleId.HasValue);
        RuleFor(x => x.QualityId).GreaterThan(0).When(x => x.QualityId.HasValue);
        RuleFor(x => x.CountryId).Null().When(x => x.MediaType == PlexMediaType.PhotoAlbum);
        RuleFor(x => x.RoleId).Null().When(x => x.MediaType == PlexMediaType.PhotoAlbum);
        RuleFor(x => x.GenreId).Null().When(x => x.MediaType == PlexMediaType.PhotoAlbum);
        RuleFor(x => x.QualityId)
            .Null()
            .When(x => x.MediaType is PlexMediaType.PhotoAlbum or PlexMediaType.MusicArtist);
        RuleFor(x => x.AudioLanguage)
            .Must(
                (request, language) =>
                    IsSupportedStreamLanguage(language, request.MediaType != PlexMediaType.PhotoAlbum)
            );
        RuleFor(x => x.SubtitleLanguage)
            .Must(
                (request, language) =>
                    IsSupportedStreamLanguage(
                        language,
                        request.MediaType is PlexMediaType.Movie or PlexMediaType.TvShow or PlexMediaType.OtherVideos
                    )
            );
        RuleFor(x => x.LyricsLanguage)
            .Must(
                (request, language) =>
                    language is null
                    || (request.MediaType == PlexMediaType.MusicArtist && !string.IsNullOrWhiteSpace(language))
            );
        RuleFor(x => x.ComparisonState).IsInEnum().When(x => x.ComparisonState.HasValue);
        RuleFor(x => x.ComparisonState).Null().When(x => !x.MediaType.SupportsComparison());
        RuleFor(x => x.ComparisonState)
            .Must(x =>
                x
                    is null
                        or PlexMediaComparisonState.NotCompared
                        or PlexMediaComparisonState.Pending
                        or PlexMediaComparisonState.Owned
                        or PlexMediaComparisonState.Missing
                        or PlexMediaComparisonState.Partial
            )
            .When(x => x.MediaType == PlexMediaType.MusicArtist);
        RuleFor(x => x.Sort)
            .Must((request, sort) => sort.IsSupportedSort(request.MediaType))
            .WithMessage("Sort fields must be supported media sort types.");
    }

    private static bool IsSupportedStreamLanguage(string? language, bool supported) =>
        language is null
        || (
            supported
            && !string.IsNullOrWhiteSpace(language)
            && !string.Equals(
                language.Trim(),
                StreamLanguageCode.Undetermined.ToCode(),
                StringComparison.OrdinalIgnoreCase
            )
        );
}

public class GetAllMediaByTypeEndpoint : Endpoint<GetAllMediaByTypeRequest, PlexMediaStatisticsDTO>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public GetAllMediaByTypeEndpoint(ILogger log, ICommandExecutor commandExecutor, ITelemetry telemetry)
    {
        _log = log.ForContext<GetAllMediaByTypeEndpoint>();
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexMediaController);

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexMediaStatisticsDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetAllMediaByTypeRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var searchTerms = GetSearchTerms(req.Search);
        var filter = BuildFilter(req);
        var result = await _commandExecutor.Send(
            new GetMediaOverviewCommand(
                new MediaQueryFilter
                {
                    SearchTerms = searchTerms,
                    MediaType = req.MediaType,
                    PlexLibraryId = req.PlexLibraryId ?? 0,
                    FilterOfflineMedia = req.FilterOfflineMedia,
                    FilterOwnedMedia = req.FilterOwnedMedia,
                    ComparisonState = req.ComparisonState,
                    AudioLanguage = req.AudioLanguage is not null
                        ? StreamLanguageMapper.CanonicalizeIdentifier(req.AudioLanguage)
                        : null,
                    SubtitleLanguage = req.SubtitleLanguage is not null
                        ? StreamLanguageMapper.CanonicalizeIdentifier(req.SubtitleLanguage)
                        : null,
                    LyricsLanguage = req.LyricsLanguage is not null
                        ? StreamLanguageMapper.CanonicalizeIdentifier(req.LyricsLanguage)
                        : null,
                    StreamQuality =
                        req.QualityId is > 0 && (req.AudioLanguage != null || req.SubtitleLanguage != null)
                            ? req.QualityId.Value.ToVideoQuality()
                            : null,
                    Parameters = new FlexQueryParameters
                    {
                        Filter = filter,
                        Sort = req.Sort,
                        Page = req.Page,
                        PageSize = req.PageSize,
                    },
                }
            ),
            ct
        );

        result.LogIfFailed();

        var statisticsResult = result.IsSuccess
            ? Result.Ok(ToStatisticsDTO(result.Value))
            : result.ToResult<PlexMediaStatisticsDTO>();
        _telemetry.MediaQueryFinished(ToTelemetryDTO(req), statisticsResult);

        await Send.FluentResult(statisticsResult, ct);
    }

    private static MediaQueryTelemetryDTO ToTelemetryDTO(GetAllMediaByTypeRequest request) =>
        new()
        {
            HasQuery =
                request
                    .Search?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Any(term => term.Length >= 2) == true,
            MediaType = request.MediaType,
            Page = request.Page,
            PageSize = request.PageSize,
            PlexLibraryId = request.PlexLibraryId,
            Sort = request.Sort,
        };

    private static string[] GetSearchTerms(string? search) =>
        string.IsNullOrWhiteSpace(search)
            ? []
            : search
                .ToSearchTitle()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct()
                .ToArray();

    private static string BuildFilter(GetAllMediaByTypeRequest req)
    {
        var filters = new List<string>();

        if (req.CountryId is > 0)
            filters.Add($"Countries:any:Id:eq:{req.CountryId}");

        if (req.RoleId is > 0)
            filters.Add($"Actors:any:Id:eq:{req.RoleId}");

        if (req.GenreId is > 0)
            filters.Add($"Genres:any:Id:eq:{req.GenreId}");

        if (req is { QualityId: > 0, AudioLanguage: null, SubtitleLanguage: null })
        {
            var collection =
                req.MediaType == PlexMediaType.TvShow ? nameof(PlexTvShow.Qualities) : nameof(PlexMovie.MediaDataList);
            filters.Add(
                $"{collection}:any:{nameof(BasePlexMediaQuality.VideoQuality)}:eq:{req.QualityId.Value.ToVideoQuality()}"
            );
        }

        return filters.Count == 0 ? string.Empty : string.Join('&', filters);
    }

    public static PlexMediaStatisticsDTO ToStatisticsDTO(PagedMediaQueryResult source) =>
        new()
        {
            QueryHash = source.QueryHash,
            Page = source.Page,
            PageSize = source.PageSize,
            MovieCount = source.MovieCount,
            TvShowCount = source.TvShowCount,
            SeasonCount = source.SeasonCount,
            EpisodeCount = source.EpisodeCount,
            TotalMovieCount = source.TotalMovieCount,
            TotalTvShowCount = source.TotalTvShowCount,
            TotalSeasonCount = source.TotalSeasonCount,
            TotalEpisodeCount = source.TotalEpisodeCount,
            MediaSize = source.MediaSize,
            TotalMediaSize = source.TotalMediaSize,
            MediaCount = source.MediaCount,
            MediaList = source.Items,
            NavigationIndexes = source.NavigationIndexes,
            Roles = source.Roles,
            Countries = source.Countries,
            Genres = source.Genres,
            Qualities = source.Qualities,
            TotalCount = source.TotalCount,
        };
}
