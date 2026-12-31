namespace Reaparr.Application;

public static partial class PlexMediaDTOMapper
{
    public static PlexMediaDTO ToDTO(this PlexTvShow plexTvShow)
    {
        var dto = plexTvShow.ToDTOMapper();
        dto.Children = plexTvShow.Seasons.Select(season => season.ToDTO()).ToList();
        return dto;
    }

    private static PlexMediaDTO ToDTOMapper(this PlexTvShow source) =>
        new()
        {
            Id = source.Id,
            ParentId = null,
            TvShowId = source.Id,
            TvShowSeasonId = default,
            MediaData = [],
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
            HasThumb = source.HasThumb,
            Qualities = source.Qualities.ToDTO(),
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
}
