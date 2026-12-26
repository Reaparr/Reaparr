using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public sealed record MakeDecisionRequest
{
    public required string ClientIdentifier { get; init; }
    public required string Product { get; init; }
    public required string Version { get; init; }
    public required string Platform { get; init; }
    public required string PlatformVersion { get; init; }
    public required string Device { get; init; }
    public required string Model { get; init; }
    public required string DeviceName { get; init; }
    public required MakeDecisionTranscodeTypeParameter TranscodeType { get; init; }
    public required BoolInt HasMde { get; init; }
    public required string Path { get; init; }
    public required int MediaIndex { get; init; }
    public required int PartIndex { get; init; }
    public required MakeDecisionProtocolParameter Protocol { get; init; }
    public required BoolInt DirectPlay { get; init; }
    public required BoolInt DirectStream { get; init; }
    public required BoolInt DirectStreamAudio { get; init; }
    public required int SubtitleSize { get; init; }
    public required int AudioBoost { get; init; }
    public required MakeDecisionLocationParameter Location { get; init; }
    public required BoolInt AutoAdjustQuality { get; init; }
    public required BoolInt AutoAdjustSubtitle { get; init; }
    public required int PeakBitrate { get; init; }
    public required int MediaBufferSize { get; init; }
    public required MakeDecisionSubtitlesParameter Subtitles { get; init; }
    public required string VideoResolution { get; init; }
    public required int VideoQuality { get; init; }
    public required string XPlexClientProfileExtra { get; init; }
    public required string XPlexSessionIdentifier { get; init; }
    public required string TranscodeSessionId { get; init; }
}

public static class TranscodeDecisionMapper
{
    public static MakeDecisionRequest ToMakeDecisionRequest(
        this GetDashTranscodeDecisionCommand source,
        int mediaIndex,
        int partIndex
    ) =>
        new()
        {
            ClientIdentifier = source.ClientIdentifier,
            Product = "Plex Web",
            Version = "4.158.0",
            Platform = "Chrome",
            PlatformVersion = "130.0",
            Device = "Linux",
            Model = "standalone",
            DeviceName = "Chrome",
            TranscodeType = MakeDecisionTranscodeTypeParameter.Video,
            HasMde = BoolInt.True,
            Path = source.DecisionRequest.MetaDataPath,
            MediaIndex = mediaIndex,
            PartIndex = partIndex,
            Protocol = MakeDecisionProtocolParameter.Dash,
            DirectPlay = BoolInt.True,
            DirectStream = BoolInt.True,
            DirectStreamAudio = BoolInt.True,
            SubtitleSize = 100,
            AudioBoost = 100,
            Location = MakeDecisionLocationParameter.Lan,
            AutoAdjustQuality = BoolInt.False,
            AutoAdjustSubtitle = BoolInt.True,
            PeakBitrate = 2000000,
            MediaBufferSize = 102400,
            Subtitles = MakeDecisionSubtitlesParameter.None,
            VideoResolution = "3840x2160",
            VideoQuality = 100,
            XPlexClientProfileExtra = ClientProfileExtra(MakeDecisionProtocolParameter.Dash),
            XPlexSessionIdentifier = source.PlexSessionId,
            TranscodeSessionId = source.TranscodeSessionId,
        };

    private static string ClientProfileExtra(MakeDecisionProtocolParameter protocol) =>
        "add-direct-play-profile(type=videoProfile&videoCodec=*&audioCodec=*&container=*)"
        + "+append-transcode-target-codec(type=videoProfile&context=streaming"
        + "&videoCodec=h264,hevc,vp9,av1,mpeg2video,mpeg4,vc1"
        + "&audioCodec=aac,ac3,eac3,dts,dca,mp3,flac,opus,vorbis,truehd"
        + $"&protocol={MakeDecisionProtocolParameterValueConverter.ToJsonValue(protocol)})"
        + "+append-transcode-target-codec(type=videoProfile&context=streaming"
        + "&videoCodec=h264,hevc,vp9,av1,mpeg2video,mpeg4,vc1"
        + "&audioCodec=aac,ac3,eac3,dts,dca,mp3,flac,opus,vorbis,truehd"
        + "&protocol=http)"
        + "+append-transcode-target-codec(type=videoProfile&context=streaming"
        + "&videoCodec=h264,hevc,vp9,av1,mpeg2video,mpeg4,vc1"
        + "&audioCodec=aac,ac3,eac3,dts,dca,mp3,flac,opus,vorbis,truehd"
        + "&protocol=hls)"
        + "+add-limitation(scope=videoCodec&scopeName=*&type=upperBound&name=video.bitDepth&value=12&isRequired=false)"
        + "+add-limitation(scope=videoCodec&scopeName=*&type=upperBound&name=video.width&value=3840&isRequired=false)"
        + "+add-limitation(scope=videoCodec&scopeName=*&type=upperBound&name=video.height&value=2160&isRequired=false)"
        + "+add-limitation(scope=videoCodec&scopeName=*&type=upperBound&name=video.bitrate&value=2000000&isRequired=false)";
}
