namespace Reaparr.PlexApi.UnitTests;

public class PlexMediaDataMapperMusicUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(true, false, 8, 24)]
    [Arguments(false, true, 8, 24)]
    [Arguments(false, false, 1, 24)]
    [Arguments(false, false, 2, 20)]
    [Arguments(false, false, null, 20)]
    public void ShouldSelectAudioByFlagsIndexThenId_WithoutConsideringLyrics(
        bool selected,
        bool isDefault,
        int? index,
        int expectedId
    )
    {
        // Arrange
        var source = FakeData
            .GetLibraryMediaItemDTO(new Seed(68901), mediaType: PlexMediaType.MusicTrack)
            .RuleFor(x => x.Title, "Multiple streams")
            .Generate();
        var part = source.Media.Single().Parts.Single();
        var audio = FakeData.GetLibraryMediaItemStreamDTO(new Seed(68902), StreamType.Audio).Generate() with
        {
            Id = 24,
            Selected = selected,
            Default = isDefault,
            Index = index,
            Codec = "flac",
            Format = "flac",
            BitDepth = 24,
            SamplingRate = 96000,
            Bitrate = 1780,
            BitrateMode = "vbr",
            Channels = 2,
            AudioChannelLayout = "stereo",
            Profile = "lossless",
        };
        part.Stream.Clear();
        part.Stream.AddRange([
            audio with
            {
                Id = 1,
                StreamType = StreamType.Lyrics,
                Selected = true,
                Default = true,
                Index = 0,
                Codec = "lrc",
            },
            audio,
            audio with
            {
                Id = 20,
                Selected = false,
                Default = selected,
                Index = 2,
                BitDepth = 16,
                SamplingRate = 44100,
            },
        ]);

        // Act
        var file = source.ToPlexMusicTrack().MediaDataList.Single();

        // Assert
        file.AudioStreamId.ShouldBe(expectedId);
        file.AudioStreamIndex.ShouldBe(expectedId == 24 ? index : 2);
        file.AudioStreamSelected.ShouldBe(selected);
        file.AudioStreamDefault.ShouldBe(isDefault);
        (file.AudioCodec, file.AudioFormat, file.AudioBitrateKbps, file.AudioBitrateMode).ShouldBe(
            ("flac", "flac", 1780, "vbr")
        );
        (file.AudioChannels, file.AudioChannelLayout, file.AudioProfile).ShouldBe((2, "stereo", "lossless"));
        file.AudioQuality.ShouldBe(expectedId == 24 ? AudioQuality.FLAC_24Bit_96kHz : AudioQuality.FLAC_16Bit_44_1kHz);
    }

    [Test]
    [Arguments("flac", null, null, 0, AudioQuality.Unknown)]
    [Arguments("flac", 24, null, 1, AudioQuality.Unknown)]
    [Arguments("flac", null, 96000, 1, AudioQuality.Unknown)]
    [Arguments("mp3", null, null, 0, AudioQuality.MP3_320KbpsPlus)]
    [Arguments("mp3", null, null, 2, AudioQuality.Unknown)]
    public void ShouldNotInventMissingMeasurements_WhenMappingTrack(
        string codec,
        int? depth,
        int? rate,
        int streams,
        AudioQuality expected
    )
    {
        // Arrange
        var source = FakeData
            .GetLibraryMediaItemDTO(new Seed(68903), mediaType: PlexMediaType.MusicTrack)
            .RuleFor(x => x.Title, "Missing measurements")
            .Generate();
        source.Media[0] = source.Media[0] with { AudioCodec = codec, Bitrate = 320 };
        var part = source.Media.Single().Parts.Single();
        part.Stream.Clear();
        for (var i = 0; i < streams; i++)
            part.Stream.Add(
                FakeData.GetLibraryMediaItemStreamDTO(new Seed(68904 + i), StreamType.Audio).Generate() with
                {
                    Codec = codec,
                    Format = null,
                    BitDepth = depth,
                    SamplingRate = rate,
                    Bitrate = 0,
                }
            );

        // Act
        var file = source.ToPlexMusicTrack().MediaDataList.Single();

        // Assert
        file.AudioQuality.ShouldBe(expected);
        file.AudioBitDepth.ShouldBe(depth);
        file.AudioSampleRateHz.ShouldBe(rate);
        file.AudioBitrateKbps.ShouldBe(streams > 1 ? null : 320);
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist, "artist")]
    [Arguments(PlexMediaType.MusicAlbum, "album")]
    [Arguments(PlexMediaType.MusicTrack, "track")]
    public void ShouldRetainNormalizedSourceIdentity_WhenMappingMusic(PlexMediaType mediaType, string sourceType)
    {
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(623625)).Generate() with
        {
            Type = mediaType,
            Guid = $"plex://{sourceType}/stable-music-identity",
        };

        var identity = mediaType switch
        {
            PlexMediaType.MusicArtist => source.ToPlexMusicArtist().PlexApiIdentityId,
            PlexMediaType.MusicAlbum => source.ToPlexMusicAlbum().PlexApiIdentityId,
            PlexMediaType.MusicTrack => source.ToPlexMusicTrack().PlexApiIdentityId,
            _ => throw new ArgumentOutOfRangeException(nameof(mediaType)),
        };

        identity.ShouldBe("stable-music-identity");
    }
}
