namespace Reaparr.Application.Contracts;

public enum FolderPathHealth
{
    Writable,
    Missing,
    Invalid,
    NotDirectory,
    NotWritable,
    Unavailable,
}

public record FolderPathDTO
{
    public required int Id { get; set; }

    public required FolderType FolderType { get; set; }

    public required PlexMediaType MediaType { get; set; }

    public required string DisplayName { get; set; }

    public required string Directory { get; set; }

    public required bool IsValid { get; set; }

    public FolderPathHealth? Health { get; init; }

    public string? HealthReason { get; init; }

    public required bool IsDefault { get; set; }

    public long? AvailableFreeSpace { get; init; }

    public long? TotalSize { get; init; }
}
