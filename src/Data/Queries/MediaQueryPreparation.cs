using FlexQuery.NET;
using FlexQuery.NET.Constants;
using FlexQuery.NET.Models;
using FlexQuery.NET.Models.Filters;
using FlexQuery.NET.Models.Paging;

namespace Reaparr.Data;

internal static class MediaQueryPreparation
{
    internal static async Task<(QueryOptions Options, List<int> LibraryIds, bool HasUserFilters)> PrepareAsync(
        IReaparrDbContext dbContext,
        MediaQueryFilter filter,
        CancellationToken ct
    )
    {
        var libraryIds = await ResolveAllowedLibraryIdsAsync(dbContext, filter, ct);
        if (libraryIds.Count == 0)
            return (new QueryOptions(), libraryIds, false);

        var options = filter.Parameters.ToQueryOptions();
        options.Paging.Disabled = filter.PageSize == 0;
        options.Paging.PageSize = filter.PageSize;
        var hasUserFilters =
            options.HasFiltersApplied()
            || filter.SearchTerms.Count > 0
            || filter.ComparisonState.HasValue
            || filter.HasLanguageFilter;
        ApplyLibraryScope(options, libraryIds);
        foreach (var sort in options.Sort)
            sort.Field = sort.Field.ToSortType().ToSortValue();

        if (options.Sort.Count == 0)
            options.Sort.Add(new SortNode { Field = SortType.Title.ToSortValue(), Descending = false });

        if (filter.PlexLibraryId == 0)
            foreach (var sort in options.Sort)
                if (sort.Field == SortType.Title.ToSortValue())
                    sort.Field = nameof(BasePlexMedia.SearchTitle);

        // Descending snapshot reads reverse the entire rank, including its media-ID tie-breaker.
        if (
            options.Sort.Count == 1
            && options.Sort[0].Field.ToSortType() is not (SortType.ComparisonState or SortType.AudioQuality)
        )
            options.Sort.Add(new SortNode { Field = nameof(BaseEntity.Id), Descending = options.Sort[0].Descending });
        else if (filter.MediaType == PlexMediaType.PhotoAlbum)
            options.Sort.Add(new SortNode { Field = nameof(PlexPhotoAlbum.Id), Descending = false });

        return (options, libraryIds, hasUserFilters);
    }

    private static async Task<List<int>> ResolveAllowedLibraryIdsAsync(
        IReaparrDbContext dbContext,
        MediaQueryFilter filter,
        CancellationToken ct
    )
    {
        // Explicit browsing requires an enabled library and server but preserves existing access semantics.
        if (filter.PlexLibraryId > 0)
        {
            return await dbContext
                .PlexLibraries.IgnoreIsEnabledFilter()
                .Where(x => x.Id == filter.PlexLibraryId && x.IsEnabled && x.PlexServer!.IsEnabled)
                .Select(x => x.Id)
                .ToListAsync(ct);
        }

        var hasAccounts = await dbContext.PlexAccounts.AnyAsync(ct);
        var servers = dbContext.PlexServers.Where(server => !hasAccounts || server.PlexAccountServers.Any());
        if (filter.FilterOfflineMedia)
            servers = servers.Where(server =>
                dbContext.PlexServerStatuses.Any(status => status.PlexServerId == server.Id && status.IsSuccessful)
            );

        var libraryIds = await servers
            .SelectMany(server => server.PlexLibraries)
            .Where(library => !hasAccounts || library.PlexAccountLibraries.Any())
            .Select(library => library.Id)
            .ToListAsync(ct);

        if (filter.FilterOwnedMedia)
        {
            var ownedLibraryIds = await dbContext
                .PlexLibraries.WhereIsOwned()
                .Select(library => library.Id)
                .ToListAsync(ct);
            libraryIds.RemoveAll(ownedLibraryIds.Contains);
        }

        return libraryIds;
    }

    /// <summary>Restricts query filters to the permitted Plex library scope.</summary>
    private static void ApplyLibraryScope(QueryOptions options, List<int> libraryIds)
    {
        var scopeFilter = new FilterGroup
        {
            Logic = LogicOperator.And,
            Filters =
            [
                new FilterCondition
                {
                    Field = nameof(BasePlexMedia.PlexLibraryId),
                    Operator = libraryIds.Count == 1 ? FilterOperators.Equal : FilterOperators.In,
                    Value = libraryIds.Count == 1 ? libraryIds[0].ToString() : string.Join(',', libraryIds),
                },
            ],
        };
        options.Filter = options.Filter is null
            ? scopeFilter
            : new FilterGroup { Logic = LogicOperator.And, Groups = [options.Filter, scopeFilter] };
    }
}
