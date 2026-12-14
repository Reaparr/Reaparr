using FlexQuery.NET;
using Reaparr.Application.Contracts;
using static Reaparr.Data.MediaByTypeQuerySupport;

namespace Reaparr.Data;

public sealed class GetTvShowMediaByTypeCommandValidator : AbstractValidator<GetTvShowMediaByTypeCommand>
{
    public GetTvShowMediaByTypeCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Filter)
            .NotNull()
            .ChildRules(filter =>
            {
                filter.RuleFor(x => x.MediaType).Equal(PlexMediaType.TvShow);
                filter.RuleFor(x => x.ComparisonState).Null().When(x => !x.MediaType.SupportsComparison());
                filter
                    .RuleFor(x => x.ComparisonState)
                    .Must(x =>
                        x
                            is null
                                or PlexMediaComparisonState.NotCompared
                                or PlexMediaComparisonState.Pending
                                or PlexMediaComparisonState.Owned
                                or PlexMediaComparisonState.Missing
                                or PlexMediaComparisonState.Partial
                    )
                    .When(x => x.MediaType == PlexMediaType.MusicArtist);
                filter
                    .RuleFor(x => x.Parameters.Sort)
                    .Must((value, sort) => sort.IsSupportedSort(value.MediaType))
                    .WithMessage("Sort contains an unsupported field.");
            });
    }
}

public sealed class GetTvShowMediaByTypeCommandHandler
    : ICommandHandler<GetTvShowMediaByTypeCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetTvShowMediaByTypeCommandHandler(IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetTvShowMediaByTypeCommand command,
        CancellationToken cancellationToken
    )
    {
        var filter = command.Filter;
        var response = CreateResponse(filter);
        var (options, libraryIds, hasUserFilters) = await MediaQueryPreparation.PrepareAsync(
            _dbContext,
            filter,
            cancellationToken
        );
        if (libraryIds.Count == 0)
            return Result.Ok(response);

        var tvShowQuery = _dbContext.PlexTvShows.ApplyFilter(options).WhereStreamLanguagesMatch(_dbContext, filter);
        var sortType = options.Sort.Count == 0 ? SortType.Title : options.Sort[0].Field.ToSortType();
        if (options.Sort.Any(sort => sort.Field.ToSortType() == SortType.ComparisonState))
        {
            var candidatesResult = await LoadComparisonCandidatesAsync(
                tvShowQuery.ProjectTvShowComparisonCandidates(),
                _commandExecutor,
                filter,
                options,
                cancellationToken
            );
            if (candidatesResult.IsCancelledOrFailed)
                return candidatesResult.ToResult<PagedMediaQueryResult>();

            var candidates = candidatesResult.Value;
            SetComparisonSummary(response, candidates, sortType);
            foreach (var candidate in candidates)
            {
                response.SeasonCount += candidate.Item.ChildCount;
                response.EpisodeCount += candidate.Item.GrandChildCount;
            }

            var pageCandidates = GetComparisonPage(candidates, response);
            var pageMetadata = await LoadTvShowPageMetadataAsync(
                pageCandidates.Select(x => x.Id).ToHashSet(),
                cancellationToken
            );
            SetComparisonPage(response, pageCandidates, pageMetadata, includeQuality: true);
        }
        else
        {
            var sortedTvShowQuery = tvShowQuery.ApplySort(options);
            if (filter.ComparisonState.HasValue)
            {
                var candidatesResult = await LoadComparisonCandidatesAsync(
                    sortedTvShowQuery.ProjectTvShowComparisonCandidates(),
                    _commandExecutor,
                    filter,
                    options,
                    cancellationToken
                );
                if (candidatesResult.IsCancelledOrFailed)
                    return candidatesResult.ToResult<PagedMediaQueryResult>();

                var candidates = candidatesResult.Value;
                response.TotalCount = candidates.Count;
                foreach (var candidate in candidates)
                {
                    response.SeasonCount += candidate.Item.ChildCount;
                    response.EpisodeCount += candidate.Item.GrandChildCount;
                }

                response.MediaSize = candidates.Sum(x => x.Item.MediaSize);
                response.TotalMediaSize = response.MediaSize;

                var filteredIds = candidates.Select(x => x.Item.Id).ToHashSet();
                var materialized = await sortedTvShowQuery
                    .Where(x => filteredIds.Contains(x.Id))
                    .ProjectTvShowNavigationIndexRows()
                    .ToListAsync(cancellationToken);
                response.NavigationIndexes = MediaNavigationIndexBuilder.Build(materialized, sortType);

                var pageCandidates = GetComparisonPage(candidates, response);
                var pageMetadata = await LoadTvShowPageMetadataAsync(
                    pageCandidates.Select(x => x.Id).ToHashSet(),
                    cancellationToken
                );
                SetComparisonPage(response, pageCandidates, pageMetadata, includeQuality: true);
            }
            else
            {
                var aggregate = await tvShowQuery
                    .GroupBy(_ => 1)
                    .Select(group => new
                    {
                        Count = group.Count(),
                        MediaSize = group.Sum(show => show.MediaSize),
                        Seasons = group.Sum(show => show.ChildCount),
                        Episodes = group.Sum(show => show.GrandChildCount),
                    })
                    .FirstOrDefaultAsync(cancellationToken);
                response.TotalCount = aggregate?.Count ?? 0;
                response.SeasonCount = aggregate?.Seasons ?? 0;
                response.EpisodeCount = aggregate?.Episodes ?? 0;
                response.MediaSize = aggregate?.MediaSize ?? 0;
                response.TotalMediaSize = response.MediaSize;

                var materialized = await sortedTvShowQuery
                    .ProjectTvShowNavigationIndexRows()
                    .ToListAsync(cancellationToken);
                response.NavigationIndexes = MediaNavigationIndexBuilder.Build(materialized, sortType);

                var pageCandidates = await sortedTvShowQuery
                    .ApplyPaging(options)
                    .ProjectTvShowPage()
                    .ToListAsync(cancellationToken);
                Result ret;
                if (pageCandidates.Count == 0)
                    ret = Result.Ok();
                else
                {
                    ret = await _commandExecutor.Send(
                        new ApplyComparisonStateCommand(
                            pageCandidates,
                            filter.MediaType,
                            filter.PlexLibraryId > 0 ? filter.PlexLibraryId : null
                        ),
                        cancellationToken
                    );
                }

                var comparisonResult = ret;
                if (comparisonResult.IsCancelledOrFailed)
                    return comparisonResult.ToResult<PagedMediaQueryResult>();

                var pageMetadata = await LoadTvShowPageMetadataAsync(
                    pageCandidates.Select(x => x.Id).ToHashSet(),
                    cancellationToken
                );
                SetComparisonPage(response, pageCandidates, pageMetadata, includeQuality: true);
            }
        }

        await MediaQueryResponse.CompleteAsync(
            _dbContext,
            response,
            filter,
            libraryIds,
            hasUserFilters,
            cancellationToken
        );
        return Result.Ok(response);
    }

    private async Task<(List<int> Roles, List<int> Countries, List<int> Genres)> LoadTvShowPageMetadataAsync(
        HashSet<int> pageIds,
        CancellationToken cancellationToken
    )
    {
        var rows = await _dbContext
            .PlexTvShows.Where(x => pageIds.Contains(x.Id))
            .ProjectTvShowMetadataRows()
            .ToListAsync(cancellationToken);

        return (
            rows.SelectMany(x => x.Roles).Distinct().Order().ToList(),
            rows.SelectMany(x => x.Countries).Distinct().Order().ToList(),
            rows.SelectMany(x => x.Genres).Distinct().Order().ToList()
        );
    }
}
