using System.Diagnostics.CodeAnalysis;

namespace Reaparr.Application.Contracts;

public record CreateDownloadTasksRequest
{
    [SetsRequiredMembers]
    public CreateDownloadTasksRequest(
        List<DownloadMediaDTO> downloadMedias,
        int? destinationFolderPathId = null,
        string customDestinationFolderPath = "",
        IntegrationIdentity? integration = null
    )
    {
        DownloadMedias = downloadMedias;
        DestinationFolderPathId = destinationFolderPathId;
        CustomDestinationFolderPath = customDestinationFolderPath;
        Integration = integration;
    }

    public required List<DownloadMediaDTO> DownloadMedias { get; init; } = [];
    public required int? DestinationFolderPathId { get; init; }
    public required string CustomDestinationFolderPath { get; init; }

    public IntegrationIdentity? Integration { get; init; }

    // A torrent describes one physical part, not the entire selected Plex version.
    [JsonIgnore]
    public long? TorrentPartId { get; init; }
}
