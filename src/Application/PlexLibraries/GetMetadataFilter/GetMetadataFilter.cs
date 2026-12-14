using FlexQuery.NET.Models;

namespace Reaparr.Application;

public record GetMetadataFilterRequest
{
    public int PlexLibraryId { get; init; }

    /// <summary>
    /// Set to <see langword="true"/> when loading actors separately. Skips the actor ID query
    /// and returns an empty <c>Roles</c> list without affecting the other filter options.
    /// </summary>
    [QueryParam, BindFrom("excludeRoles")]
    [DefaultValue(false)]
    public bool ExcludeRoles { get; init; }

    [QueryParam, BindFrom("mediaType")]
    [DefaultValue(PlexMediaType.None)]
    public PlexMediaType MediaType { get; init; }

    [QueryParam, BindFrom("filterOwnedMedia")]
    [DefaultValue(false)]
    public bool? FilterOwnedMedia { get; init; } = false;

    [QueryParam, BindFrom("filterOfflineMedia")]
    [DefaultValue(false)]
    public bool? FilterOfflineMedia { get; init; } = false;
}

public class GetMetadataFilterRequestValidator : Validator<GetMetadataFilterRequest>
{
    public GetMetadataFilterRequestValidator()
    {
        RuleFor(x => x.MediaType)
            .NotEqual(PlexMediaType.None)
            .When(x => x.PlexLibraryId == 0)
            .WithMessage("MediaType must not be 'None' when PlexLibraryId is 0.");
    }
}

public class GetMetadataFilter : Endpoint<GetMetadataFilterRequest, ResultDTO<PlexMediaFilterMetadataDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    public GetMetadataFilter(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<GetMetadataFilter>();
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexLibraryController + "/{PlexLibraryId}/metadata-filter");
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexMediaFilterMetadataDTO>))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetMetadataFilterRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);

        if (req.PlexLibraryId > 0)
        {
            var plexLibrary = await _dbContext.PlexLibraries.IgnoreQueryFilters().GetAsync(req.PlexLibraryId, ct);
            if (plexLibrary is null)
            {
                await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexLibrary), req.PlexLibraryId), ct);
                return;
            }

            // A disabled library has no browsable media. Return an empty filter
            // response so the frontend can show the disabled-library alert instead
            // of treating this as a server error.
            if (!plexLibrary.IsEnabled)
            {
                await Send.FluentResult(
                    Result.Ok(
                        new PlexMediaFilterMetadataDTO
                        {
                            Roles = [],
                            Countries = [],
                            Genres = [],
                            Qualities = [],
                            AudioLanguages = [],
                            SubtitleLanguages = [],
                        }
                    ),
                    ct
                );
                return;
            }

            var roles = req.ExcludeRoles
                ? []
                : await _dbContext
                    .PlexLibraryActors.Where(x => x.PlexLibraryId == req.PlexLibraryId)
                    .Select(x => x.PlexActorId)
                    .Distinct()
                    .ToListAsync(ct);

            var countries = await _dbContext
                .PlexLibraryCountries.Where(x => x.PlexLibraryId == req.PlexLibraryId)
                .Select(x => x.PlexCountryId)
                .Distinct()
                .ToListAsync(ct);

            var isAudioLibrary = plexLibrary.Type.IsMusicType();
            var genres = isAudioLibrary
                ? await _dbContext
                    .PlexLibraryGenresAudio.Where(x => x.PlexLibraryId == req.PlexLibraryId)
                    .Select(x => x.PlexGenreId)
                    .Distinct()
                    .ToListAsync(ct)
                : await _dbContext
                    .PlexLibraryGenresVideo.Where(x => x.PlexLibraryId == req.PlexLibraryId)
                    .Select(x => x.PlexGenreId)
                    .Distinct()
                    .ToListAsync(ct);

            var qualities = await GetQualitiesForMediaType(req.MediaType, [req.PlexLibraryId], ct);
            var languages = await GetLanguagesForMediaType(plexLibrary.Type, [req.PlexLibraryId], ct);

            await Send.FluentResult(
                Result.Ok(
                    new PlexMediaFilterMetadataDTO
                    {
                        Roles = roles,
                        Countries = countries,
                        Genres = genres,
                        Qualities = qualities,
                        AudioLanguages = languages.AudioLanguages,
                        SubtitleLanguages = languages.SubtitleLanguages,
                    }
                ),
                ct
            );
        }
        else
        {
            var allowedLibraryIds = await _dbContext.ResolveAllowedLibraryIdsAsync(
                new MediaQueryFilter
                {
                    MediaType = req.MediaType,
                    PlexLibraryId = 0,
                    FilterOwnedMedia = req.FilterOwnedMedia ?? false,
                    FilterOfflineMedia = req.FilterOfflineMedia ?? false,
                    Parameters = new FlexQueryParameters(),
                },
                ct
            );
            var roles = req.ExcludeRoles
                ? []
                : await _dbContext
                    .PlexLibraries.Where(pl => allowedLibraryIds.Contains(pl.Id))
                    .SelectMany(pl => pl.Actors)
                    .Select(a => a.Id)
                    .Distinct()
                    .ToListAsync(ct);

            var countries = await _dbContext
                .PlexLibraries.Where(pl => allowedLibraryIds.Contains(pl.Id))
                .SelectMany(pl => pl.Countries)
                .Select(c => c.Id)
                .Distinct()
                .ToListAsync(ct);

            var genres = await GetGenreIdsForLibrariesAsync(req.MediaType, allowedLibraryIds, ct);

            var qualities = await GetQualitiesForMediaType(req.MediaType, allowedLibraryIds, ct);
            var languages = await GetLanguagesForMediaType(req.MediaType, allowedLibraryIds, ct);

            await Send.FluentResult(
                Result.Ok(
                    new PlexMediaFilterMetadataDTO
                    {
                        Roles = roles,
                        Countries = countries,
                        Genres = genres,
                        Qualities = qualities,
                        AudioLanguages = languages.AudioLanguages,
                        SubtitleLanguages = languages.SubtitleLanguages,
                    }
                ),
                ct
            );
        }
    }

    private Task<List<int>> GetGenreIdsForLibrariesAsync(
        PlexMediaType mediaType,
        IReadOnlyCollection<int> libraryIds,
        CancellationToken ct
    ) =>
        mediaType.IsMusicType()
            ? _dbContext
                .PlexLibraries.Where(pl => libraryIds.Contains(pl.Id))
                .SelectMany(pl => pl.GenresAudio)
                .Select(g => g.Id)
                .Distinct()
                .ToListAsync(ct)
            : _dbContext
                .PlexLibraries.Where(pl => libraryIds.Contains(pl.Id))
                .SelectMany(pl => pl.GenresVideo)
                .Select(g => g.Id)
                .Distinct()
                .ToListAsync(ct);

    private sealed record StreamLanguageOptions(List<string> AudioLanguages, List<string> SubtitleLanguages);

    private Task<StreamLanguageOptions> GetLanguagesForMediaType(
        PlexMediaType mediaType,
        IReadOnlyCollection<int> libraryIds,
        CancellationToken ct
    )
    {
        if (libraryIds.Count == 0)
            return Task.FromResult(new StreamLanguageOptions([], []));

        var singleLibraryScope = libraryIds.Count == 1;
        if (mediaType == PlexMediaType.Movie)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexMovieDataStreams.Where(x => libraryIds.Contains(x.PlexMovieMediaData!.PlexLibraryId)),
                singleLibraryScope,
                ct
            );

        if (mediaType == PlexMediaType.TvShow)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexTvShowEpisodeDataStreams.Where(x =>
                    libraryIds.Contains(x.PlexTvShowEpisodeMediaData!.PlexLibraryId)
                ),
                singleLibraryScope,
                ct
            );

        if (mediaType == PlexMediaType.OtherVideos)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexOtherVideoDataStreams.Where(x =>
                    libraryIds.Contains(x.PlexOtherVideoMediaData!.PlexLibraryId)
                ),
                singleLibraryScope,
                ct
            );

        return Task.FromResult(new StreamLanguageOptions([], []));
    }

    private async Task<StreamLanguageOptions> GetLanguagesForStreamsAsync<TStream>(
        IQueryable<TStream> streams,
        bool singleLibraryScope,
        CancellationToken ct
    )
        where TStream : BasePlexMediaDataStream
    {
        var undetermined = StreamLanguageCode.Undetermined.ToCode();
        var audio = new SortedSet<string>(StringComparer.Ordinal);
        var subtitle = new SortedSet<string>(StringComparer.Ordinal);

        if (singleLibraryScope)
        {
            // Scope from the single library's media data so absent global languages do not scan other libraries.
            var rows = await streams
                .Where(stream => stream.StreamType == StreamType.Audio || stream.StreamType == StreamType.Subtitle)
                .Select(stream => new
                {
                    stream.StreamType,
                    Code = stream.Language.LanguageCode == "" || stream.Language.LanguageCode == undetermined
                        ? stream.Language.LanguageTag
                        : stream.Language.LanguageCode,
                })
                .Where(row => row.Code != "" && row.Code != undetermined)
                .Distinct()
                .ToListAsync(ct);

            foreach (var row in rows)
            {
                var canonical = StreamLanguageMapper.CanonicalizeIdentifier(row.Code);
                if (row.StreamType == StreamType.Audio)
                    audio.Add(canonical);
                else
                    subtitle.Add(canonical);
            }

            return new StreamLanguageOptions(audio.ToList(), subtitle.ToList());
        }

        // Probe the (LanguageId, StreamType, MediaDataId) index once per known language for both stream kinds.
        var matches = await _dbContext
            .StreamLanguages.Select(language => new
            {
                language.Id,
                Code = language.LanguageCode == "" || language.LanguageCode == undetermined
                    ? language.LanguageTag
                    : language.LanguageCode,
            })
            .Where(language => language.Code != "" && language.Code != undetermined)
            .Select(language => new
            {
                language.Code,
                HasAudio = streams.Any(stream =>
                    stream.LanguageId == language.Id && stream.StreamType == StreamType.Audio
                ),
                HasSubtitle = streams.Any(stream =>
                    stream.LanguageId == language.Id && stream.StreamType == StreamType.Subtitle
                ),
            })
            .Where(row => row.HasAudio || row.HasSubtitle)
            .ToListAsync(ct);

        foreach (var row in matches)
        {
            var canonical = StreamLanguageMapper.CanonicalizeIdentifier(row.Code);
            if (row.HasAudio)
                audio.Add(canonical);
            if (row.HasSubtitle)
                subtitle.Add(canonical);
        }

        return new StreamLanguageOptions(audio.ToList(), subtitle.ToList());
    }

    private async Task<List<int>> GetQualitiesForMediaType(
        PlexMediaType mediaType,
        IReadOnlyCollection<int> libraryIds,
        CancellationToken ct
    )
    {
        if (mediaType == PlexMediaType.Movie)
        {
            var qualities = await _dbContext
                .PlexMovieData.Where(x => libraryIds.Contains(x.PlexLibraryId))
                .GroupBy(x => x.VideoQuality)
                .Select(g => g.Key)
                .ToListAsync(ct);

            return qualities.Select(x => x.ToId()).ToList();
        }

        if (mediaType == PlexMediaType.TvShow)
        {
            var qualities = await _dbContext
                .PlexTvShowMediaQualities.Where(x => libraryIds.Contains(x.PlexLibraryId))
                .GroupBy(x => x.VideoQuality)
                .Select(g => g.Key)
                .ToListAsync(ct);

            return qualities.Select(x => x.ToId()).ToList();
        }

        if (mediaType == PlexMediaType.OtherVideos)
        {
            var qualities = await _dbContext
                .PlexOtherVideoData.Where(x => libraryIds.Contains(x.PlexLibraryId))
                .GroupBy(x => x.VideoQuality)
                .Select(g => g.Key)
                .ToListAsync(ct);

            return qualities.Select(x => x.ToId()).ToList();
        }

        return [];
    }
}
