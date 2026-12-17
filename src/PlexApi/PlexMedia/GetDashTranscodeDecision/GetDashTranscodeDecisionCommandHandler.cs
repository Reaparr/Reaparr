using Flurl;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class GetDashTranscodeDecisionCommandValidator : AbstractValidator<GetDashTranscodeDecisionCommand>
{
    public GetDashTranscodeDecisionCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
        RuleFor(x => x.DecisionRequest).NotNull();
        RuleFor(x => x.DecisionRequest.TranscodeSessionId).NotEmpty();
        RuleFor(x => x.DecisionRequest.PlexSessionId).NotEmpty();
        RuleFor(x => x.DecisionRequest.ClientIdentifier).NotEmpty();
    }
}

public class GetDashTranscodeDecisionCommandHandler
    : ICommandHandler<GetDashTranscodeDecisionCommand, Result<GetDashTranscodeDecisionResult>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IPlexApiClientFactory _plexApiClientFactory;
    private readonly IEventPublisher _eventPublisher;

    public GetDashTranscodeDecisionCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IPlexApiClientFactory plexApiClientFactory,
        IEventPublisher eventPublisher
    )
    {
        _log = log.ForContext<GetDashTranscodeDecisionCommandHandler>();
        _dbContext = dbContext;
        _plexApiClientFactory = plexApiClientFactory;
        _eventPublisher = eventPublisher;
    }

    public async Task<Result<GetDashTranscodeDecisionResult>> ExecuteAsync(
        GetDashTranscodeDecisionCommand command,
        CancellationToken cancellationToken
    )
    {
        var tokenResult = await _dbContext.GetPlexServerTokenAsync(command.PlexServerId, cancellationToken);
        if (tokenResult.IsCancelledOrFailed)
            return tokenResult.ToResult();

        var token = tokenResult.Value;

        var connectionResult = await _dbContext.ChoosePlexServerConnection(command.PlexServerId, cancellationToken);
        if (connectionResult.IsCancelledOrFailed)
            return connectionResult.ToResult();
        var decisionRequest = command.DecisionRequest;
        var makeDecisionRequest = decisionRequest.ToMakeDecisionRequest();

        var debugDecisionUrl = new Url(connectionResult.Value.Url)
            .AppendPathSegment("video/:/transcode/universal/decision")
            .ApplyDashTranscodeQueryParams(makeDecisionRequest, token.AuthToken)
            .ToString();

        _log.Here().Information("Requesting Plex transcode decision URL: {Url}", debugDecisionUrl);

        using var client = _plexApiClientFactory.CreateClient(
            token.AuthToken,
            new PlexApiClientOptions
            {
                ConnectionUrl = connectionResult.Value.Url,
                Timeout = 30,
                RetryCount = 0,
                ClientId = makeDecisionRequest.ClientIdentifier,
            }
        );
        var decisionResponse = await client
            .Transcoder.MakeDecisionAsync(
                makeDecisionRequest.TranscodeType,
                xPlexProduct: makeDecisionRequest.Product,
                xPlexVersion: makeDecisionRequest.Version,
                xPlexPlatform: makeDecisionRequest.Platform,
                xPlexPlatformVersion: makeDecisionRequest.PlatformVersion,
                xPlexDevice: makeDecisionRequest.Device,
                xPlexModel: makeDecisionRequest.Model,
                xPlexDeviceName: makeDecisionRequest.DeviceName,
                transcodeSessionId: makeDecisionRequest.TranscodeSessionId,
                audioBoost: makeDecisionRequest.AudioBoost,
                autoAdjustQuality: makeDecisionRequest.AutoAdjustQuality,
                autoAdjustSubtitle: makeDecisionRequest.AutoAdjustSubtitle,
                directPlay: makeDecisionRequest.DirectPlay,
                directStream: makeDecisionRequest.DirectStream,
                directStreamAudio: makeDecisionRequest.DirectStreamAudio,
                hasMDE: makeDecisionRequest.HasMde,
                location: makeDecisionRequest.Location,
                mediaBufferSize: makeDecisionRequest.MediaBufferSize,
                mediaIndex: makeDecisionRequest.MediaIndex,
                partIndex: makeDecisionRequest.PartIndex,
                path: makeDecisionRequest.Path,
                peakBitrate: makeDecisionRequest.PeakBitrate,
                protocol: makeDecisionRequest.Protocol,
                subtitleSize: makeDecisionRequest.SubtitleSize,
                subtitles: makeDecisionRequest.Subtitles,
                videoResolution: makeDecisionRequest.VideoResolution,
                videoQuality: makeDecisionRequest.VideoQuality,
                xPlexClientProfileExtra: makeDecisionRequest.XPlexClientProfileExtra,
                xPlexSessionIdentifier: makeDecisionRequest.XPlexSessionIdentifier,
                cancellationToken: cancellationToken
            )
            .ToResponse();
        if (decisionResponse.IsCancelledOrFailed)
        {
            if (decisionResponse.HasPlex401UnauthorizedError())
            {
                var publishResult = await Result.Try(() =>
                    _eventPublisher.PublishAsync(
                        new PlexAccountInvalidatedNotification(token.PlexAccountId, token.PlexAccountDisplayName),
                        Mode.WaitForAll,
                        cancellationToken
                    )
                );
                publishResult.LogIfFailed();
            }

            return decisionResponse.ToResult();
        }

        var mediaContainer = decisionResponse.Value.MediaContainer;
        if (mediaContainer is null)
            return Result.Fail("Invalid decision response: missing MediaContainer").LogError();

        // Plex can refuse playback in a successful HTTP response, before a manifest exists.
        if (mediaContainer.GeneralDecisionCode == PlexErrorCodes.TooManyActiveStreams)
        {
            return Result.Fail(
                new PlexError(mediaContainer.GeneralDecisionText ?? "Too many active Plex streams.")
                {
                    Code = PlexErrorCodes.TooManyActiveStreams,
                }
            );
        }

        var summary = new GetDashTranscodeDecisionResult
        {
            GeneralDecisionCode = mediaContainer.GeneralDecisionCode?.ToString() ?? "unknown",
            GeneralDecisionText = mediaContainer.GeneralDecisionText ?? "unknown",
            TranscodeDecisionCode = mediaContainer.TranscodeDecisionCode?.ToString() ?? "unknown",
            TranscodeDecisionText = mediaContainer.TranscodeDecisionText ?? "unknown",
            VideoDecision = "unknown",
            AudioDecision = "unknown",
            TranscodedQuality = VideoQuality.None,
            PartDecision = "unknown",
            SuggestedClientType = PlexDownloadClientType.Dash,
        };
        var partDecisions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var metadata in mediaContainer.Metadata ?? [])
        {
            foreach (var media in metadata.Media ?? [])
            {
                if (summary.TranscodedQuality is VideoQuality.None)
                {
                    summary = summary with { TranscodedQuality = ResolveMediaQuality(media) };
                }
                else
                {
                    summary = summary with
                    {
                        TranscodedQuality = GetHighestVideoQuality(
                            summary.TranscodedQuality,
                            ResolveMediaQuality(media)
                        ),
                    };
                }

                foreach (var part in media.Part ?? [])
                {
                    partDecisions.Add(part.Decision?.ToString().ToLowerInvariant() ?? "unknown");

                    foreach (var stream in part.Stream ?? [])
                    {
                        var decision = stream.Decision?.ToString() ?? "unknown";
                        if (IsVideoStream(stream.StreamType))
                        {
                            summary = summary with { VideoDecision = decision };
                            if (summary.TranscodedQuality is VideoQuality.None)
                            {
                                summary = summary with { TranscodedQuality = ResolveStreamQuality(stream, media) };
                            }
                            else
                            {
                                summary = summary with
                                {
                                    TranscodedQuality = GetHighestVideoQuality(
                                        summary.TranscodedQuality,
                                        ResolveStreamQuality(stream, media)
                                    ),
                                };
                            }
                        }
                        else if (IsAudioStream(stream.StreamType))
                        {
                            summary = summary with { AudioDecision = decision };
                        }
                    }
                }
            }
        }

        summary = summary with
        {
            PartDecision = partDecisions.Count switch
            {
                0 => "unknown",
                1 => partDecisions.First(),
                _ => "conflict",
            },
        };

        _log.Here()
            .Information(
                "Decision returned: generalCode={GeneralCode}, generalText={GeneralText}, "
                    + "transcodeCode={TranscodeCode}, transcodeText={TranscodeText}, "
                    + "session={Session}, sessionId={SessionId}",
                summary.GeneralDecisionCode,
                summary.GeneralDecisionText,
                summary.TranscodeDecisionCode,
                summary.TranscodeDecisionText,
                decisionRequest.TranscodeSessionId,
                decisionRequest.PlexSessionId
            );

        _log.Here()
            .Information(
                "Stream decisions - Video: {VideoDecision}, Audio: {AudioDecision}, Part: {PartDecision}, TranscodeQuality: {TranscodeQuality}",
                summary.VideoDecision,
                summary.AudioDecision,
                summary.PartDecision,
                summary.TranscodedQuality
            );

        if (string.Equals(summary.PartDecision, "directplay", StringComparison.OrdinalIgnoreCase))
        {
            _log.Here()
                .Information(
                    "Plex decided direct play for this item. Suggesting direct download client instead of DASH"
                );

            summary = summary with { SuggestedClientType = PlexDownloadClientType.Direct };
        }

        if (IsConfirmedTranscode(summary.VideoDecision))
        {
            _log.Here()
                .Warning(
                    "Video is being transcoded instead of direct streamed. "
                        + "Quality may be degraded. Decision: {Decision}",
                    summary.VideoDecision
                );
        }
        else if (IsUnknownDecision(summary.VideoDecision))
        {
            _log.Here().Information("Plex did not report a decision for the video stream; video decision is unknown");
        }

        if (IsConfirmedTranscode(summary.AudioDecision))
        {
            _log.Here()
                .Warning(
                    "Audio is being transcoded instead of direct streamed. "
                        + "Quality may be degraded. Decision: {Decision}",
                    summary.AudioDecision
                );
        }
        else if (IsUnknownDecision(summary.AudioDecision))
        {
            _log.Here().Information("Plex did not report a decision for the audio stream; audio decision is unknown");
        }

        return Result.Ok(summary);
    }

    private static bool IsVideoStream(int? streamType) => streamType == (int)StreamType.Video;

    private static bool IsAudioStream(int? streamType) => streamType == (int)StreamType.Audio;

    private static VideoQuality ResolveStreamQuality(DecisionStream stream, DecisionMedia media)
    {
        if (stream.Width is { } streamWidth)
            return ToVideoQualityByWidth(Convert.ToInt32(streamWidth));

        if (stream.Height is { } streamHeight)
            return ToVideoQuality(Convert.ToInt32(streamHeight));

        var mediaResolutionQuality = media.VideoResolution?.ToVideoQuality() ?? VideoQuality.Unknown;
        return mediaResolutionQuality is not VideoQuality.Unknown ? mediaResolutionQuality : VideoQuality.None;
    }

    private static VideoQuality ResolveMediaQuality(DecisionMedia media)
    {
        var mediaResolutionQuality = media.VideoResolution?.ToVideoQuality() ?? VideoQuality.Unknown;
        if (mediaResolutionQuality is not VideoQuality.Unknown)
            return mediaResolutionQuality;

        if (media.Width is { } width)
            return ToVideoQualityByWidth(Convert.ToInt32(width));

        if (media.Height is { } height)
            return ToVideoQuality(Convert.ToInt32(height));

        return VideoQuality.None;
    }

    private static VideoQuality ToVideoQualityByWidth(int width)
    {
        if (width >= 7600)
            return VideoQuality.UHD_8K;
        if (width >= 3800)
            return VideoQuality.UHD_4K;
        if (width >= 2500)
            return VideoQuality.QHD;
        if (width >= 1700)
            return VideoQuality.FullHD;
        if (width >= 1200)
            return VideoQuality.HD;
        if (width >= 950)
            return VideoQuality.DVD;
        if (width >= 700)
            return VideoQuality.SD;
        if (width >= 450)
            return VideoQuality.nHD;
        if (width >= 300)
            return VideoQuality.SubSD_CIF;
        return VideoQuality.SubSD_144p;
    }

    private static VideoQuality ToVideoQuality(int height)
    {
        if (height >= 3800)
            return VideoQuality.UHD_8K;
        if (height >= 2000)
            return VideoQuality.UHD_4K;
        if (height >= 1300)
            return VideoQuality.QHD;
        if (height >= 1000)
            return VideoQuality.FullHD;
        if (height >= 700)
            return VideoQuality.HD;
        if (height >= 560)
            return VideoQuality.DVD;
        if (height >= 470)
            return VideoQuality.SD;
        if (height >= 350)
            return VideoQuality.nHD;
        if (height >= 200)
            return VideoQuality.SubSD_CIF;
        return VideoQuality.SubSD_144p;
    }

    private static VideoQuality GetHighestVideoQuality(VideoQuality current, VideoQuality candidate) =>
        (VideoQuality)Math.Max((int)current, (int)candidate);

    private static bool IsConfirmedTranscode(string decision) =>
        string.Equals(decision, "transcode", StringComparison.OrdinalIgnoreCase)
        || string.Equals(decision, "burn", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnknownDecision(string decision) =>
        string.Equals(decision, "unknown", StringComparison.OrdinalIgnoreCase);
}
