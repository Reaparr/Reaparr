namespace Reaparr.Application.Contracts;

public sealed record PlexMediaFileInfoDTO
{
    public required long PlexApiMediaId { get; init; }
    public required long PlexApiPartId { get; init; }
    public required int PartIndex { get; init; }
    public required IReadOnlyList<PlexMediaStreamDTO> Streams { get; init; }
    public required bool? IsAccessible { get; init; }
    public required bool? IsAvailable { get; init; }
    public required bool? IsOptimizedVersion { get; init; }
    public required int? BitrateKbps { get; init; }
    public required double? AspectRatio { get; init; }
    public required int? Width { get; init; }
    public required int? Height { get; init; }
    public required string? VideoProfile { get; init; }
    public required string? VideoFrameRate { get; init; }
}
