namespace Reaparr.Application;

public static partial class PlexMediaDTOMapper
{
    public static PlexMediaDTO ToDTO(this PlexMovie source) =>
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
                .MediaDataList.SortByQuality()
                .Select(x => new PlexMediaQualityDTO
                {
                    VideoQuality = x.VideoQuality,
                    MediaDataType = x.Type,
                    DataId = x.Id,
                    MediaId = source.Id,
                })
                .ToList(),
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
            Genres = source.Genres.ToDTO(),
            ImdbId = source.Guid_IMDB,
            TmdbId = source.Guid_TMDB,
            TvdbId = source.Guid_TVDB,
            Cast = source.Actors.Select(x => x.Name).ToList(),
            Roles = source.Actors.ToDTO(),
            CountryFilters = source.Countries.ToDTO(),
            Countries = source.Countries.Select(x => x.Name).ToList(),
            MusicBrainzArtistId = null,
            Children = [],
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
            DiscNumber = null,
            TrackNumber = null,
        };

    public static List<PlexMediaDataDTO> ToDTO(this ICollection<PlexMovieMediaData> source) =>
        source.Select(x => x.ToDTO()).ToList();

    public static PlexMediaDataDTO ToDTO(this PlexMovieMediaData source) =>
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
