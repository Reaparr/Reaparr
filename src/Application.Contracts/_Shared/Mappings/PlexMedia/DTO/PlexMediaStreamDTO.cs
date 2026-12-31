namespace Reaparr.Application.Contracts;

public sealed record PlexMediaStreamDTO
{
    public required StreamType StreamType { get; init; }
    public required string? Language { get; init; }
    public required string? LanguageCode { get; init; }
    public required string? LanguageFilter { get; init; }
    public required string? Codec { get; init; }
    public required string? Format { get; init; }
    public required string? Title { get; init; }
    public required string? Profile { get; init; }
    public required int? BitrateKbps { get; init; }
    public required int? BitDepth { get; init; }
    public required int? SampleRateHz { get; init; }
    public required int? Channels { get; init; }
    public required string? ChannelLayout { get; init; }
    public required int? Width { get; init; }
    public required int? Height { get; init; }
    public required float? FrameRate { get; init; }
    public required int? Level { get; init; }
    public required string? ChromaSubsampling { get; init; }
    public required string? ScanType { get; init; }
    public required string? ColorSpace { get; init; }
    public required string? ColorPrimaries { get; init; }
    public required string? ColorTransfer { get; init; }
    public required int? DolbyVisionProfile { get; init; }
    public required string? HdrFormat { get; init; }
    public required bool? IsDefault { get; init; }
    public required bool? IsSelected { get; init; }
    public required bool? Forced { get; init; }
    public required bool? Original { get; init; }
    public required bool? Dub { get; init; }
    public required bool? HearingImpaired { get; init; }
    public required bool? VisualImpaired { get; init; }
    public required bool? ClosedCaptions { get; init; }
    public required bool? IsExternal { get; init; }
}
