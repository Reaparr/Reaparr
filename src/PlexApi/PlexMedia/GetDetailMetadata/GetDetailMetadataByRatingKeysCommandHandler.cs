using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class GetDetailMetadataByRatingKeysCommandHandler
    : ICommandHandler<GetDetailMetadataByRatingKeysCommand, Result<List<LibraryMediaItemDTO>>>
{
    private readonly ILogger _log;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetDetailMetadataByRatingKeysCommandHandler(ILogger log, IPlexApiClientFactory plexApiClientFactory)
    {
        _log = log.ForContext<GetDetailMetadataByRatingKeysCommandHandler>();
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<List<LibraryMediaItemDTO>>> ExecuteAsync(
        GetDetailMetadataByRatingKeysCommand command,
        CancellationToken ct
    )
    {
        if (command.RatingKeys.Length == 0)
            return ResultExtensions.IsEmpty(nameof(command.RatingKeys)).LogError();

        var clientResult = command.MusicSyncLibraryId is { } libraryId
            ? await _plexApiClientFactory.CreateClientAsync(
                command.PlexServerId,
                new PlexApiClientOptions
                {
                    PlexLibraryId = libraryId,
                    Timeout = 30,
                    RetryCount = 3,
                },
                ct
            )
            : await _plexApiClientFactory.CreateClientAsync(
                command.PlexServerId,
                timeout: 30,
                retryCount: 3,
                cancellationToken: ct
            );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult();

        using var client = clientResult.Value;
        var response = command.MusicSyncLibraryId.HasValue
            ? await client
                .Content.GetMetadataItemAsync(
                    string.Join(",", command.RatingKeys),
                    skipRefresh: BoolInt.True,
                    excludeElements: "Role,Director,Writer,Producer,Genre,Country,Collection,Guid,Rating,Image,Sort,Filter",
                    cancellationToken: ct
                )
                .ToResponse()
            : await client
                .Content.GetMetadataItemAsync(
                    string.Join(",", command.RatingKeys),
                    includeMarkers: true,
                    includeGuids: true,
                    includeChapters: true,
                    includeExternalMedia: true,
                    includeExtras: true,
                    includeRelated: true,
                    includeOnDeck: true,
                    includePopularLeaves: true,
                    includeReviews: true,
                    includeStations: true,
                    cancellationToken: ct
                )
                .ToResponse();

        if (response.IsCancelledOrFailed)
        {
            _log.Here()
                .Error(
                    "Failed to get metadata for rating keys: {RatingKeys}. Error: {Error}",
                    string.Join(",", command.RatingKeys),
                    response.Errors
                );
            return response.ToResult();
        }

        var metadata = response.Value.MediaContainer?.Metadata ?? [];
        return Result.Ok(metadata.Select(static item => item.ToMediaItemDTO()).ToList());
    }
}
