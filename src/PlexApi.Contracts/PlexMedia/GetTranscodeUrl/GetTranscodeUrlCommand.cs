namespace Reaparr.PlexApi.Contracts;

public record GetTranscodeUrlCommand : ICommand<Result<GetTranscodeUrlResult>>
{
    public required DownloadTaskKey DownloadTaskKey { get; init; }

    public required TranscodeDecisionRequest DecisionRequest { get; init; }
}

public sealed record DashRepresentation(int? Width, int? Height, string? Codec, int? Bandwidth);

public sealed record DashManifestInfo(DashRepresentation? Video, DashRepresentation? Audio);

public record GetTranscodeUrlResult
{
    public PlexDownloadClientType SuggestedClientType { get; init; }

    public required string DownloadUrl { get; init; }

    public VideoQuality TranscodedQuality { get; init; }

    public DashManifestInfo? Manifest { get; init; }

    public string VideoDecision { get; init; } = "unknown";

    public string AudioDecision { get; init; } = "unknown";
}
