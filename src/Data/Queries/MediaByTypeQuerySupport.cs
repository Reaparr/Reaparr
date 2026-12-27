using FlexQuery.NET.Models;
using NaturalSort.Extension;
using Reaparr.Application.Contracts;

namespace Reaparr.Data;

internal readonly record struct MediaComparisonCandidate
{
    public required PlexMediaSlimDTO Item { get; init; }
    public required string SearchTitle { get; init; }
    public required int SortIndex { get; init; }
}

internal static class MediaByTypeQuerySupport
{
    private static readonly IReadOnlyDictionary<SortType, Func<PlexMediaSlimDTO, int>> _intSelectors = new Dictionary<
        SortType,
        Func<PlexMediaSlimDTO, int>
    >
    {
        [SortType.Year] = static item => item.Year,
        [SortType.Duration] = static item => item.Duration,
        [SortType.ComparisonState] = static item => item.ComparisonId,
        [SortType.VideoQuality] = item =>
            item.Qualities.Any() ? item.Qualities.Max(quality => quality.VideoQuality.ToId()) : 0,
        [SortType.AudioQuality] = item =>
            item.Qualities.Any() ? item.Qualities.Max(quality => (int)quality.AudioQuality) : 0,
    };

    private static readonly IReadOnlyDictionary<SortType, Func<PlexMediaSlimDTO, DateTime?>> _dateSelectors =
        new Dictionary<SortType, Func<PlexMediaSlimDTO, DateTime?>>
        {
            [SortType.AddedAt] = static item => item.AddedAt,
            [SortType.UpdatedAt] = static item => item.UpdatedAt,
        };

    internal static PagedMediaQueryResult CreateResponse(MediaQueryFilter filter) =>
        new()
        {
            QueryHash = filter.QueryHash,
            Page = Math.Max(filter.Parameters.Page ?? 1, 1),
            PageSize = filter.PageSize,
        };

    internal static bool SortsByComparison(this QueryOptions options)
    {
        var field = SortType.ComparisonState.ToSortValue();
        return options.Sort.Exists(sort => sort.Field == field);
    }

    internal static async Task<Result<List<MediaComparisonCandidate>>> LoadComparisonCandidatesAsync(
        IQueryable<MediaComparisonCandidate> query,
        ICommandExecutor executor,
        MediaQueryFilter filter,
        QueryOptions options,
        CancellationToken ct
    )
    {
        var candidates = await query.ToListAsync(ct);
        if (candidates.Count == 0)
            return Result.Ok(candidates);

        var projection = await executor.Send(
            new ApplyComparisonStateCommand(
                candidates.ConvertAll(static candidate => candidate.Item),
                filter.MediaType,
                filter.PlexLibraryId > 0 ? filter.PlexLibraryId : null
            ),
            ct
        );
        if (projection.IsCancelledOrFailed)
            return projection.ToResult<List<MediaComparisonCandidate>>().LogIfFailed();

        if (filter.ComparisonState is { } comparisonState)
            candidates.RemoveAll(candidate => candidate.Item.ComparisonId != comparisonState.ToComparisonId());

        if (!options.SortsByComparison())
            return Result.Ok(candidates);

        var sorts = options
            .Sort.Select(sort => new Sort(
                sort.Field.ToSortType(),
                sort.Descending ? SortDirection.Desc : SortDirection.Asc
            ))
            .ToArray();
        return Result.Ok(SortComparisonCandidates(candidates, sorts, filter.PlexLibraryId == 0));
    }

    internal static void SetComparisonSummary(
        PagedMediaQueryResult response,
        IReadOnlyList<MediaComparisonCandidate> candidates,
        SortType sortType
    )
    {
        response.TotalCount = candidates.Count;
        response.MediaSize = candidates.Sum(candidate => candidate.Item.MediaSize);
        response.TotalMediaSize = response.MediaSize;
        response.NavigationIndexes = MediaNavigationIndexBuilder.Build(
            candidates.Select(candidate =>
            {
                var item = candidate.Item;
                return new MediaNavigationIndexRow
                {
                    SearchTitle = candidate.SearchTitle,
                    Year = item.Year,
                    QualityValue = sortType switch
                    {
                        SortType.AudioQuality => _intSelectors[SortType.AudioQuality](item),
                        SortType.VideoQuality => item.Qualities.Max(quality => (int?)quality.VideoQuality),
                        _ => null,
                    },
                    Duration = item.Duration,
                    AddedAt = item.AddedAt,
                    UpdatedAt = item.UpdatedAt,
                    MediaSize = item.MediaSize,
                };
            }),
            sortType
        );
    }

    internal static List<PlexMediaSlimDTO> GetComparisonPage(
        List<MediaComparisonCandidate> candidates,
        PagedMediaQueryResult response
    ) =>
        response.PageSize == 0
            ? candidates.ConvertAll(static candidate => candidate.Item)
            : candidates
                .Skip((response.Page - 1) * response.PageSize)
                .Take(response.PageSize)
                .Select(candidate => candidate.Item)
                .ToList();

    internal static void SetComparisonPage(
        PagedMediaQueryResult response,
        List<PlexMediaSlimDTO> pageCandidates,
        (List<int> Roles, List<int> Countries, List<int> Genres) metadata,
        bool includeQuality
    )
    {
        response.Items = pageCandidates;
        response.Roles = metadata.Roles;
        response.Countries = metadata.Countries;
        response.Genres = metadata.Genres;
        if (includeQuality)
        {
            response.Qualities = pageCandidates
                .SelectMany(item => item.Qualities)
                .Select(quality => quality.VideoQuality.ToId())
                .Distinct()
                .Order()
                .ToList();
        }
        else
        {
            response.Qualities = [];
        }
    }

    private static List<MediaComparisonCandidate> SortComparisonCandidates(
        List<MediaComparisonCandidate> candidates,
        IReadOnlyList<Sort> requestedSort,
        bool allLibraries
    )
    {
        IEnumerable<MediaComparisonCandidate> ordered = candidates;
        foreach (var sort in requestedSort)
            ordered = ApplyComparisonOrder(ordered, sort, allLibraries);

        if (requestedSort.All(sort => sort.Field != SortType.Title))
        {
            if (allLibraries)
                ordered = ApplyOrder(
                    ordered,
                    static candidate => candidate.SearchTitle,
                    false,
                    StringComparison.OrdinalIgnoreCase.WithNaturalSort()
                );
            else
                ordered = ApplyOrder(ordered, static item => item.SortIndex, false);
        }

        return ApplyOrder(ordered, static candidate => candidate.Item.Id, false).ToList();
    }

    private static IEnumerable<MediaComparisonCandidate> ApplyComparisonOrder(
        IEnumerable<MediaComparisonCandidate> source,
        Sort sort,
        bool allLibraries
    )
    {
        var descending = sort.Direction == SortDirection.Desc;
        if (sort.Field == SortType.Title)
        {
            if (allLibraries)
                return ApplyOrder(
                    source,
                    static candidate => candidate.SearchTitle,
                    descending,
                    StringComparison.OrdinalIgnoreCase.WithNaturalSort()
                );

            return ApplyOrder(source, static item => item.SortIndex, descending);
        }

        if (_intSelectors.TryGetValue(sort.Field, out var intSelector))
            return ApplyOrder(source, candidate => intSelector(candidate.Item), descending);
        if (_dateSelectors.TryGetValue(sort.Field, out var dateSelector))
            return ApplyOrder(source, candidate => dateSelector(candidate.Item), descending);
        if (sort.Field == SortType.MediaSize)
            return ApplyOrder(source, static candidate => candidate.Item.MediaSize, descending);

        throw new ArgumentOutOfRangeException(nameof(sort), sort.Field, null);
    }

    private static IOrderedEnumerable<MediaComparisonCandidate> ApplyOrder<TKey>(
        IEnumerable<MediaComparisonCandidate> source,
        Func<MediaComparisonCandidate, TKey> selector,
        bool descending,
        IComparer<TKey>? comparer = null
    )
    {
        comparer ??= Comparer<TKey>.Default;
        if (source is IOrderedEnumerable<MediaComparisonCandidate> ordered)
            return descending ? ordered.ThenByDescending(selector, comparer) : ordered.ThenBy(selector, comparer);

        return descending ? source.OrderByDescending(selector, comparer) : source.OrderBy(selector, comparer);
    }
}
