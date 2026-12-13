using Reaparr.Application.Contracts;

namespace Reaparr.Data;

public static partial class PlexMediaQueryMapper
{
    internal static IQueryable<PlexMediaSlimDTO> ProjectMusicArtistPage(this IQueryable<PlexMusicArtist> source) =>
        source.ProjectMusicArtistComparisonCandidates().Select(x => x.Item);

    internal static IQueryable<MediaComparisonCandidate> ProjectMusicArtistComparisonCandidates(
        this IQueryable<PlexMusicArtist> source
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
                Year = 0,
                Duration = x.Duration,
                MediaSize = x.MediaSize,
                ChildCount = x.ChildCount,
                GrandChildCount = x.Albums.Sum(album => album.ChildCount),
                AddedAt = x.AddedAt,
                UpdatedAt = x.UpdatedAt,
                PlexLibraryId = x.PlexLibraryId,
                PlexServerId = x.PlexServerId,
                Type = PlexMediaType.MusicArtist,
                HasThumb = x.HasThumb,
                Qualities = x
                    .Qualities.OrderBy(quality => quality.Id)
                    .Select(quality => new PlexMediaQualityDTO
                    {
                        VideoQuality = VideoQuality.None,
                        AudioQuality = quality.AudioQuality,
                        MediaDataType = PlexMediaType.MusicArtist,
                        DataId = -1,
                        MediaId = quality.PlexMusicArtistId,
                    })
                    .ToList(),
            },
        });

    internal static IQueryable<MediaMetadataProjectionRow> ProjectMusicArtistMetadataRows(
        this IQueryable<PlexMusicArtist> source
    ) =>
        source.Select(x => new MediaMetadataProjectionRow
        {
            Roles = x.Actors.Select(actor => actor.Id).ToList(),
            Countries = x.Countries.Select(country => country.Id).ToList(),
            Genres = x.Genres.Select(genre => genre.Id).ToList(),
        });
}
