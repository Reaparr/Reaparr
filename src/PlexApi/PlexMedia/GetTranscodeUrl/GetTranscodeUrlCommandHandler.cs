using Flurl;

namespace Reaparr.PlexApi;

public class GetTranscodeUrlCommandValidator : AbstractValidator<GetTranscodeUrlCommand>
{
    public GetTranscodeUrlCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.DownloadTaskKey).NotNull();
        RuleFor(x => x.DownloadTaskKey.IsValid).Equal(true);
        RuleFor(x => x.DecisionRequest).NotNull();
    }
}

public class GetTranscodeUrlCommandHandler : ICommandHandler<GetTranscodeUrlCommand, Result<GetTranscodeUrlResult>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IHttpClientFactory _httpClientFactory;

    public GetTranscodeUrlCommandHandler(
        ILogger logger,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IHttpClientFactory httpClientFactory
    )
    {
        _log = logger.ForContext<GetTranscodeUrlCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<Result<GetTranscodeUrlResult>> ExecuteAsync(
        GetTranscodeUrlCommand command,
        CancellationToken cancellationToken
    )
    {
        var plexServerId = command.DownloadTaskKey.PlexServerId;

        var plexServerConnectionResult = await _dbContext.ChoosePlexServerConnection(plexServerId, cancellationToken);
        if (plexServerConnectionResult.IsFailed)
            return plexServerConnectionResult.ToResult().LogError();

        var plexServerConnection = plexServerConnectionResult.Value;
        var plexServer = plexServerConnection.PlexServer;

        var plexLibraryId = command.DownloadTaskKey.PlexLibraryId;
        var decision = new GetDashTranscodeDecisionCommand(plexServerId, plexLibraryId, command.DecisionRequest);
        var decisionResult = await _commandExecutor.Send(decision, cancellationToken);
        if (decisionResult.IsCancelledOrFailed)
            return decisionResult.ToResult();

        var decisionSummary = decisionResult.Value;
        // The manifest belongs to the account that opened this session. Never switch accounts mid-session.
        var tokenResult = await _dbContext.GetPlexLibraryTokenAsync(
            plexServerId,
            plexLibraryId,
            cancellationToken,
            decisionSummary.PlexAccountId
        );
        if (tokenResult.IsCancelledOrFailed)
        {
            _log.Here().Error("Could not find a valid token for server {ServerName}", plexServer?.Name ?? "Unknown");
            return tokenResult.ToResult();
        }

        var token = tokenResult.Value.AuthToken;
        var playbackSessionId = Guid.NewGuid().ToString();
        var playbackId = Guid.NewGuid().ToString();

        var downloadUrl = new Url(plexServerConnection.Url)
            .AppendPathSegment("video/:/transcode/universal/start.mpd")
            .ApplyDashTranscodeQueryParams(
                decision.ToMakeDecisionRequest(decisionSummary.MediaIndex, decisionSummary.PartIndex),
                token
            )
            .SetQueryParam("fastSeek", 1)
            .SetQueryParam("addDebugOverlay", 0)
            .SetQueryParam("Accept-Language", "en")
            .SetQueryParam("X-Plex-Incomplete-Segments", 1)
            .SetQueryParam("X-Plex-Features", "external-media,indirect-media,hub-style-list")
            .SetQueryParam("X-Plex-Device-Screen-Resolution", "3840x2160,3840x2160")
            .SetQueryParam("X-Plex-Language", "en")
            .SetQueryParam("X-Plex-Session-Id", playbackSessionId)
            .SetQueryParam("X-Plex-Playback-Session-Id", playbackSessionId)
            .SetQueryParam("X-Plex-Playback-Id", playbackId)
            .ToString();

        using var client = _httpClientFactory.CreateClient();
        DashManifestInfo? manifest;
        try
        {
            manifest = await DashManifest.InspectAsync(client, downloadUrl, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ResultExtensions.TaskIsCancelled(nameof(GetTranscodeUrlCommand)).ToResult<GetTranscodeUrlResult>();
        }

        _log.Here()
            .Information(
                "DASH manifest for {DownloadTaskId}: video {Width}x{Height} {VideoCodec} {VideoBitrate} bps, audio {AudioCodec} {AudioBitrate} bps. Plex decisions: video {VideoDecision}, audio {AudioDecision}",
                command.DownloadTaskKey.Id,
                manifest?.Video?.Width,
                manifest?.Video?.Height,
                manifest?.Video?.Codec,
                manifest?.Video?.Bandwidth,
                manifest?.Audio?.Codec,
                manifest?.Audio?.Bandwidth,
                decisionSummary.VideoDecision,
                decisionSummary.AudioDecision
            );

        return Result.Ok(
            new GetTranscodeUrlResult
            {
                DownloadUrl = downloadUrl,
                Manifest = manifest,
                VideoDecision = decisionSummary.VideoDecision,
                AudioDecision = decisionSummary.AudioDecision,
                TranscodedQuality = manifest?.Video?.Height is { } height
                    ? height.ToString(System.Globalization.CultureInfo.InvariantCulture).ToVideoQuality()
                    : decisionSummary.TranscodedQuality,
                SuggestedClientType = decisionSummary.SuggestedClientType,
            }
        );
    }
}
