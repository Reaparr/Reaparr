namespace Reaparr.PlexApi.Contracts;

public record GetDashTranscodeDecisionCommand(
    int PlexServerId,
    int PlexLibraryId,
    TranscodeDecisionRequest DecisionRequest
) : ICommand<Result<GetDashTranscodeDecisionResult>>
{
    public string ClientIdentifier { get; } = Guid.NewGuid().ToString("N")[..25];

    public string PlexSessionId { get; } = Guid.NewGuid().ToString("N")[..24];

    public string TranscodeSessionId { get; } = Guid.NewGuid().ToString("N")[..24];
}

public record GetDashTranscodeDecisionResult
{
    public required int MediaIndex { get; init; }

    public required int PartIndex { get; init; }

    public required int PlexAccountId { get; init; }

    public required string GeneralDecisionCode { get; init; }

    public required string GeneralDecisionText { get; init; }

    public required string TranscodeDecisionCode { get; init; }

    public required string TranscodeDecisionText { get; init; }

    public required string VideoDecision { get; init; }

    public required string AudioDecision { get; init; }

    public required string PartDecision { get; init; }

    public required VideoQuality TranscodedQuality { get; init; }

    public required PlexDownloadClientType SuggestedClientType { get; init; }
}
