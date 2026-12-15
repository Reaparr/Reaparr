namespace Reaparr.Application.Contracts;

public record PlexMediaDataDTO
{
    public required int Id { get; init; }

    public required long PlexApiMediaId { get; init; }

    public required long PlexApiPartId { get; init; }

    public required string FileName { get; init; }

    public required long Duration { get; init; }

    public required long Size { get; init; }

    public required VideoQuality VideoQuality { get; init; }

    public required string VideoCodec { get; init; }

    public required string AudioCodec { get; init; }

    public required AudioQuality AudioQuality { get; init; } = AudioQuality.None;
}
