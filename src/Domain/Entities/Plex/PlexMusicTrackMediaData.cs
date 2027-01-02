namespace Reaparr.Domain;

public class PlexMusicTrackMediaData : BasePlexMediaData
{
    public override PlexMediaType Type => PlexMediaType.MusicTrack;

    public required int PlexTrackId { get; set; }

    public PlexMusicTrack? PlexTrack { get; set; }

    public ICollection<PlexMusicTrackDataStream> Streams { get; init; } = [];

    public required int PartIndex { get; set; }

    public int? AudioStreamId { get; set; }

    public int? AudioStreamIndex { get; set; }

    public bool? AudioStreamSelected { get; set; }

    public bool? AudioStreamDefault { get; set; }

    public string? AudioFormat { get; set; }

    public string? AudioBitrateMode { get; set; }

    public int? AudioBitrateKbps { get; set; }

    public int? AudioBitDepth { get; set; }

    public int? AudioSampleRateHz { get; set; }

    public int? AudioChannels { get; set; }

    public string? AudioChannelLayout { get; set; }

    public string? AudioProfile { get; set; }

    public AudioQuality AudioQuality { get; set; } = AudioQuality.Unknown;
}
