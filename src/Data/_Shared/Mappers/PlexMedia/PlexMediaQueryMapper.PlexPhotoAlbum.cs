namespace Reaparr.Data;

public static partial class PlexMediaQueryMapper
{
    internal static IQueryable<MediaNavigationIndexRow> ProjectNavigationIndexRows(
        this IQueryable<PlexPhotoAlbum> source
    ) =>
        source.Select(x => new MediaNavigationIndexRow
        {
            SearchTitle = x.SearchTitle,
            Year = null,
            QualityValue = null,
            Duration = x.Memberships.Sum(edge => edge.PlexPhotoMediaData!.Duration ?? 0),
            AddedAt = x.AddedAt,
            UpdatedAt = x.UpdatedAt,
            MediaSize = x.Memberships.Sum(edge => edge.PlexPhotoMediaData!.Size),
        });
}
