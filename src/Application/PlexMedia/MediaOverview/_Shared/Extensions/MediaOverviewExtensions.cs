using FlexQuery.NET.Models;
using FlexQuery.NET.Models.Paging;

namespace Reaparr.Application;

internal static class MediaOverviewExtensions
{
    public static Sort? ResolveSort(this QueryOptions options)
    {
        if (options.Sort.Count == 0)
            return new Sort(SortType.Title, SortDirection.Asc);

        if (options.Sort.Count != 1)
            return null;

        var sort = options.Sort[0];
        var sortType = sort.Field.ToSortType();
        return sortType is not SortType.ComparisonState
            ? new Sort(sortType, sort.Descending ? SortDirection.Desc : SortDirection.Asc)
            : null;
    }

    public static QueryOptions BuildSortOptions(
        Sort sort,
        string titleField,
        string idField,
        string? mediaSizeField = null
    )
    {
        var field = sort.Field switch
        {
            SortType.Title => titleField,
            SortType.MediaSize when mediaSizeField is not null => mediaSizeField,
            SortType.MediaSize => throw new ArgumentOutOfRangeException(nameof(mediaSizeField)),
            _ => sort.Field.ToSortValue(),
        };
        var options = new QueryOptions();
        options.Sort.Add(new SortNode { Field = field, Descending = sort.Direction == SortDirection.Desc });
        options.Sort.Add(new SortNode { Field = idField, Descending = sort.Direction == SortDirection.Desc });
        return options;
    }

    public static async Task<IReadOnlyCollection<int>> ResolveAllowedLibraryIdsAsync(
        this IReaparrDbContext context,
        MediaQueryFilter filter,
        CancellationToken cancellationToken
    ) => await context.ResolveAllowedLibraryIdsAsync(filter, filter.MediaType, cancellationToken);

    public static async Task<IReadOnlyCollection<int>> ResolveAllowedLibraryIdsAsync(
        this IReaparrDbContext context,
        MediaQueryFilter filter,
        PlexMediaType libraryType,
        CancellationToken cancellationToken
    )
    {
        if (filter.PlexLibraryId > 0)
        {
            return await context
                .PlexLibraries.IgnoreIsEnabledFilter()
                .Where(x =>
                    x.Id == filter.PlexLibraryId && x.IsEnabled && x.PlexServer!.IsEnabled && x.Type == libraryType
                )
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        var libraries = context.PlexLibraries.Where(x =>
            x.Type == libraryType
            && (!context.PlexAccounts.Any() || (x.PlexServer!.PlexAccountServers.Any() && x.PlexAccountLibraries.Any()))
        );
        if (filter.FilterOwnedMedia)
            libraries = libraries.WhereIsNotOwned();
        if (filter.FilterOfflineMedia)
            libraries = libraries.Where(x =>
                context.PlexServerStatuses.Any(status => status.PlexServerId == x.PlexServerId && status.IsSuccessful)
            );
        return await libraries.Select(x => x.Id).ToListAsync(cancellationToken);
    }

    public static List<PlexMediaSlimDTO> RestorePageOrder(
        this IEnumerable<PlexMediaSlimDTO> items,
        IReadOnlyList<int> ids
    )
    {
        var order = ids.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        return items.OrderBy(x => order[x.Id]).ToList();
    }

    public static async Task<PagedMediaQueryResult> CreatePageResultAsync(
        this IReaparrDbContext context,
        MediaQueryFilter filter,
        QueryOptions options,
        IReadOnlyCollection<int> allowedLibraryIds,
        List<PlexMediaSlimDTO> items,
        int totalCount,
        long mediaSize,
        CancellationToken cancellationToken,
        (int Seasons, int Episodes) matchingTvCounts = default
    )
    {
        var totals = await context
            .PlexLibraries.Where(x => allowedLibraryIds.Contains(x.Id))
            .GetMediaTotalsAsync(cancellationToken);
        var hasUserFilters =
            options.Filter is not null
            || filter.SearchTerms.Count > 0
            || filter.ComparisonState.HasValue
            || filter.HasLanguageFilter;
        var totalSeasonCount = checked((int)totals.Seasons);
        var totalEpisodeCount = checked((int)totals.Episodes);
        var result = new PagedMediaQueryResult
        {
            QueryHash = filter.QueryHash,
            Page = filter.Page,
            PageSize = filter.PageSize,
            TotalCount = totalCount,
            MediaCount = totalCount,
            MovieCount = filter.MediaType == PlexMediaType.Movie ? totalCount : 0,
            TvShowCount = filter.MediaType == PlexMediaType.TvShow ? totalCount : 0,
            SeasonCount =
                filter.MediaType == PlexMediaType.TvShow
                    ? (hasUserFilters ? matchingTvCounts.Seasons : totalSeasonCount)
                    : 0,
            EpisodeCount =
                filter.MediaType == PlexMediaType.TvShow
                    ? (hasUserFilters ? matchingTvCounts.Episodes : totalEpisodeCount)
                    : 0,
            TotalMovieCount = filter.MediaType == PlexMediaType.Movie ? totalCount : checked((int)totals.Movies),
            TotalTvShowCount = filter.MediaType == PlexMediaType.TvShow ? totalCount : checked((int)totals.Shows),
            TotalSeasonCount = totalSeasonCount,
            TotalEpisodeCount = totalEpisodeCount,
            MediaSize = mediaSize,
            TotalMediaSize = mediaSize,
            Items = items,
        };

        for (var index = 0; index < result.Items.Count; index++)
            result.Items[index].SortIndex = ((filter.Page - 1) * filter.PageSize) + index + 1;

        return result;
    }
}
