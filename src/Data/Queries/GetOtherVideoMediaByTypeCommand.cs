using FlexQuery.NET;
using static Reaparr.Data.MediaByTypeQuerySupport;

namespace Reaparr.Data;

public sealed class GetOtherVideoMediaByTypeCommandValidator : AbstractValidator<GetOtherVideoMediaByTypeCommand>
{
    public GetOtherVideoMediaByTypeCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Filter)
            .NotNull()
            .ChildRules(filter =>
            {
                filter.RuleFor(x => x.MediaType).Equal(PlexMediaType.OtherVideos);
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

public sealed class GetOtherVideoMediaByTypeCommandHandler
    : ICommandHandler<GetOtherVideoMediaByTypeCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContext _dbContext;

    public GetOtherVideoMediaByTypeCommandHandler(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetOtherVideoMediaByTypeCommand command,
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

        var videoQuery = _dbContext
            .PlexOtherVideos.ApplyFilter(options)
            .WhereStreamLanguagesMatch(_dbContext, filter)
            .WhereSearchTitleContains(filter.SearchTerms)
            .ApplySort(options);
        response.TotalCount = await videoQuery.CountAsync(cancellationToken);
        response.MediaSize = await videoQuery.SumAsync(x => x.MediaSize, cancellationToken);
        response.TotalMediaSize = response.MediaSize;

        var sortType = options.Sort.Count == 0 ? SortType.Title : options.Sort[0].Field.ToSortType();
        var materialized = await videoQuery.ProjectOtherVideoNavigationIndexRows().ToListAsync(cancellationToken);
        response.NavigationIndexes = MediaNavigationIndexBuilder.Build(materialized, sortType);

        var pageCandidates = await videoQuery
            .ApplyPaging(options)
            .ProjectOtherVideoPage()
            .ToListAsync(cancellationToken);
        var pageMetadata = await LoadOtherVideoPageMetadataAsync(
            pageCandidates.Select(x => x.Id).ToHashSet(),
            cancellationToken
        );
        SetComparisonPage(response, pageCandidates, pageMetadata, includeQuality: true);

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

    private async Task<(List<int> Roles, List<int> Countries, List<int> Genres)> LoadOtherVideoPageMetadataAsync(
        HashSet<int> pageIds,
        CancellationToken cancellationToken
    )
    {
        var rows = await _dbContext.ToListInIdBatchesAsync(
            pageIds,
            (db, batch) => db.PlexOtherVideos.Where(x => batch.Contains(x.Id)).ProjectOtherVideoMetadataRows(),
            cancellationToken
        );

        return (
            rows.SelectMany(x => x.Roles).Distinct().Order().ToList(),
            rows.SelectMany(x => x.Countries).Distinct().Order().ToList(),
            rows.SelectMany(x => x.Genres).Distinct().Order().ToList()
        );
    }
}
