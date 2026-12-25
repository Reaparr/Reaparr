namespace Reaparr.Application.Contracts;

public static class PlexMediaSlimDTOMapper
{
    #region PlexMovie

    public static PlexMediaSlimDTO ToSlimDTO(this PlexMovie source) =>
        new()
        {
            Id = source.Id,
            Title = source.Title,
            SortIndex = source.SortIndex,
            Year = source.Year,
            Duration = source.Duration,
            MediaSize = source.MediaSize,
            ChildCount = source.ChildCount,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            PlexLibraryId = source.PlexLibraryId,
            PlexServerId = source.PlexServerId,
            Type = source.Type,
            HasThumb = source.HasThumb,
            GrandChildCount = 0,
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
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
        };

    public static IQueryable<PlexMediaSlimDTO> ProjectToMediaSlimDTO(this IQueryable<PlexMovie> source) =>
        source.Select(x => new PlexMediaSlimDTO
        {
            Id = x.Id,
            Title = x.Title,
            SortIndex = x.SortIndex,
            Year = x.Year,
            Duration = x.Duration,
            MediaSize = x.MediaSize,
            ChildCount = x.ChildCount,
            GrandChildCount = 0,
            AddedAt = x.AddedAt,
            UpdatedAt = x.UpdatedAt,
            PlexLibraryId = x.PlexLibraryId,
            PlexServerId = x.PlexServerId,
            Type = PlexMediaType.Movie,
            HasThumb = x.HasThumb,
            PlexApiRatingKey = x.PlexApiRatingKey,
            PlexApiMetaDataKey = x.PlexApiMetaDataKey,
            Qualities = x
                .MediaDataList.OrderBy(data => data.VideoQuality)
                .Select(data => new PlexMediaQualityDTO
                {
                    VideoQuality = data.VideoQuality,
                    MediaDataType = PlexMediaType.Movie,
                    DataId = data.Id,
                    MediaId = data.PlexMovieId,
                })
                .ToList(),
        });

    #endregion

    #region PlexTvShow

    public static IQueryable<PlexMediaSlimDTO> ProjectToMediaSlimDTO(this IQueryable<PlexTvShow> source) =>
        source.Select(x => new PlexMediaSlimDTO
        {
            Id = x.Id,
            Title = x.Title,
            SortIndex = x.SortIndex,
            Year = x.Year,
            Duration = x.Duration,
            MediaSize = x.MediaSize,
            ChildCount = x.ChildCount,
            GrandChildCount = x.GrandChildCount,
            AddedAt = x.AddedAt,
            UpdatedAt = x.UpdatedAt,
            PlexLibraryId = x.PlexLibraryId,
            PlexServerId = x.PlexServerId,
            Type = PlexMediaType.TvShow,
            HasThumb = x.HasThumb,
            PlexApiRatingKey = x.PlexApiRatingKey,
            PlexApiMetaDataKey = x.PlexApiMetaDataKey,
            Qualities = x
                .Qualities.Select(q => new PlexMediaQualityDTO
                {
                    VideoQuality = q.VideoQuality,
                    MediaDataType = PlexMediaType.TvShow,
                    DataId = q.Id,
                    MediaId = x.Id,
                })
                .ToList(),
        });

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexTvShow source) =>
        new()
        {
            Id = source.Id,
            Title = source.Title,
            SortIndex = source.SortIndex,
            Year = source.Year,
            Duration = source.Duration,
            MediaSize = source.MediaSize,
            ChildCount = source.ChildCount,
            GrandChildCount = source.GrandChildCount,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            PlexLibraryId = source.PlexLibraryId,
            PlexServerId = source.PlexServerId,
            Type = source.Type,
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
            HasThumb = source.HasThumb,
            Qualities = source.Qualities.ToDTO(),
        };

    #endregion

    #region PlexEpisode

    public static PlexMediaSlimDTO ToSlimDTO(this PlexTvShowEpisode source) =>
        new()
        {
            Id = source.Id,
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
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
            Qualities = source.MediaDataList.ToPlexMediaQuality(),
        };

    #endregion

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexMusicArtist source) =>
        Map(source, source.Albums.Sum(x => x.ChildCount), source.Qualities.ToDTO());

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexMusicAlbum source) =>
        Map(source, 0, source.Qualities.ToDTO());

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexMusicTrack source) => Map(source, 0, []);

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexPhotoMediaData source) =>
        new()
        {
            Id = source.Id,
            Title = source.Title,
            SortIndex = 0,
            Year = 0,
            Duration = source.Duration ?? 0,
            MediaSize = source.Size,
            ChildCount = 0,
            GrandChildCount = 0,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            PlexLibraryId = source.PlexLibraryId,
            PlexServerId = source.PlexServerId,
            Type = PlexMediaType.PhotoImage,
            HasThumb = source.HasThumb,
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiRatingKey,
            Qualities = [],
        };

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexOtherVideo source) =>
        Map(
            source,
            0,
            source
                .MediaDataList.SortByQuality()
                .Select(x => new PlexMediaQualityDTO
                {
                    VideoQuality = x.VideoQuality,
                    MediaDataType = x.Type,
                    DataId = x.Id,
                    MediaId = source.Id,
                })
                .ToList()
        );

    public static IQueryable<PlexMediaSlimDTO> ProjectToMediaSlimDTO(this IQueryable<PlexPhotoMediaData> source) =>
        source.Select(x => new PlexMediaSlimDTO
        {
            Id = x.Id,
            Title = x.Title,
            SortIndex = 0,
            Year = 0,
            Duration = x.Duration ?? 0,
            MediaSize = x.Size,
            ChildCount = 0,
            GrandChildCount = 0,
            AddedAt = x.AddedAt,
            UpdatedAt = x.UpdatedAt,
            PlexLibraryId = x.PlexLibraryId,
            PlexServerId = x.PlexServerId,
            Type = PlexMediaType.PhotoImage,
            HasThumb = x.HasThumb,
            PlexApiRatingKey = x.PlexApiRatingKey,
            PlexApiMetaDataKey = x.PlexApiRatingKey,
            Qualities = new List<PlexMediaQualityDTO>(),
        });

    public static PlexMediaSlimDTO ToSlimDTOMapper(this PlexPhotoAlbum source) =>
        new()
        {
            Id = source.Id,
            Title = source.Title,
            SortIndex = 0,
            Year = 0,
            Duration = source.Memberships.Sum(x => x.PlexPhotoMediaData?.Duration ?? 0),
            MediaSize = source.Memberships.Sum(x => x.PlexPhotoMediaData?.Size ?? 0),
            ChildCount = source.Memberships.Count,
            GrandChildCount = 0,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            PlexLibraryId = source.PlexLibraryId,
            PlexServerId = source.PlexServerId,
            Type = PlexMediaType.PhotoAlbum,
            HasThumb = source.HasThumb,
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiRatingKey,
            Qualities = [],
        };

    public static IQueryable<PlexMediaSlimDTO> ProjectToMediaSlimDTO(this IQueryable<PlexPhotoAlbum> source) =>
        source.Select(x => new PlexMediaSlimDTO
        {
            Id = x.Id,
            Title = x.Title,
            SortIndex = 0, // The overview assigns the one-based position after sorting and paging.
            Year = 0,
            Duration = x
                .Memberships.Where(edge =>
                    edge.PlexPhotoMediaData!.PlexLibraryId == x.PlexLibraryId
                    && edge.PlexPhotoMediaData.PlexServerId == x.PlexServerId
                )
                .Sum(edge => edge.PlexPhotoMediaData!.Duration ?? 0),
            MediaSize = x
                .Memberships.Where(edge =>
                    edge.PlexPhotoMediaData!.PlexLibraryId == x.PlexLibraryId
                    && edge.PlexPhotoMediaData.PlexServerId == x.PlexServerId
                )
                .Sum(edge => edge.PlexPhotoMediaData!.Size),
            ChildCount = x.Memberships.Count(edge =>
                edge.PlexPhotoMediaData!.PlexLibraryId == x.PlexLibraryId
                && edge.PlexPhotoMediaData.PlexServerId == x.PlexServerId
            ),
            GrandChildCount = 0,
            AddedAt = x.AddedAt,
            UpdatedAt = x.UpdatedAt,
            PlexLibraryId = x.PlexLibraryId,
            PlexServerId = x.PlexServerId,
            Type = PlexMediaType.PhotoAlbum,
            HasThumb = x.HasThumb,
            PlexApiRatingKey = x.PlexApiRatingKey,
            PlexApiMetaDataKey = x.PlexApiRatingKey,
            Qualities = new List<PlexMediaQualityDTO>(),
        });

    private static PlexMediaSlimDTO Map(
        BasePlexMedia source,
        int grandChildCount,
        List<PlexMediaQualityDTO> qualities
    ) =>
        new()
        {
            Id = source.Id,
            PlexApiRatingKey = source.PlexApiRatingKey,
            PlexApiMetaDataKey = source.PlexApiMetaDataKey,
            Title = source.Title,
            SortIndex = source.SortIndex,
            Year = source switch
            {
                PlexMusicAlbum album => album.Year,
                PlexOtherVideo video => video.Year,
                _ => 0,
            },
            Duration = source.Duration,
            MediaSize = source.MediaSize,
            ChildCount = source.ChildCount,
            GrandChildCount = grandChildCount,
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            PlexLibraryId = source.PlexLibraryId,
            PlexServerId = source.PlexServerId,
            Type = source.Type,
            HasThumb = source.HasThumb,
            Qualities = qualities,
        };
}
