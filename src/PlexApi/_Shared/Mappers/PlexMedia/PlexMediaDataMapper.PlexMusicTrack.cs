namespace Reaparr.PlexApi;

public static partial class PlexMediaDataMapper
{
    public static PlexMusicTrack ToPlexMusicTrack(
        this LibraryMediaItemDTO source,
        IReadOnlyDictionary<(int Track, long Media, long Part), PlexMusicTrackMediaData>? cachedAudio = null
    )
    {
        var mediaDataList = source
            .Media.SelectMany(x =>
                x.Parts.Select(
                    (part, partIndex) =>
                    {
                        var fileName = part.File.GetFileName();
                        var audioStream = part.SelectAudioStream();
                        var cached = cachedAudio?.GetValueOrDefault((source.RatingKey, x.Id, part.Id));
                        var singleAudio =
                            audioStream is null || part.Stream.Count(s => s.StreamType == StreamType.Audio) == 1;
                        var mediaData = new PlexMusicTrackMediaData
                        {
                            PlexApiRatingKey = source.RatingKey,
                            PlexApiMediaId = x.Id,
                            PlexApiPartId = part.Id,
                            PartIndex = partIndex,
                            PlexTrackId = 0,
                            PlexTrack = default,
                            Streams = part.ToPlexMusicTrackDataStreams(),
                            VideoQuality = VideoQuality.None,
                            Container = part.Container,
                            VideoCodec = string.Empty,
                            AudioStreamId = PositiveOrNull(audioStream?.Id) ?? cached?.AudioStreamId,
                            AudioStreamIndex = audioStream?.Index ?? cached?.AudioStreamIndex,
                            AudioStreamSelected = audioStream?.Selected ?? cached?.AudioStreamSelected,
                            AudioStreamDefault = audioStream?.Default ?? cached?.AudioStreamDefault,
                            AudioFormat = audioStream?.Format ?? cached?.AudioFormat,
                            AudioBitrateMode = audioStream?.BitrateMode ?? cached?.AudioBitrateMode,
                            AudioCodec = FirstMeaningful(
                                audioStream?.Codec,
                                cached?.AudioCodec,
                                singleAudio ? x.AudioCodec : null
                            ) ?? string.Empty,
                            AudioBitrateKbps = PositiveOrNull(audioStream?.Bitrate)
                                ?? cached?.AudioBitrateKbps
                                ?? (singleAudio ? PositiveOrNull(x.Bitrate) : null),
                            AudioBitDepth = PositiveOrNull(audioStream?.BitDepth) ?? cached?.AudioBitDepth,
                            AudioSampleRateHz = PositiveOrNull(audioStream?.SamplingRate) ?? cached?.AudioSampleRateHz,
                            AudioChannels = PositiveOrNull(audioStream?.Channels)
                                ?? cached?.AudioChannels
                                ?? (singleAudio ? PositiveOrNull(x.AudioChannels) : null),
                            AudioChannelLayout = FirstMeaningful(
                                audioStream?.AudioChannelLayout,
                                cached?.AudioChannelLayout
                            ),
                            AudioProfile = FirstMeaningful(
                                audioStream?.Profile,
                                cached?.AudioProfile,
                                singleAudio ? x.AudioProfile : null
                            ),
                            AudioQuality = AudioQuality.Unknown,
                            Duration = part.MusicDuration(x),
                            Size = part.Size,
                            Key = part.Key,
                            OriginalFilename = fileName,
                            Source = x.DetermineReleaseSource(),
                            PlexLibraryId = 0,
                            PlexServerId = 0,
                        };
                        if (cached is not null && audioStream is null)
                            foreach (var stream in cached.Streams)
                                mediaData.Streams.Add(stream);
                        mediaData.AudioQuality = mediaData.ClassifyAudioQuality();
                        return mediaData;
                    }
                )
            )
            .ToList();

        var track = new PlexMusicTrack
        {
            Id = 0,
            Title = source.Title,
            SortIndex = source.SortIndex,
            SearchTitle = source.SearchTitle,
            Duration = source.Duration,
            MediaSize = source.Media.Sum(x => x.Parts.Sum(p => p.Size)),
            VideoQuality = VideoQuality.None,
            ChildCount = source.ChildCount,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            ParentKey = source.GetParentKey(),
            MediaDataList = mediaDataList,
            PlexApiRatingKey = source.RatingKey,
            PlexApiIdentityId = source.Guid.Replace("plex://track/", string.Empty),
            PlexApiMetaDataKey = RetrieveMetaDataKey(source),
            HasThumb = !string.IsNullOrEmpty(source.Thumb),
            HasArt = !string.IsNullOrEmpty(source.Art),
            PlexAlbumId = 0,
            PlexAlbum = default,
            PlexLibraryId = 0,
            PlexServerId = 0,
            DiscNumber = source.ParentIndex >= 0 ? source.ParentIndex : null,
            TrackNumber = source.Index >= 0 ? source.Index : null,
            MusicBrainzReleaseTrackId = GetMusicBrainzId(source),
        };

        foreach (var mediaData in mediaDataList)
            mediaData.PlexTrack = track;

        return track;
    }

    internal static int MusicDuration(this LibraryMediaItemPartDTO part, LibraryMediaItemMediaDTO media) =>
        part.Duration >= 0 ? part.Duration
        : media.Parts.Count == 1 && media.Duration > 0 ? media.Duration
        : -1;

    internal static LibraryMediaItemStreamDTO? SelectAudioStream(this LibraryMediaItemPartDTO part) =>
        part
            .Stream.Where(stream => stream.StreamType == StreamType.Audio)
            .MinBy(stream =>
                (stream.Selected != true, stream.Default != true, stream.Index ?? int.MaxValue, stream.Id)
            );

    private static int? PositiveOrNull(int? value) => value > 0 ? value : null;

    private static string? FirstMeaningful(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
