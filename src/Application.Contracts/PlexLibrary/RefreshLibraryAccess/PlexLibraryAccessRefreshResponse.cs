namespace Reaparr.Application.Contracts;

public record PlexLibraryAccessRefreshResponse
{
    public required List<int> OfflineServers { get; set; } = new();

    public List<int> FailedServers { get; init; } = [];

    public required List<PlexLibraryAccessRapport> Reports { get; set; } = new();
}
