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
                PlexLibraryId = plexLibrary.Id,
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

        var includeStreams =
            mediaType
            is PlexMediaType.Movie
                or PlexMediaType.Episode
                or PlexMediaType.MusicTrack
                or PlexMediaType.OtherVideos;

        // Refresh the preflight estimate without asking Plex to expand metadata for a zero-row response.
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
        {
            if (totalResponse.Has408RequestTimeout() || totalResponse.Has504GatewayTimeoutError())
                _log.Here()
                    .Warning(
                        "Plex library {PlexLibraryId} timed out counting {MediaType} before paging",
                        plexLibrary.Id,
                        mediaType
                    );
            return totalResponse.ToResult().LogIfFailed();
        }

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
        var initialCapacity = Math.Min(totalSize, 200_000);
        mediaList.EnsureCapacity(initialCapacity);
        var startTime = DateTime.UtcNow; // Start time for estimation
        var ratingKeys = new HashSet<int>(initialCapacity);

        // Plex offsets count returned rows, including duplicates when the library changes.
        var nextOffset = 0;
        while (nextOffset < totalSize)
        {
            paging.StartPage(nextOffset, totalSize);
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
            if (pageResponse.IsCancelled || ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetAllMediaByTypeFromPlexApiCommand)).LogIfFailed();

            if (pageResponse.IsFailed)
            {
                if (pageResponse.Has408RequestTimeout() || pageResponse.Has504GatewayTimeoutError())
                    _log.Here()
                        .Warning(
                            "Plex library {PlexLibraryId} timed out fetching {MediaType} page at offset {Offset} with size {PageSize}",
                            plexLibrary.Id,
                            mediaType,
                            paging.Offset,
                            paging.Size
                        );
                return pageResponse.ToResult().LogIfFailed();
            }

            var page = pageResponse.Value.MediaContainer;
            if (
                page is null
                || (page.Offset is { } offset && offset != nextOffset)
                || (nextOffset > 0 && page.Offset is null)
            )
                return Result.Fail<List<LibraryMediaItemDTO>>("Plex returned no usable library media").LogIfFailed();

            if (page.Metadata is not { Count: > 0 } items)
            {
                // Valid live deletion can shrink the library right to the already-read boundary on the final tail page.
                if (nextOffset > 0 && page.TotalSize == nextOffset && mediaList.Count >= nextOffset)
                {
                    totalSize = nextOffset;
                    break;
                }

                return Result.Fail<List<LibraryMediaItemDTO>>("Plex returned no usable library media").LogIfFailed();
            }

            var addedCount = 0;
            foreach (var metadata in items)
            {
                var item = metadata.ToMediaItemDTO();
                if (ratingKeys.Add(item.RatingKey))
                {
                    mediaList.Add(item);
                    addedCount++;
                }
            }

            if (addedCount == 0)
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex repeated an already-retrieved library page")
                    .LogIfFailed();

            nextOffset += items.Count;
            if (page.TotalSize is { } updatedTotal)
            {
                if (updatedTotal < nextOffset)
                    return Result
                        .Fail<List<LibraryMediaItemDTO>>("Plex reported an inconsistent library media total")
                        .LogIfFailed();

                totalSize = updatedTotal;
            }

            await SendProgress(
                plexLibrary.Id,
                mediaType,
                startTime,
                mediaList.Count,
                Math.Max(mediaList.Count, totalSize)
            );

            if (ct.IsCancellationRequested)
            {
                return ResultExtensions.TaskIsCancelled(nameof(GetAllMediaByTypeFromPlexApiCommand)).LogIfFailed();
            }
        }

        if (mediaList.Count < totalSize)
            _log.Here()
                .Warning(
                    "Using partial Plex inventory for library {PlexLibraryId}: received {MediaCount} of {TotalSize} {MediaType} items",
                    plexLibrary.Id,
                    mediaList.Count,
                    totalSize,
                    mediaType
                );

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
