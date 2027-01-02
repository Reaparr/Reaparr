using System.Collections.Concurrent;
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
    private const int MAX_EPISODE_REQUESTS = 6;
    private readonly ConcurrentDictionary<int, int> _retrySizes = new(1, MAX_EPISODE_REQUESTS);
    private readonly Queue<(int Offset, int Size, Task<Result<LibrarySectionListingResponse>> Response)> _pending =
        new();
    private Result<LibrarySectionListingResponse>? _failure;

    public LibraryPaging(
        GetAllMediaByTypeFromPlexApiCommand command,
        ILogger log,
        ILibrarySyncProgressStore librarySyncProgressStore
    )
    {
        _command = command;
        _log = log;
        _librarySyncProgressStore = librarySyncProgressStore;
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
                AdditionalQuery = mediaType == PlexMediaType.MusicTrack ? [new("X-Plex-Pms-Api-Version", "1.0")] : null,
                Timeout = mediaType == PlexMediaType.Episode ? 120 : 30,
                RetryCount = 3,
                OnTimeoutRetry = ReducePageSize,
            },
            cancellationToken: ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult().LogIfFailed();

        using var client = clientResult.Value;
        using var requests = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            return await ReadPagesAsync(client, project, requests, ct);
        }
        finally
        {
            if (_pending.Count > 0)
            {
                await requests.CancelAsync();
                foreach (var pending in _pending)
                    await pending.Response;
            }
        }
    }

    private async Task<Result<List<T>>> ReadPagesAsync<T>(
        IPlexClient client,
        Func<LibraryMediaItemDTO, T> project,
        CancellationTokenSource requests,
        CancellationToken ct
    )
    {
        var plexLibrary = _command.PlexLibrary;
        var mediaType = _command.MediaType;
        var mediaList = new List<T>();
        var libraryKey = int.Parse(plexLibrary.Key);

        var includeStreams =
            mediaType
            is PlexMediaType.Movie
                or PlexMediaType.Episode
                or PlexMediaType.MusicTrack
                or PlexMediaType.OtherVideos;

        var startTime = DateTime.UtcNow;
        var ratingKeys = new HashSet<int>();
        var totalSize = 0;
        var batchLimit = _command.BatchSize;
        var type = (MediaType)mediaType.ToPlexMetadataTypeId();

        var offset = 0;
        var pageSize = 0;
        var concurrency = 2;
        var cleanPages = 0;
        var queuedThrough = 0;
        var recoverAfter = 0;
        var shrink = (Total: 0, FreshFrom: 0, UniqueCount: 0);

        async Task<Result<LibrarySectionListingResponse>> FetchAsync(int start, int size)
        {
            var response = await client
                .Content.ListContentAsync(
                    libraryKey,
                    xPlexPmsApiVersion: includeStreams ? "1.0" : default(Option<string>),
                    xPlexContainerStart: start,
                    xPlexContainerSize: size,
                    type: type,
                    includeGuids: BoolInt.True,
                    includeOptionalElements: includeStreams ? "Stream" : default(Option<string>),
                    cancellationToken: requests.Token
                )
                .ToResponse();
            if (response.IsCancelledOrFailed && Interlocked.CompareExchange(ref _failure, response, null) is null)
            {
                if (response.Has408RequestTimeout() || response.Has504GatewayTimeoutError())
                    _log.Here()
                        .Warning(
                            "Plex library {PlexLibraryId} timed out fetching {MediaType} page at offset {Offset} with size {PageSize}",
                            plexLibrary.Id,
                            mediaType,
                            start,
                            _retrySizes.GetValueOrDefault(start, size)
                        );
                await requests.CancelAsync();
            }
            return response;
        }

        // Only the first page establishes the total. Consume prefetched pages in Plex offset order.
        do
        {
            var previousPageSize = pageSize;
            var prefetched = _pending.TryPeek(out var next) && next.Offset == offset;
            var requestedSize = prefetched ? next.Size : batchLimit;
            if (!prefetched && offset > 0)
            {
                // A shortened page leaves a gap before the next in-flight request.
                var end = _pending.Count == 0 ? totalSize : Math.Min(totalSize, next.Offset);
                requestedSize = (int)Math.Min(Math.Min(batchLimit, end - offset), 2L * previousPageSize);
            }

            var pageResponse = prefetched ? await _pending.Dequeue().Response : await FetchAsync(offset, requestedSize);
            var failedPage = Volatile.Read(ref _failure);
            if (ct.IsCancellationRequested || failedPage is { IsCancelled: true })
                return ResultExtensions.TaskIsCancelled(nameof(GetAllMediaByTypeFromPlexApiCommand)).LogIfFailed();
            if (failedPage is not null)
                return failedPage.ToResult().LogIfFailed();

            var reduced = _retrySizes.TryRemove(offset, out var retrySize);
            pageSize = reduced ? retrySize : requestedSize;
            var page = pageResponse.Value.MediaContainer;
            if (
                page is null
                || (page.Offset is { } returnedOffset && returnedOffset != offset)
                || (offset > 0 && page.Offset is null)
            )
                return Result.Fail<List<T>>("Plex returned no usable library media").LogIfFailed();

            if (offset == 0)
            {
                if (page.TotalSize is not (>= 0 and var firstTotal))
                    return Result.Fail<List<T>>("Plex returned no valid library media total").LogIfFailed();

                totalSize = firstTotal;
                if (totalSize == 0 && page.Metadata is not { Count: > 0 } && page.Size is null or 0)
                {
                    _log.Here()
                        .Warning(
                            "The library with name: {PlexLibraryName} contains no media to retrieve",
                            plexLibrary.Name
                        );
                    await SendProgress(plexLibrary.Id, mediaType, startTime, 0, 0);
                    return Result.Ok(mediaList);
                }

                var initialCapacity = Math.Min(totalSize, 200_000);
                mediaList.EnsureCapacity(initialCapacity);
                ratingKeys.EnsureCapacity(initialCapacity);
            }

            if (page.Metadata is not { Count: > 0 } items)
            {
                // Only a request started after the smaller total was observed can confirm a buffered tail is stale.
                if (
                    shrink.Total > 0
                    && offset >= shrink.FreshFrom
                    && offset >= shrink.Total
                    && page.TotalSize == shrink.Total
                    && page.Size is null or 0
                )
                {
                    totalSize = shrink.Total;
                    mediaList.RemoveRange(shrink.UniqueCount, mediaList.Count - shrink.UniqueCount);
                    await SendProgress(plexLibrary.Id, mediaType, startTime, mediaList.Count, totalSize);
                    break;
                }

                // Plex counts raw rows, including duplicates, when confirming a shortened inventory.
                if (offset > 0 && page.TotalSize == offset)
                {
                    totalSize = offset;
                    break;
                }

                _log.Here()
                    .Error(
                        "Unexpected empty {MediaType} page for Plex library {PlexLibraryId}: requested offset {RequestedOffset} size {RequestedPageSize}, returned offset {ReturnedOffset} size {ReturnedSize}, reported total {ReportedTotalSize}, previous total {PreviousTotalSize}, received {ReceivedRows} rows ({UniqueItems} unique)",
                        mediaType,
                        plexLibrary.Id,
                        offset,
                        pageSize,
                        page.Offset,
                        page.Size,
                        page.TotalSize,
                        totalSize,
                        offset,
                        mediaList.Count
                    );
                return Result.Fail<List<T>>("Plex returned no usable library media");
            }

            // Grow back after a transient timeout, but stop probing above a size that worked if growth fails.
            if (!prefetched && previousPageSize > 0 && requestedSize > previousPageSize && reduced)
                batchLimit = previousPageSize;

            // Plex offsets count returned rows, including duplicates when the library changes.
            var endOffset = offset + items.Count;
            if (_pending.TryPeek(out var following) && following.Offset < endOffset)
                return Result.Fail<List<T>>("Plex returned overlapping episode page offsets").LogError();
            if (offset >= shrink.FreshFrom)
                shrink = default;
            if (page.TotalSize is { } updatedTotal)
            {
                if (updatedTotal < endOffset)
                    return Result.Fail<List<T>>("Plex reported an inconsistent library media total").LogIfFailed();

                // A buffered page can predate growth reported by an earlier offset.
                if (prefetched && updatedTotal < totalSize && shrink.Total == 0)
                    shrink = (updatedTotal, queuedThrough, 0);
                totalSize = prefetched ? Math.Max(totalSize, updatedTotal) : updatedTotal;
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
                if (++offset == shrink.Total)
                    shrink.UniqueCount = mediaList.Count;
            }

            if (mediaList.Count == previousCount)
                return Result.Fail<List<T>>("Plex repeated an already-retrieved library page").LogIfFailed();

            await SendProgress(
                plexLibrary.Id,
                mediaType,
                startTime,
                mediaList.Count,
                Math.Max(mediaList.Count, totalSize)
            );

            if (ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetAllMediaByTypeFromPlexApiCommand)).LogIfFailed();

            if (mediaType != PlexMediaType.Episode || offset >= totalSize)
                continue;

            // Back off to one request on a short page; add one after each clean window.
            if (reduced || items.Count < requestedSize)
            {
                concurrency = 1;
                cleanPages = 0;
                recoverAfter = queuedThrough;
            }
            else if (
                previousPageSize > 0
                && offset > recoverAfter
                && pageSize == batchLimit
                && concurrency < MAX_EPISODE_REQUESTS
                && ++cleanPages == concurrency
            )
            {
                concurrency++;
                cleanPages = 0;
            }

            // Fill gaps in order and recover the page size before requesting more speculative pages.
            if (pageSize != batchLimit || (_pending.TryPeek(out var head) && head.Offset != offset))
                continue;
            if (_pending.Count == 0)
                queuedThrough = offset;
            while (
                _pending.Count < concurrency
                && totalSize - queuedThrough >= batchLimit
                && !requests.IsCancellationRequested
                && _retrySizes.IsEmpty
            )
            {
                _pending.Enqueue((queuedThrough, batchLimit, FetchAsync(queuedThrough, batchLimit)));
                queuedThrough += batchLimit;
            }
        } while (offset < totalSize);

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
        var query = request.ParseQueryToDictionary();
        var offset = int.Parse(query["X-Plex-Container-Start"]);
        var previousSize = int.Parse(query["X-Plex-Container-Size"]);
        // A single item cannot be split further.
        if (previousSize <= 1)
            return;

        var size = Math.Max(1, previousSize / 4);
        _retrySizes[offset] = size;
        request.RequestUri = new Url(request.RequestUri!).SetQueryParam("X-Plex-Container-Size", size).ToUri();
        _log.Here()
            .Warning(
                "Plex library {PlexLibraryId} timed out fetching {MediaType} at offset {Offset}; reducing page size from {PreviousSize} to {PageSize}",
                _command.PlexLibrary.Id,
                _command.MediaType,
                offset,
                previousSize,
                size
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
