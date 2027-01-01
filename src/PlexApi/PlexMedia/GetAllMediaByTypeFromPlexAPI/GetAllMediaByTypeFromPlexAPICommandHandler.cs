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

    public Task<Result<List<LibraryMediaItemDTO>>> ExecuteAsync(
        GetAllMediaByTypeFromPlexApiCommand command,
        CancellationToken ct
    ) =>
        new LibraryPaging(command, _log, _librarySyncProgressStore).ReadAsync(
            _plexApiClientFactory,
            static item => item,
            ct
        );
}

internal sealed class LibraryPaging
{
    private readonly GetAllMediaByTypeFromPlexApiCommand _command;
    private readonly ILogger _log;
    private readonly ILibrarySyncProgressStore _librarySyncProgressStore;
    private int _batchSize;
    private int _pageSize;
    private int _offset;

    public LibraryPaging(
        GetAllMediaByTypeFromPlexApiCommand command,
        ILogger log,
        ILibrarySyncProgressStore librarySyncProgressStore
    )
    {
        _command = command;
        _log = log;
        _librarySyncProgressStore = librarySyncProgressStore;
        _batchSize = command.BatchSize;
    }

    /// <summary>Project each unique row as it arrives, but publish the inventory only after paging completes.</summary>
    public async Task<Result<List<T>>> ReadAsync<T>(
        IPlexApiClientFactory clientFactory,
        Func<LibraryMediaItemDTO, T> project,
        CancellationToken ct
    )
    {
        var plexLibrary = _command.PlexLibrary;
        var mediaType = _command.MediaType;
        var clientResult = await clientFactory.CreateClientAsync(
            plexLibrary.PlexServerId,
            new PlexApiClientOptions
            {
                PlexLibraryId = plexLibrary.Id,
                Timeout = 30,
                RetryCount = 3,
                OnTimeoutRetry = ReducePageSize,
            },
            cancellationToken: ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult().LogIfFailed();

        using var client = clientResult.Value;
        var mediaList = new List<T>();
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
            return Result.Fail<List<T>>("Plex returned no valid library media total").LogIfFailed();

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
        while (_offset < totalSize)
        {
            _pageSize = Math.Min(_batchSize, totalSize - _offset);
            var pageResponse = await client
                .Content.ListContentAsync(
                    libraryKey,
                    xPlexPmsApiVersion: includeStreams ? "1.0" : default(Option<string>),
                    xPlexContainerStart: _offset,
                    xPlexContainerSize: _pageSize,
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
                            _offset,
                            _pageSize
                        );
                return pageResponse.ToResult().LogIfFailed();
            }

            var page = pageResponse.Value.MediaContainer;
            if (
                page is null
                || (page.Offset is { } offset && offset != _offset)
                || (_offset > 0 && page.Offset is null)
            )
                return Result.Fail<List<T>>("Plex returned no usable library media").LogIfFailed();

            if (page.Metadata is not { Count: > 0 } items)
            {
                // Plex counts raw rows, including duplicates, when confirming a shortened inventory.
                if (_offset > 0 && page.TotalSize == _offset)
                {
                    totalSize = _offset;
                    break;
                }

                _log.Here()
                    .Error(
                        "Unexpected empty {MediaType} page for Plex library {PlexLibraryId}: requested offset {RequestedOffset} size {RequestedPageSize}, returned offset {ReturnedOffset} size {ReturnedSize}, reported total {ReportedTotalSize}, previous total {PreviousTotalSize}, received {ReceivedRows} rows ({UniqueItems} unique)",
                        mediaType,
                        plexLibrary.Id,
                        _offset,
                        _pageSize,
                        page.Offset,
                        page.Size,
                        page.TotalSize,
                        totalSize,
                        _offset,
                        mediaList.Count
                    );
                return Result.Fail<List<T>>("Plex returned no usable library media");
            }

            var previousCount = mediaList.Count;
            foreach (var metadata in items)
            {
                var item = metadata.ToMediaItemDTO();
                if (item.RatingKey <= 0)
                    return Result
                        .Fail<List<T>>("Plex returned a library item without a valid rating key")
                        .LogIfFailed();

                if (ratingKeys.Add(item.RatingKey))
                    mediaList.Add(project(item));
            }

            if (mediaList.Count == previousCount)
                return Result.Fail<List<T>>("Plex repeated an already-retrieved library page").LogIfFailed();

            _offset += items.Count;
            if (page.TotalSize is { } updatedTotal)
            {
                if (updatedTotal < _offset)
                    return Result.Fail<List<T>>("Plex reported an inconsistent library media total").LogIfFailed();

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
                    "Plex library {PlexLibraryId} returned {MediaCount} unique items across {TotalSize} {MediaType} rows",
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

    private void ReducePageSize(HttpRequestMessage request)
    {
        // The count request uses size zero. A single item cannot be split further.
        if (_pageSize <= 1)
            return;

        var previousSize = _pageSize;
        _pageSize = Math.Max(1, _pageSize / 4);
        _batchSize = _pageSize;
        request.RequestUri = new Url(request.RequestUri!).SetQueryParam("X-Plex-Container-Size", _pageSize).ToUri();
        _log.Here()
            .Warning(
                "Plex library {PlexLibraryId} timed out fetching {MediaType} at offset {Offset}; reducing page size from {PreviousSize} to {PageSize}",
                _command.PlexLibrary.Id,
                _command.MediaType,
                _offset,
                previousSize,
                _pageSize
            );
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
