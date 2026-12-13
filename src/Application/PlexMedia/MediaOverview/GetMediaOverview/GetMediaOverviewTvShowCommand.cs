using FlexQuery.NET;

namespace Reaparr.Application;

public sealed record GetMediaOverviewTvShowCommand(MediaQueryFilter Filter) : ICommand<Result<PagedMediaQueryResult>>;

public sealed class GetMediaOverviewTvShowCommandValidator : AbstractValidator<GetMediaOverviewTvShowCommand>
{
    public GetMediaOverviewTvShowCommandValidator()
    {
        RuleFor(x => x.Filter.MediaType).Equal(PlexMediaType.TvShow);
        RuleFor(x => x.Filter.Parameters.Sort)
            .Must((command, sort) => sort.IsSupportedSort(command.Filter.MediaType))
            .WithMessage("Sort fields must be supported media sort types.");
        RuleFor(x => x.Filter.Parameters.Page).GreaterThan(0).When(x => x.Filter.Parameters.Page.HasValue);
        RuleFor(x => x.Filter.Parameters.PageSize)
            .InclusiveBetween(1, MediaQueryFilter.MaximumPageSize)
            .When(x => x.Filter.Parameters.PageSize.HasValue);
        RuleFor(x => x.Filter.Parameters.Page)
            .Must(
                (x, page) =>
                    MediaOverviewSnapshotQueryExtensions.IsPageOffsetRepresentable(page, x.Filter.Parameters.PageSize)
            )
            .WithMessage("The requested page offset is too large.");
    }
}

public sealed class GetMediaOverviewTvShowCommandHandler
    : ICommandHandler<GetMediaOverviewTvShowCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ILogger _log;

    public GetMediaOverviewTvShowCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        ILogger log
    )
    {
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _log = log.ForContext<GetMediaOverviewTvShowCommandHandler>();
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetMediaOverviewTvShowCommand command,
        CancellationToken cancellationToken
    )
    {
        var filter = command.Filter;
        using var timing = new MediaOverviewTiming(_log, filter);
        var options = filter.Parameters.ToQueryOptions();
        var sort = options.ResolveSort();
        if (sort is null || filter.ComparisonState.HasValue)
        {
            var mediaResult = await _commandExecutor.Send(new GetTvShowMediaByTypeCommand(filter), cancellationToken);
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        using var context = await _dbContextFactory.CreateAsync();
        var allowedLibraryIds = await context.ResolveAllowedLibraryIdsAsync(filter, cancellationToken);
        timing.RecordPhase("ResolveLibraries");
        if (allowedLibraryIds.Count == 0)
        {
            return Result.Ok(
                new PagedMediaQueryResult
                {
                    QueryHash = filter.QueryHash,
                    Page = filter.Page,
                    PageSize = filter.PageSize,
                }
            );
        }

        if (
            !await context.MediaOverviewTvShowSnapshots.AnyAsync(
                x => allowedLibraryIds.Contains(x.PlexLibraryId),
                cancellationToken
            )
        )
        {
            timing.RecordPhase("SnapshotMissing");
            var mediaResult = await _commandExecutor.Send(new GetTvShowMediaByTypeCommand(filter), cancellationToken);
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        timing.RecordPhase("SnapshotExists");

        var candidates = context.PlexTvShows.ApplyFilter(options);
        var snapshots = context.MediaOverviewTvShowSnapshots.Where(snapshot =>
            allowedLibraryIds.Contains(snapshot.PlexLibraryId)
            && candidates.Any(tvShow => tvShow.Id == snapshot.PlexTvShowId)
        );
        var orderedSnapshots = ApplyOrder(snapshots, sort.Value.Field, sort.Value.Direction);
        var ids = await orderedSnapshots
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(x => x.PlexTvShowId)
            .ToListAsync(cancellationToken);
        timing.RecordPhase("PageIds");
        var aggregate = await snapshots
            .Join(
                context.PlexTvShows,
                snapshot => snapshot.PlexTvShowId,
                tvShow => tvShow.Id,
                (_, tvShow) => tvShow.MediaSize
            )
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), MediaSize = group.Sum() })
            .FirstOrDefaultAsync(cancellationToken);
        var totalCount = aggregate?.Count ?? 0;
        var mediaSize = aggregate?.MediaSize ?? 0;
        timing.RecordPhase("Aggregate");
        var items = await context
            .PlexTvShows.Where(x => ids.Contains(x.Id))
            .Select(x => new PlexMediaSlimDTO
            {
                Id = x.Id,
                Title = x.Title,
                SortIndex = 0, // CreatePageResultAsync assigns the one-based position after restoring page order.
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
                PlexApiRatingKey = x.PlexApiRatingKey,
                PlexApiMetaDataKey = x.PlexApiMetaDataKey,
                Qualities = new List<PlexMediaQualityDTO>(),
            })
            .ToListAsync(cancellationToken);
        var qualities = await context
            .PlexTvShowMediaQualities.Where(x => ids.Contains(x.PlexTvShowId))
            .OrderBy(x => x.VideoQuality)
            .Select(x => new PlexMediaQualityDTO
            {
                VideoQuality = x.VideoQuality,
                MediaDataType = PlexMediaType.TvShow,
                DataId = x.Id,
                MediaId = x.PlexTvShowId,
            })
            .ToListAsync(cancellationToken);
        var qualitiesByMediaId = qualities.ToLookup(x => x.MediaId);
        foreach (var item in items)
            item.Qualities.AddRange(qualitiesByMediaId[item.Id]);
        items = items.RestorePageOrder(ids);
        timing.RecordPhase("Items", items.Count);
        var comparisonResult = await _commandExecutor.Send(
            new ApplyComparisonStateCommand(
                items,
                filter.MediaType,
                filter.PlexLibraryId > 0 ? filter.PlexLibraryId : null
            ),
            cancellationToken
        );
        timing.RecordPhase("ApplyComparison");
        comparisonResult.LogIfFailed();

        var result = await context.CreatePageResultAsync(
            filter,
            options,
            allowedLibraryIds,
            items,
            totalCount,
            mediaSize,
            cancellationToken
        );
        result.NavigationIndexes = await BuildNavigationIndexesAsync(
            orderedSnapshots,
            context.PlexTvShows,
            sort.Value.Field,
            cancellationToken
        );
        timing.RecordPhase("Statistics");
        if (items.Count > 0)
        {
            var pageIds = items.Select(x => x.Id).AsEnumerable();
            var metadata = await context
                .PlexTvShowActors.Where(x => pageIds.Contains(x.PlexTvShowId))
                .Select(x => new { Type = 0, Id = x.PlexActorId })
                .Concat(
                    context
                        .PlexTvShowCountries.Where(x => pageIds.Contains(x.PlexTvShowId))
                        .Select(x => new { Type = 1, Id = x.CountryId })
                )
                .Concat(
                    context
                        .PlexTvShowGenres.Where(x => pageIds.Contains(x.PlexTvShowId))
                        .Select(x => new { Type = 2, Id = x.GenresId })
                )
                .Distinct()
                .ToListAsync(cancellationToken);
            result.Roles = metadata.Where(x => x.Type == 0).Select(x => x.Id).OrderBy(x => x).ToList();
            result.Countries = metadata.Where(x => x.Type == 1).Select(x => x.Id).OrderBy(x => x).ToList();
            result.Genres = metadata.Where(x => x.Type == 2).Select(x => x.Id).OrderBy(x => x).ToList();
        }
        result.Qualities = items
            .SelectMany(x => x.Qualities)
            .Select(x => x.VideoQuality.ToId())
            .Distinct()
            .OrderBy(x => x)
            .ToList();
        timing.RecordPhase("Metadata");
        return Result.Ok(result);
    }

    private static Task<List<MediaNavigationIndexDTO>> BuildNavigationIndexesAsync(
        IQueryable<MediaOverviewTvShowSnapshot> orderedSnapshots,
        IQueryable<PlexTvShow> tvShows,
        SortType sortType,
        CancellationToken cancellationToken
    )
    {
        var navigationRows = orderedSnapshots
            .Join(
                tvShows,
                snapshot => snapshot.PlexTvShowId,
                tvShow => tvShow.Id,
                (_, tvShow) =>
                    new MediaNavigationIndexRow
                    {
                        SearchTitle = tvShow.SearchTitle,
                        Year = tvShow.Year,
                        QualityValue = (int?)tvShow.VideoQuality,
                        Duration = tvShow.Duration,
                        AddedAt = tvShow.AddedAt,
                        UpdatedAt = tvShow.UpdatedAt,
                        MediaSize = tvShow.MediaSize,
                    }
            )
            .AsAsyncEnumerable();
        return MediaNavigationIndexBuilder.BuildAsync(navigationRows, sortType, cancellationToken);
    }

    private static IQueryable<MediaOverviewTvShowSnapshot> ApplyOrder(
        IQueryable<MediaOverviewTvShowSnapshot> query,
        SortType sortType,
        SortDirection direction
    ) =>
        sortType switch
        {
            SortType.Year => query.ApplyOrderBy(direction, x => x.YearRank),
            SortType.AddedAt => query.ApplyOrderBy(direction, x => x.AddedAtRank),
            SortType.UpdatedAt => query.ApplyOrderBy(direction, x => x.UpdatedAtRank),
            SortType.Duration => query.ApplyOrderBy(direction, x => x.DurationRank),
            SortType.MediaSize => query.ApplyOrderBy(direction, x => x.MediaSizeRank),
            SortType.VideoQuality => query.ApplyOrderBy(direction, x => x.QualityRank),
            _ => query.ApplyOrderBy(direction, x => x.TitleRank),
        };
}
