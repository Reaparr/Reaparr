namespace Reaparr.Application;

public static partial class PlexMediaDTOMapper
{
    public static PlexMediaDTO ToDTO(this PlexOtherVideo source) =>
        new()
        {
            Id = source.Id,
            ParentId = null,
            TvShowId = default,
            TvShowSeasonId = default,
            MediaData = source.MediaDataList.ToDTO(),
            Title = source.Title,
            SortIndex = source.SortIndex,
            Year = source.Year,
            Duration = source.Duration,
            MediaSize = source.MediaSize,
            ChildCount = source.ChildCount,
            GrandChildCount = 0,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            PlexLibraryId = source.PlexLibraryId,
            PlexServerId = source.PlexServerId,
            Type = source.Type,
            HasThumb = source.HasThumb,
            Qualities = source
                .MediaDataList.GroupBy(x => x.PlexApiMediaId)
                .Select(group => group.OrderBy(x => x.PartIndex).ThenBy(x => x.Id).First())
                .OrderByDescending(x => x.VideoQuality)
                .ThenBy(x => x.PlexApiMediaId)
                .Select(x => new PlexMediaQualityDTO
                {
                    VideoQuality = x.VideoQuality,
                    MediaDataType = PlexMediaType.OtherVideos,
                    DataId = x.Id,
                    MediaId = source.Id,
                })
                .ToList(),
            ComparisonId = PlexMediaComparisonState.NotCompared.ToComparisonId(),
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
            HasArt = source.HasArt,
            HasTheme = false,
            Studio = string.Empty,
            Summary = source.Summary,
            ContentRating = null,
            Rating = default,
            OriginallyAvailableAt = source.OriginallyAvailableAt,
            RecordLabel = null,
            Genres = source.Genres.ToDTO(),
            Cast = source.Actors.Select(x => x.Name).ToList(),
            Roles = source.Actors.ToDTO(),
            CountryFilters = source.Countries.ToDTO(),
            Countries = source.Countries.Select(x => x.Name).ToList(),
            ImdbId = null,
            TmdbId = null,
            TvdbId = null,
            MusicBrainzArtistId = null,
            Children = [],
            DiscNumber = null,
            TrackNumber = null,
        };

    public static List<PlexMediaDataDTO> ToDTO(this ICollection<PlexOtherVideoMediaData> source) =>
        source.Select(x => x.ToDTO()).ToList();

    public static PlexMediaDataDTO ToDTO(this PlexOtherVideoMediaData source) =>
        new()
        {
            Id = source.Id,
            PlexApiMediaId = source.PlexApiMediaId,
            PlexApiPartId = source.PlexApiPartId,
            FileName = source.OriginalFilename.GetFileName(),
            Container = source.Container,
            PartIndex = source.PartIndex,
            AudioBitDepth = null,
            AudioSampleRateHz = null,
            AudioBitrateKbps = null,
            AudioChannels = null,
            AudioChannelLayout = null,
            AudioProfile = null,
            Streams = MapStreams(source.Streams),
            Duration = source.Duration,
            Size = source.Size,
            VideoQuality = source.VideoQuality,
            VideoCodec = source.VideoCodec,
            AudioCodec = source.AudioCodec,
            AudioQuality = AudioQuality.None,
        };
}
