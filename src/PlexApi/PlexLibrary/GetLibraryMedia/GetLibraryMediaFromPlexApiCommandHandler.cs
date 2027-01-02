namespace Reaparr.PlexApi;

public class GetLibraryMediaFromPlexApiCommandValidator : Validator<GetLibraryMediaFromPlexApiCommand>
{
    public GetLibraryMediaFromPlexApiCommandValidator()
    {
        RuleFor(x => x.PlexLibrary).NotNull();
    }
}

/// <summary>
/// Maps Plex metadata to library roots or to the requested descendants of an existing library.
/// </summary>
public partial class GetLibraryMediaFromPlexApiCommandHandler
    : ICommandHandler<GetLibraryMediaFromPlexApiCommand, Result<LibraryMetadata>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly IPlexApiClientFactory _plexApiClientFactory;
    private readonly IReaparrDbContext _dbContext;

    public GetLibraryMediaFromPlexApiCommandHandler(
        ILogger log,
        ICommandExecutor commandExecutor,
        ILibrarySyncProgressStore librarySyncProgressStore,
        IPlexApiClientFactory plexApiClientFactory,
        IReaparrDbContext dbContext
    )
    {
        _log = log.ForContext<GetLibraryMediaFromPlexApiCommandHandler>();
        _commandExecutor = commandExecutor;
        _librarySyncProgressStore = librarySyncProgressStore;
        _plexApiClientFactory = plexApiClientFactory;
        _dbContext = dbContext;
    }

    public async Task<Result<LibraryMetadata>> ExecuteAsync(
        GetLibraryMediaFromPlexApiCommand command,
        CancellationToken ct
    )
    {
        var original = command.PlexLibrary;
        if (command.MediaType is { } mediaType)
            return await RetrieveMediaAsync(original, mediaType, ct);

        var preflight = await PrepareLibraryAsync(original, ct);

        // The progress store must be initialized before it can publish a terminal error.
        var totals = preflight.IsSuccess ? preflight.Value.Totals : null;
        await _librarySyncProgressStore.StartAsync(original.Id, original.Type, totals);

        var result = preflight.IsCancelledOrFailed
            ? preflight.ToResult<LibraryMetadata>()
            : await RetrieveLibraryRootsAsync(preflight.Value.Library, ct);
        if (result.IsCancelledOrFailed)
            await _librarySyncProgressStore.UpdateErrorAsync(original.Id, result.ToResult());

        return result;
    }

    private async Task<
        Result<(PlexLibrary Library, IReadOnlyDictionary<PlexMediaType, int> Totals)>
    > PrepareLibraryAsync(PlexLibrary original, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

        // Retrieve an updated version of the PlexLibrary
        var sectionsResult = await _commandExecutor.Send(
            new GetLibrarySectionsCommand(original.PlexServerId) { PlexLibraryId = original.Id },
            ct
        );
        if (sectionsResult.IsCancelledOrFailed)
            return sectionsResult.ToResult();

        var library = sectionsResult.Value.Find(x => x.Key == original.Key);
        if (library is null)
        {
            return ResultExtensions
                .Create404NotFoundResult(
                    $"Plex library {original.Name} with id {original.Id} and section key {original.Key} could not be found on server with id {original.PlexServerId}"
                )
                .LogIfFailed();
        }

        library.Id = original.Id;
        library.PlexServerId = original.PlexServerId;
        library.DefaultDestinationId = library.Type.ToDefaultDestinationFolderId();
        var totals = await _commandExecutor.Send(new GetLibraryMediaTotalsCommand(library), ct);
        totals.LogIfFailed();
        if (totals.IsCancelled)
            return totals.ToResult();

        // Missing estimates do not invalidate the inventory that Plex returns next.
        var estimates = totals.IsSuccess ? totals.Value : new Dictionary<PlexMediaType, int>();
        return Result.Ok((library, estimates));
    }

    private async Task<Result<LibraryMetadata>> RetrieveLibraryRootsAsync(PlexLibrary library, CancellationToken ct)
    {
        if (library.Type != PlexMediaType.PhotoAlbum)
            return await RetrieveMediaAsync(library, library.Type, ct);

        var result = await Result.Try(() => PopulatePhotoLibraryAsync(library, ct));
        return result.LogIfFailed();
    }

    private async Task<Result<LibraryMetadata>> RetrieveMediaAsync(
        PlexLibrary library,
        PlexMediaType mediaType,
        CancellationToken ct
    )
    {
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

        var mediaResult = await _commandExecutor.Send(new GetAllMediaByTypeFromPlexApiCommand(library, mediaType), ct);
        if (mediaResult.IsCancelledOrFailed)
            return mediaResult.ToResult<LibraryMetadata>();
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

        Dictionary<(int Track, long Media, long Part), PlexMusicTrackMediaData>? cachedAudio = null;
        if (mediaType == PlexMediaType.MusicTrack)
        {
            var repair = await Result.Try(() => RepairMusicStreamsAsync(library, mediaResult.Value, ct));
            if (repair.IsCancelledOrFailed)
                return repair.LogIfFailed().ToResult<LibraryMetadata>();
            if (ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();
            cachedAudio = repair.Value;
        }

        return Result
            .Try(Result<LibraryMetadata> () =>
            {
                var media = OrderMedia(mediaResult.Value, mediaType);
                mediaResult.Value.Clear();
                var isMusic = mediaType.IsMusicType();
                var metadata = new LibraryMetadata(library)
                {
                    Countries = media.SelectMany(x => x.Country).ToPlexCountry(),
                    GenresVideo = isMusic ? [] : media.SelectMany(x => x.Genre).ToPlexGenreVideo(),
                    GenresAudio = isMusic ? media.SelectMany(x => x.Genre).ToPlexGenreAudio() : [],
                    Actors = media.SelectMany(x => x.Role).ToPlexActor(),
                    PhotoClipCount =
                        mediaType == PlexMediaType.PhotoImage
                            ? media.Count(x => x.Type is PlexMediaType.OtherVideos or PlexMediaType.Movie)
                            : 0,
                };
                if (ct.IsCancellationRequested)
                    return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

                switch (mediaType)
                {
                    case PlexMediaType.Movie:
                        media.ConsumeInto(library.Movies, static x => x.ToPlexMovie());
                        break;
                    case PlexMediaType.TvShow:
                        media.ConsumeInto(library.TvShows, static x => x.ToPlexTvShow());
                        break;
                    case PlexMediaType.MusicArtist:
                        media.ConsumeInto(library.Music, static x => x.ToPlexMusicArtist());
                        break;
                    case PlexMediaType.MusicAlbum:
                        media.ConsumeInto(library.Albums, static x => x.ToPlexMusicAlbum());
                        break;
                    case PlexMediaType.MusicTrack:
                        media.ConsumeInto(library.Tracks, x => x.ToPlexMusicTrack(cachedAudio));
                        break;
                    case PlexMediaType.PhotoAlbum:
                        media.ConsumeInto(library.PhotoAlbums, static x => x.ToPlexPhotoAlbum());
                        break;
                    case PlexMediaType.PhotoImage:
                        media.ConsumeInto(library.PhotoMediaData, static x => x.ToPlexPhotoMediaData());
                        break;
                    case PlexMediaType.OtherVideos:
                        media.ConsumeInto(library.OtherVideos, static x => x.ToPlexOtherVideo());
                        break;
                    default:
                        return Result.Fail("Type {PlexMediaType} is not supported for library retrieval", mediaType);
                }

                return Result.Ok(metadata);
            })
            .LogIfFailed();
    }

    private static List<LibraryMediaItemDTO> OrderMedia(List<LibraryMediaItemDTO> inventory, PlexMediaType mediaType)
    {
        var media = inventory.OrderByNatural(x => x.SortTitle).ToList();
        if (mediaType is PlexMediaType.PhotoAlbum or PlexMediaType.PhotoImage)
            return media;

        if (mediaType is PlexMediaType.MusicAlbum or PlexMediaType.MusicTrack)
        {
            var siblingCounts = new Dictionary<int, int>();
            foreach (var item in media)
            {
                var parentKey = item.GetParentKey();
                siblingCounts.TryGetValue(parentKey, out var index);
                item.SortIndex = index + 1;
                siblingCounts[parentKey] = item.SortIndex;
            }
        }
        else
        {
            for (var index = 0; index < media.Count; index++)
                media[index].SortIndex = index + 1;
        }

        return media;
    }
}
