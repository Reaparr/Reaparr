namespace Reaparr.Data.Contracts;

/// <summary>
/// Search-term filtering for the media-overview read path, applied outside the FlexQuery DSL.
/// </summary>
public static class PlexMediaSearchExtensions
{
    /// <summary>
    /// Restricts the query to rows whose search title contains every supplied search term.
    /// Returns the original query when no terms are supplied.
    /// </summary>
    public static IQueryable<TEntity> WhereSearchTitleContains<TEntity>(
        this IQueryable<TEntity> source,
        IReadOnlyList<string> searchTerms
    )
        where TEntity : BasePlexMedia
    {
        foreach (var term in searchTerms)
            source = source.Where(item => item.SearchTitle.Contains(term));

        return source;
    }

    public static IQueryable<PlexPhotoAlbum> WhereSearchTitleContains(
        this IQueryable<PlexPhotoAlbum> source,
        IReadOnlyList<string> searchTerms
    )
    {
        foreach (var term in searchTerms)
            source = source.Where(album => album.SearchTitle.Contains(term));

        return source;
    }
}
