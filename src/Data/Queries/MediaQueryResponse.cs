namespace Reaparr.Data;

internal static class MediaQueryResponse
{
    internal static async Task CompleteAsync(
        IReaparrDbContext dbContext,
        PagedMediaQueryResult response,
        MediaQueryFilter filter,
        List<int> libraryIds,
        bool hasUserFilters,
        CancellationToken ct
    )
    {
        var offset = response.PageSize > 0 ? (response.Page - 1) * response.PageSize : 0;
        for (var index = 0; index < response.Items.Count; index++)
            response.Items[index].SortIndex = offset + index + 1;

        var totals = await dbContext
            .PlexLibraries.Where(library => libraryIds.Contains(library.Id))
            .GetMediaTotalsAsync(ct);
        response.TotalMovieCount =
            filter.MediaType == PlexMediaType.Movie ? response.TotalCount : checked((int)totals.Movies);
        response.TotalTvShowCount =
            filter.MediaType == PlexMediaType.TvShow ? response.TotalCount : checked((int)totals.Shows);
        response.TotalSeasonCount = checked((int)totals.Seasons);
        response.TotalEpisodeCount = checked((int)totals.Episodes);
        response.MovieCount = filter.MediaType == PlexMediaType.Movie ? response.TotalCount : 0;
        response.TvShowCount = filter.MediaType == PlexMediaType.TvShow ? response.TotalCount : 0;
        response.MediaCount = response.TotalCount;
        if (filter.MediaType == PlexMediaType.TvShow && !hasUserFilters)
        {
            response.SeasonCount = response.TotalSeasonCount;
            response.EpisodeCount = response.TotalEpisodeCount;
        }
    }
}
