using System.Globalization;
using System.Text.Json;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public sealed class GetMediaInspectionCommandHandler
    : ICommandHandler<GetMediaInspectionCommand, Result<MediaInspection>>
{
    private readonly IPlexApiClientFactory _clientFactory;

    public GetMediaInspectionCommandHandler(IPlexApiClientFactory clientFactory)
    {
        _clientFactory = clientFactory;
    }

    public async Task<Result<MediaInspection>> ExecuteAsync(GetMediaInspectionCommand command, CancellationToken ct)
    {
        var clientResult = await _clientFactory.CreateClientAsync(
            command.PlexServerId,
            new PlexApiClientOptions { PlexLibraryId = command.PlexLibraryId, RetryCount = 0 },
            ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.LogIfFailed().ToResult();

        using var client = clientResult.Value;
        var operation = client.Content.GetMetadataItemAsync(
            string.Join(",", command.RatingKeys),
            checkFiles: command.IncludeStreams ? BoolInt.True : BoolInt.False,
            includeGuids: !command.IncludeStreams,
            cancellationToken: ct
        );
        var response = await operation.ToResponse();
        if (response.IsCancelledOrFailed)
            return response.LogIfFailed().ToResult();

        var metadata = response.Value.MediaContainer?.Metadata ?? [];
        // The SDK drops Media.proxyType. Read it from the same response, not the unrelated optimizedForStreaming flag.
        var raw = (await operation).RawContent;
        using var document = command.IncludeStreams && raw.Contains("\"proxyType\"") ? JsonDocument.Parse(raw) : null;
        var rawItems = document?.RootElement.GetProperty("MediaContainer").GetProperty("Metadata");
        var files = new Dictionary<int, List<PlexMediaFileInfoDTO>>();
        for (var index = 0; index < metadata.Count; index++)
        {
            var item = metadata[index];
            if (
                !int.TryParse(item.RatingKey, NumberStyles.None, CultureInfo.InvariantCulture, out var key)
                || !command.RatingKeys.Contains(key)
                || (
                    item.LibrarySectionID is { } section
                    && section.ToString(CultureInfo.InvariantCulture) != command.LibrarySectionKey
                )
            )
                continue;

            if (!command.IncludeStreams)
                return Result.Ok(new MediaInspection(MediaInspectionMapper.MapTitle(item), files));

            files.TryAdd(key, MediaInspectionMapper.MapFiles(item, rawItems?[index]));
        }

        if (files.Count == 0)
            return Result.Fail<MediaInspection>("Plex did not return the requested library item.").LogError();
        return Result.Ok(new MediaInspection(null, files));
    }
}
