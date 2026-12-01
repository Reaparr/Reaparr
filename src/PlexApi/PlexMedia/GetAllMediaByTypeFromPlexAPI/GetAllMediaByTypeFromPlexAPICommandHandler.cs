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
        var batchSize = command.BatchSize;

        var clientResult = await _plexApiClientFactory.CreateClientAsync(
            plexLibrary.PlexServerId,
            30,
            3,
            cancellationToken: ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult().LogIfFailed();
        var client = clientResult.Value;
        var mediaList = new List<LibraryMediaItemDTO>();
        var libraryKey = long.Parse(plexLibrary.Key);
        // Get the total size of the library
        var totalSizeResult = await client.GetLibraryMediaTotalCountAsync(libraryKey, mediaType, ct);

        if (totalSizeResult.IsCancelledOrFailed)
            return totalSizeResult.ToResult().LogIfFailed();

        var totalSize = totalSizeResult.Value;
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
        for (var index = 0; index < totalSize; )
        {
            var pageSize = Math.Min(batchSize, totalSize - index);
            var mediaPageResult = await client.GetMetadataForLibraryAsync(libraryKey, mediaType, index, pageSize, ct);
            if (mediaPageResult.IsCancelledOrFailed)
                return mediaPageResult.ToResult().LogIfFailed();

            var mediaPage = mediaPageResult.Value;
            if (mediaPage.Total.HasValue)
                totalSize = mediaPage.Total.Value;
            if (mediaPage.Items.Count != Math.Min(pageSize, totalSize - index))
                return Result
                    .Fail<List<LibraryMediaItemDTO>>("Plex returned an incomplete library media page")
                    .LogError();

            foreach (var item in mediaPage.Items)
            {
                if (!ratingKeys.Add(item.RatingKey))
                    return Result
                        .Fail<List<LibraryMediaItemDTO>>("Plex returned overlapping library media pages")
                        .LogError();

                mediaList.Add(item);
            }

            index = mediaList.Count;
            await SendProgress(plexLibrary.Id, mediaType, startTime, index, totalSize);

            if (ct.IsCancellationRequested)
            {
                return ResultExtensions.TaskIsCancelled(nameof(GetAllMediaByTypeFromPlexApiCommand)).LogWarning();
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
