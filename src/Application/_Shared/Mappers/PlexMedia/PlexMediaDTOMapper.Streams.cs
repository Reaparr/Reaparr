namespace Reaparr.Application;

public static partial class PlexMediaDTOMapper
{
    private static List<PlexMediaStreamDTO> MapStreams(IEnumerable<BasePlexMediaDataStream> streams) =>
        streams
            .Select(stream =>
            {
                var identifier = stream.Language is { } language
                    ? StreamLanguageMapper.GetFilterIdentifier(language.LanguageCode, language.LanguageTag)
                    : null;
                var name = StreamLanguageMapper.LanguageName(stream.Language?.LanguageTag, stream.Language?.LanguageCode);
                return new PlexMediaStreamDTO
                {
                    StreamType = stream.StreamType,
                    Language = name,
                    LanguageFilter =
                        name is not null && !string.IsNullOrEmpty(identifier)
                            ? StreamLanguageMapper.CanonicalizeIdentifier(identifier)
                            : null,
                    Format = stream.SidecarFormat,
                    LanguageCode = null,
                    Codec = null,
                    Title = null,
                    Profile = null,
                    BitrateKbps = null,
                    BitDepth = null,
                    SampleRateHz = null,
                    Channels = null,
                    ChannelLayout = null,
                    Width = null,
                    Height = null,
                    FrameRate = null,
                    Level = null,
                    ChromaSubsampling = null,
                    ScanType = null,
                    ColorSpace = null,
                    ColorPrimaries = null,
                    ColorTransfer = null,
                    DolbyVisionProfile = null,
                    HdrFormat = null,
                    IsDefault = null,
                    IsSelected = null,
                    Forced = null,
                    Original = null,
                    Dub = null,
                    HearingImpaired = null,
                    VisualImpaired = null,
                    ClosedCaptions = null,
                    IsExternal = stream.IsExternal,
                };
            })
            .ToList();
}
