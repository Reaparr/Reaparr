using Reaparr.Application.Contracts;

namespace Reaparr.Data;

public static partial class PlexMediaQueryMapper
{
    internal static IQueryable<PlexMediaSlimDTO> ProjectTvShowPage(this IQueryable<PlexTvShow> source) =>
        source.ProjectTvShowComparisonCandidates().Select(x => x.Item);

    internal static IQueryable<MediaComparisonCandidate> ProjectTvShowComparisonCandidates(
        this IQueryable<PlexTvShow> source
    ) =>
        source.Select(x => new MediaComparisonCandidate
        {
            SearchTitle = x.SearchTitle,
            SortIndex = x.SortIndex,
            Item = new PlexMediaSlimDTO
            {
                Id = x.Id,
                PlexApiRatingKey = x.PlexApiRatingKey,
                PlexApiMetaDataKey = x.PlexApiMetaDataKey,
                Title = x.Title,
                SortIndex = 0, // CompleteAsync assigns the one-based page position, not the stored title rank above.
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
                Qualities = x
                    .Qualities.OrderBy(quality => quality.VideoQuality)
                    .Select(quality => new PlexMediaQualityDTO
                    {
                        VideoQuality = quality.VideoQuality,
                        MediaDataType = PlexMediaType.TvShow,
                        DataId = -1,
                        MediaId = -1,
                    })
                    .ToList(),
            },
        });

    public static IQueryable<MediaNavigationIndexRow> ProjectTvShowNavigationIndexRows(
        this IQueryable<PlexTvShow> source
    ) =>
        source.Select(x => new MediaNavigationIndexRow
        {
            SearchTitle = x.SearchTitle,
            Year = x.Year,
            QualityValue = (int?)x.VideoQuality,
            Duration = x.Duration,
            AddedAt = x.AddedAt,
            UpdatedAt = x.UpdatedAt,
            MediaSize = x.MediaSize,
        });

    internal static IQueryable<MediaMetadataProjectionRow> ProjectTvShowMetadataRows(
        this IQueryable<PlexTvShow> source
    ) =>
        source.Select(x => new MediaMetadataProjectionRow
        {
            Roles = x.Actors.Select(actor => actor.Id).ToList(),
            Countries = x.Countries.Select(country => country.Id).ToList(),
            Genres = x.Genres.Select(genre => genre.Id).ToList(),
        });
}
