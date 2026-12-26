using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public record GetLibraryMediaTotalsCommand(PlexLibrary PlexLibrary)
    : ICommand<Result<IReadOnlyDictionary<PlexMediaType, int>>>;

public class GetLibraryMediaTotalsCommandHandler
    : ICommandHandler<GetLibraryMediaTotalsCommand, Result<IReadOnlyDictionary<PlexMediaType, int>>>
{
    private readonly ILogger _log;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetLibraryMediaTotalsCommandHandler(ILogger log, IPlexApiClientFactory plexApiClientFactory)
    {
        _log = log.ForContext<GetLibraryMediaTotalsCommandHandler>();
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<IReadOnlyDictionary<PlexMediaType, int>>> ExecuteAsync(
        GetLibraryMediaTotalsCommand command,
        CancellationToken ct
    )
    {
        if (!int.TryParse(command.PlexLibrary.Key, out var libraryKey))
        {
            _log.Here()
                .Warning(
                    "Unable to preflight progress totals for library {PlexLibraryId}; Plex key {PlexLibraryKey} is invalid",
                    command.PlexLibrary.Id,
                    command.PlexLibrary.Key
                );
            return Result.Ok<IReadOnlyDictionary<PlexMediaType, int>>(new Dictionary<PlexMediaType, int>());
        }

        var clientResult = await _plexApiClientFactory.CreateClientAsync(
            command.PlexLibrary.PlexServerId,
            new PlexApiClientOptions { PlexLibraryId = command.PlexLibrary.Id, RetryCount = 1 },
            ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult().LogIfFailed();

        using var client = clientResult.Value;
        var totals = new Dictionary<PlexMediaType, int>();
        foreach (var mediaType in command.PlexLibrary.Type.GetFamilyTypes())
        {
            var response = await client
                .Content.ListContentAsync(
                    libraryKey,
                    xPlexContainerStart: 0,
                    xPlexContainerSize: 0,
                    type: (MediaType)mediaType.ToPlexMetadataTypeId(),
                    sort: "titleSort:asc",
                    cancellationToken: ct
                )
                .ToResponse();
            if (response.IsCancelled)
                return response.ToResult().LogIfFailed();

            var total = response.IsSuccess ? response.Value.MediaContainer?.TotalSize : null;
            if (total is not >= 0)
            {
                if (response.IsSuccess)
                    _log.Here().Error("Plex returned no valid library media total");
                else
                    response.LogIfFailed();

                _log.Here()
                    .Warning(
                        "Unable to preflight {PlexMediaType} progress total for library {PlexLibraryId}; retrieval will resolve it when the layer starts",
                        mediaType,
                        command.PlexLibrary.Id
                    );
                continue;
            }

            totals[mediaType] = total.Value;
        }

        return Result.Ok<IReadOnlyDictionary<PlexMediaType, int>>(totals);
    }
}
