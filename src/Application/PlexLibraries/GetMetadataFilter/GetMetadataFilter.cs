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
            var plexLibrary = await _dbContext
                .PlexLibraries.IgnoreIsEnabledFilter()
                .Where(x => x.Id == req.PlexLibraryId)
                .Select(x => new { x.Type, IsEnabled = x.IsEnabled && x.PlexServer!.IsEnabled })
                .SingleOrDefaultAsync(CancellationToken.None);
            if (plexLibrary is null)
            {
                await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexLibrary), req.PlexLibraryId), ct);
                return;
            }

            // Disabled libraries and servers have no browsable media.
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
                            LyricsLanguages = [],
                            LanguageEquivalents = [],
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

            var qualities = await GetQualitiesForMediaType(plexLibrary.Type, [req.PlexLibraryId], ct);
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
                        LyricsLanguages = languages.LyricsLanguages,
                        LanguageEquivalents = GetLanguageEquivalents(languages),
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
                        LyricsLanguages = languages.LyricsLanguages,
                        LanguageEquivalents = GetLanguageEquivalents(languages),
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

    private sealed record StreamLanguageOptions(
        List<string> AudioLanguages,
        List<string> SubtitleLanguages,
        List<string> LyricsLanguages
    );

    private static Dictionary<string, List<string>> GetLanguageEquivalents(StreamLanguageOptions languages) =>
        languages
            .AudioLanguages.Concat(languages.SubtitleLanguages)
            .Concat(languages.LyricsLanguages)
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(
                identifier => identifier,
                identifier => StreamLanguageMapper.GetEquivalentIdentifiers(identifier).ToList(),
                StringComparer.Ordinal
            );

    private Task<StreamLanguageOptions> GetLanguagesForMediaType(
        PlexMediaType mediaType,
        IReadOnlyCollection<int> libraryIds,
        CancellationToken ct
    )
    {
        if (libraryIds.Count == 0)
            return Task.FromResult(new StreamLanguageOptions([], [], []));

        var singleLibraryScope = libraryIds.Count == 1;
        if (mediaType == PlexMediaType.MusicArtist)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexMusicTrackDataStreams.Where(x =>
                    libraryIds.Contains(x.PlexMusicTrackMediaData!.PlexLibraryId)
                ),
                singleLibraryScope,
                StreamType.Lyrics,
                ct
            );

        if (mediaType == PlexMediaType.Movie)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexMovieDataStreams.Where(x => libraryIds.Contains(x.PlexMovieMediaData!.PlexLibraryId)),
                singleLibraryScope,
                StreamType.Subtitle,
                ct
            );

        if (mediaType == PlexMediaType.TvShow)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexTvShowEpisodeDataStreams.Where(x =>
                    libraryIds.Contains(x.PlexTvShowEpisodeMediaData!.PlexLibraryId)
                ),
                singleLibraryScope,
                StreamType.Subtitle,
                ct
            );

        if (mediaType == PlexMediaType.OtherVideos)
            return GetLanguagesForStreamsAsync(
                _dbContext.PlexOtherVideoDataStreams.Where(x =>
                    libraryIds.Contains(x.PlexOtherVideoMediaData!.PlexLibraryId)
                ),
                singleLibraryScope,
                StreamType.Subtitle,
                ct
            );

        return Task.FromResult(new StreamLanguageOptions([], [], []));
    }

    private async Task<StreamLanguageOptions> GetLanguagesForStreamsAsync<TStream>(
        IQueryable<TStream> streams,
        bool singleLibraryScope,
        StreamType textType,
        CancellationToken ct
    )
        where TStream : BasePlexMediaDataStream
    {
        var undetermined = StreamLanguageCode.Undetermined.ToCode();
        var audio = new SortedSet<string>(StringComparer.Ordinal);
        var text = new SortedSet<string>(StringComparer.Ordinal);

        var regionalIdentifiers = StreamLanguageMapper.GetRegionalIdentifiers();
        void AddLanguage(string code, string tag, StreamType type)
        {
            var identifier =
                regionalIdentifiers.Contains(tag, StringComparer.OrdinalIgnoreCase) ? tag
                : code == "" || code == undetermined ? tag
                : code;
            if (identifier == "" || identifier == undetermined)
            {
                if (type == StreamType.Lyrics)
                    text.Add(undetermined);
                return;
            }

            var target = type == StreamType.Audio ? audio : text;
            target.Add(StreamLanguageMapper.CanonicalizeIdentifier(identifier));
        }

        StreamLanguageOptions BuildLanguageOptions() =>
            textType == StreamType.Lyrics
                ? new StreamLanguageOptions(audio.ToList(), [], text.ToList())
                : new StreamLanguageOptions(audio.ToList(), text.ToList(), []);

        if (singleLibraryScope)
        {
            // Scope from the single library's media data so absent global languages do not scan other libraries.
            var rows = await streams
                .Where(stream => stream.StreamType == StreamType.Audio || stream.StreamType == textType)
                .Select(stream => new
                {
                    stream.StreamType,
                    stream.Language.LanguageCode,
                    stream.Language.LanguageTag,
                })
                .Distinct()
                .ToListAsync(ct);
            foreach (var row in rows)
                AddLanguage(row.LanguageCode, row.LanguageTag, row.StreamType);

            return BuildLanguageOptions();
        }

        // Probe the (LanguageId, StreamType, MediaDataId) index once per known language for both stream kinds.
        var matches = await _dbContext
            .StreamLanguages.Select(language => new
            {
                language.Id,
                language.LanguageCode,
                language.LanguageTag,
                HasAudio = streams.Any(stream =>
                    stream.LanguageId == language.Id && stream.StreamType == StreamType.Audio
                ),
                HasText = streams.Any(stream => stream.LanguageId == language.Id && stream.StreamType == textType),
            })
            .Where(row => row.HasAudio || row.HasText)
            .ToListAsync(ct);

        foreach (var row in matches)
        {
            if (row.HasAudio)
                AddLanguage(row.LanguageCode, row.LanguageTag, StreamType.Audio);
            if (row.HasText)
                AddLanguage(row.LanguageCode, row.LanguageTag, textType);
        }

        return BuildLanguageOptions();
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
                .PlexMovieData.Where(x => libraryIds.Contains(x.PlexLibraryId) && x.VideoQuality > VideoQuality.Unknown)
                .GroupBy(x => x.VideoQuality)
                .Select(g => g.Key)
                .ToListAsync(ct);

            return qualities.Select(x => x.ToId()).ToList();
        }

        if (mediaType == PlexMediaType.TvShow)
        {
            var qualities = await _dbContext
                .PlexTvShowMediaQualities.Where(x =>
                    libraryIds.Contains(x.PlexLibraryId) && x.VideoQuality > VideoQuality.Unknown
                )
                .GroupBy(x => x.VideoQuality)
                .Select(g => g.Key)
                .ToListAsync(ct);

            return qualities.Select(x => x.ToId()).ToList();
        }

        if (mediaType == PlexMediaType.OtherVideos)
        {
            var qualities = await _dbContext
                .PlexOtherVideoData.Where(x =>
                    libraryIds.Contains(x.PlexLibraryId) && x.VideoQuality > VideoQuality.Unknown
                )
                .GroupBy(x => x.VideoQuality)
                .Select(g => g.Key)
                .ToListAsync(ct);

            return qualities.Select(x => x.ToId()).ToList();
        }

        return [];
    }
}
