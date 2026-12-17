using Flurl;
using OpenPlexApi.Client;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class GetAllMediaByTypeFromPlexApiCommandValidator : Validator<GetAllMediaByTypeFromPlexApiCommand>
{
    public GetAllMediaByTypeFromPlexApiCommandValidator()
    {
        RuleFor(x => x.BatchSize).GreaterThan(0);
        RuleFor(x => x.PlexLibrary).NotNull();
    }
}

public class GetAllMediaByTypeFromPlexApiCommandHandler
    : ICommandHandler<GetAllMediaByTypeFromPlexApiCommand, Result<List<LibraryMediaItemDTO>>>
{
    private readonly ILogger _log;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetAllMediaByTypeFromPlexApiCommandHandler(
        ILogger log,
        ILibrarySyncProgressStore librarySyncProgressStore,
        IPlexApiClientFactory plexApiClientFactory
    )
    {
        _log = log.ForContext<GetAllMediaByTypeFromPlexApiCommandHandler>();
        _librarySyncProgressStore = librarySyncProgressStore;
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<List<LibraryMediaItemDTO>>> ExecuteAsync(
        GetAllMediaByTypeFromPlexApiCommand command,
        CancellationToken ct
    )
    {
        var plexLibrary = command.PlexLibrary;
        var mediaType = command.MediaType;
        var paging = new LibraryPaging(command, _log);
        var clientResult = await _plexApiClientFactory.CreateClientAsync(
            plexLibrary.PlexServerId,
            new PlexApiClientOptions
            {
                Timeout = 30,
                RetryCount = 3,
                OnTimeoutRetry = paging.ReducePageSize,
            },
            cancellationToken: ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult().LogIfFailed();

        using var client = clientResult.Value;
        var mediaList = new List<LibraryMediaItemDTO>();
        var libraryKey = int.Parse(plexLibrary.Key);

        // Get the total size of the library
        var totalResponse = await client
            .Content.ListContentAsync(
                libraryKey,
                xPlexContainerStart: 0,
                xPlexContainerSize: 0,
                type: (MediaType)mediaType.ToPlexMetadataTypeId(),
                sort: "titleSort:asc",
                cancellationToken: ct
            )
            .ToResponse();
        if (totalResponse.IsCancelledOrFailed)
            return totalResponse.ToResult().LogIfFailed();

        if (totalResponse.Value.MediaContainer?.TotalSize is not (>= 0 and var totalSize))
            return Result.Fail<List<LibraryMediaItemDTO>>("Plex returned no valid library media total").LogIfFailed();

        if (totalSize == 0)
        {
            _log.Here()
                .Warning("The library with name: {PlexLibraryName} contains no media to retrieve", plexLibrary.Name);
            await SendProgress(plexLibrary.Id, mediaType, DateTime.UtcNow, 0, 0);
            return Result.Ok(mediaList);
        }

        // Retrieve the media for this library
        var startTime = DateTime.UtcNow; // Start time for estimation
        var ratingKeys = new HashSet<int>();
        var includeStreams =
            mediaType
            is PlexMediaType.Movie
                or PlexMediaType.Episode
                or PlexMediaType.MusicTrack
                or PlexMediaType.OtherVideos;

        while (mediaList.Count < totalSize)
        {
            paging.StartPage(mediaList.Count, totalSize);
            var pageResponse = await client
                .Content.ListContentAsync(
                    libraryKey,
                    xPlexPmsApiVersion: includeStreams ? "1.0" : default(Option<string>),
                    xPlexContainerStart: paging.Offset,
                    xPlexContainerSize: paging.Size,
                    type: (MediaType)mediaType.ToPlexMetadataTypeId(),
                    sort: "titleSort:asc",
                    includeMeta: BoolInt.True,
                    includeGuids: BoolInt.True,
                    includeOptionalElements: includeStreams ? "Stream" : default(Option<string>),
                    cancellationToken: ct
                )
                .ToResponse();
            if (pageResponse.IsCancelledOrFailed)
                return pageResponse.ToResult().LogIfFailed();

            var page = pageResponse.Value.MediaContainer;
            if (page is null || page.TotalSize is < 0)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex returned an invalid library media page")
                    .LogIfFailed();

            if (page.Offset is { } offset && offset != paging.Offset)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex returned a library media page at an unexpected offset")
                    .LogIfFailed();

            var items = (page.Metadata ?? []).Select(static item => item.ToMediaItemDTO()).ToList();

            // A page whose declared window does not match its items cannot be trusted.
            if (page.Size is { } pageSize && pageSize != items.Count)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>(
                        "Plex returned a library media page whose reported size does not match its items"
                    )
                    .LogIfFailed();

            // A shrinking total means the enumeration changed mid-sync; fail closed instead of
            // persisting a partial inventory that would delete items locally.
            if (page.TotalSize is { } updatedTotal && updatedTotal < totalSize)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex shrank the library media total during enumeration")
                    .LogIfFailed();

            if (page.TotalSize is { } grownTotal && grownTotal > totalSize)
                totalSize = grownTotal;

            if (items.Count > paging.Size)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex returned more library media items than requested")
                    .LogIfFailed();

            // Plex may legitimately cap a page below the requested size; advancing by the
            // actual count keeps the loop moving. An empty page before the reported end
            // makes no progress and would loop forever.
            if (items.Count == 0)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex returned an incomplete library media page")
                    .LogIfFailed();

            foreach (var item in items)
            {
                if (!ratingKeys.Add(item.RatingKey))
                    return Result
                        .Fail<List<LibraryMediaItemDTO>>(
                            $"Plex returned overlapping library media pages for library {plexLibrary.Name} with id {plexLibrary.Id} on server with id {plexLibrary.PlexServerId}"
                        )
                        .LogIfFailed();

                mediaList.Add(item);
            }

            await SendProgress(plexLibrary.Id, mediaType, startTime, mediaList.Count, totalSize);

            if (ct.IsCancellationRequested)
            {
                return ResultExtensions.TaskIsCancelled(nameof(GetAllMediaByTypeFromPlexApiCommand)).LogIfFailed();
            }
        }

        _log.Here()
            .Information(
                "Finished getting {MediaCount} media items from library with name {PlexLibraryName}  ",
                mediaList.Count,
                plexLibrary.Name
            );

        return Result.Ok(mediaList);
    }

    private sealed class LibraryPaging
    {
        private readonly GetAllMediaByTypeFromPlexApiCommand _command;
        private readonly ILogger _log;
        private int _batchSize;

        public LibraryPaging(GetAllMediaByTypeFromPlexApiCommand command, ILogger log)
        {
            _command = command;
            _log = log;
            _batchSize = command.BatchSize;
        }

        public int Offset { get; private set; }
        public int Size { get; private set; }

        public void StartPage(int offset, int totalSize)
        {
            Offset = offset;
            Size = Math.Min(_batchSize, totalSize - offset);
        }

        public void ReducePageSize(HttpRequestMessage request)
        {
            // The count request uses size zero. A single item cannot be split further.
            if (Size <= 1)
                return;

            var previousSize = Size;
            Size /= 2;
            _batchSize = Size;
            request.RequestUri = new Url(request.RequestUri!).SetQueryParam("X-Plex-Container-Size", Size).ToUri();
            _log.Here()
                .Warning(
                    "Plex library {PlexLibraryId} timed out fetching {MediaType} at offset {Offset}; reducing page size from {PreviousSize} to {PageSize}",
                    _command.PlexLibrary.Id,
                    _command.MediaType,
                    Offset,
                    previousSize,
                    Size
                );
        }
    }

    private async Task SendProgress(
        int plexLibraryId,
        PlexMediaType plexMediaType,
        DateTime startTime,
        int index,
        int totalSize
    )
    {
        var remainingTime = TimeSpan.Zero;
        if (totalSize > 0 && index > 0)
        {
            // Estimate remaining time
            var elapsedTime = DateTime.UtcNow - startTime;
            var progress = (double)index / totalSize;
            var estimatedTotalTime = elapsedTime.TotalSeconds / progress;
            remainingTime = TimeSpan.FromSeconds(estimatedTotalTime - elapsedTime.TotalSeconds);
        }

        // Report progress
        await _librarySyncProgressStore.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = plexMediaType,
                Received = Math.Clamp(index, 0, totalSize),
                Total = totalSize,
                TimeRemaining = remainingTime,
            }
        );
    }
}
