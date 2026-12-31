namespace Reaparr.Application;

public static partial class PlexMediaDTOMapper
{
    public static PlexMediaDTO ToDTO(this PlexTvShowEpisode source) =>
        new()
        {
            Id = source.Id,
            ParentId = null,
            ImdbId = null,
            TmdbId = null,
            TvdbId = null,
            MusicBrainzArtistId = null,
            Cast = null,
            Countries = null,
            Roles = null,
            CountryFilters = null,
            TvShowId = source.TvShowId,
            TvShowSeasonId = source.TvShowSeasonId,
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
            Qualities = source.MediaDataList.ToPlexMediaQuality(),
            ComparisonId = source.ComparisonState.ToComparisonId(),
            PlexApiRatingKey = source.PlexApiRatingKey,
            HasArt = source.HasArt,
            HasTheme = source.HasTheme,
            Studio = source.Studio,
            Summary = source.Summary,
            ContentRating = source.ContentRating,
            Rating = source.Rating,
            OriginallyAvailableAt = source.OriginallyAvailableAt,
            RecordLabel = null,
            Genres = [],
            Children = [],
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
            DiscNumber = null,
            TrackNumber = null,
        };

    public static List<PlexMediaDataDTO> ToDTO(this ICollection<PlexTvShowEpisodeMediaData> source) =>
        source.Select(x => x.ToDTO()).ToList();

    public static PlexMediaDataDTO ToDTO(this PlexTvShowEpisodeMediaData source) =>
        new()
        {
            Id = source.Id,
            PlexApiMediaId = source.PlexApiMediaId,
            PlexApiPartId = source.PlexApiPartId,
            FileName = source.OriginalFilename.GetFileName(),
            Container = source.Container,
            PartIndex = null,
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
