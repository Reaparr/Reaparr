using FlexQuery.NET;

namespace Reaparr.Application;

public sealed record GetMediaOverviewPhotoCommand(MediaQueryFilter Filter) : ICommand<Result<PagedMediaQueryResult>>;

public sealed class GetMediaOverviewPhotoCommandValidator : AbstractValidator<GetMediaOverviewPhotoCommand>
{
    public GetMediaOverviewPhotoCommandValidator()
    {
        RuleFor(x => x.Filter.MediaType).Equal(PlexMediaType.PhotoAlbum);
        RuleFor(x => x.Filter.ComparisonState).Null();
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

public sealed class GetMediaOverviewPhotoCommandHandler
    : ICommandHandler<GetMediaOverviewPhotoCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ILogger _log;

    public GetMediaOverviewPhotoCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        ILogger log
    )
    {
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _log = log.ForContext<GetMediaOverviewPhotoCommandHandler>();
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetMediaOverviewPhotoCommand command,
        CancellationToken cancellationToken
    )
    {
        var stopwatch = Stopwatch.StartNew();
        var filter = command.Filter;
        var options = filter.Parameters.ToQueryOptions();
        var sort = options.ResolveSort();
        if (sort is null)
        {
            var mediaResult = await _commandExecutor.Send(
                new GetPhotoAlbumMediaByTypeCommand(filter),
                cancellationToken
            );
            LogPhase(filter, "CanonicalFallback", stopwatch.Elapsed, 0);
            return mediaResult.LogIfFailed();
        }

        using var context = await _dbContextFactory.CreateAsync();
        var allowedLibraryIds = await context.ResolveAllowedLibraryIdsAsync(filter, cancellationToken);
        LogPhase(filter, "ResolveLibraries", stopwatch.Elapsed, allowedLibraryIds.Count);
        stopwatch.Restart();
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
            !await context.MediaOverviewPhotoAlbumSnapshots.AnyAsync(
                x => allowedLibraryIds.Contains(x.PlexLibraryId),
                cancellationToken
            )
        )
        {
            LogPhase(filter, "SnapshotMissing", stopwatch.Elapsed, 0);
            var mediaResult = await _commandExecutor.Send(
                new GetPhotoAlbumMediaByTypeCommand(filter),
                cancellationToken
            );
            return mediaResult.LogIfFailed();
        }

        LogPhase(filter, "SnapshotExists", stopwatch.Elapsed, 1);
        stopwatch.Restart();

        var candidates = context.PlexPhotoAlbums.ProjectToMediaSlimDTO().ApplyFilter(options);
        var snapshots = context.MediaOverviewPhotoAlbumSnapshots.Where(snapshot =>
            allowedLibraryIds.Contains(snapshot.PlexLibraryId)
            && candidates.Any(photoAlbum => photoAlbum.Id == snapshot.PlexPhotoAlbumId)
        );
        var orderedSnapshots = snapshots.ApplyRankOrder(sort.Value);
        var ids = await orderedSnapshots
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(x => x.PlexPhotoAlbumId)
            .ToListAsync(cancellationToken);
        LogPhase(filter, "PageIds", stopwatch.Elapsed, ids.Count);
        stopwatch.Restart();
        var totalCount = await snapshots.CountAsync(cancellationToken);
        // Assets may belong to several matching albums; count each physical asset only once.
        var memberships = context.PlexPhotoAlbumMemberships;
        var mediaSize = await context
            .PlexPhotoMediaData.Where(asset =>
                memberships.Any(membership =>
                    membership.PlexPhotoMediaDataId == asset.Id
                    && snapshots.Any(snapshot => snapshot.PlexPhotoAlbumId == membership.PlexPhotoAlbumId)
                )
            )
            .SumAsync(asset => asset.Size, cancellationToken);

        LogPhase(filter, "Aggregate", stopwatch.Elapsed, totalCount);
        stopwatch.Restart();
        var items = await context
            .PlexPhotoAlbums.Where(x => ids.Contains(x.Id))
            .ProjectToMediaSlimDTO()
            .ToListAsync(cancellationToken);
        items = items.RestorePageOrder(ids);

        LogPhase(filter, "Items", stopwatch.Elapsed, items.Count);
        stopwatch.Restart();

        var result = await context.CreatePageResultAsync(
            filter,
            options,
            allowedLibraryIds,
            items,
            totalCount,
            mediaSize,
            cancellationToken
        );
        var navigationRows = snapshots.SelectNavigationRows(sort.Value);
        result.NavigationIndexes = await MediaNavigationIndexBuilder.BuildAsync(
            navigationRows,
            sort.Value,
            cancellationToken
        );

        LogPhase(filter, "Statistics", stopwatch.Elapsed, allowedLibraryIds.Count);
        stopwatch.Restart();

        LogPhase(filter, "Metadata", stopwatch.Elapsed, items.Count);
        result.Qualities = items
            .SelectMany(x => x.Qualities)
            .Select(x => x.VideoQuality.ToId())
            .Distinct()
            .OrderBy(x => x)
            .ToList();
        return Result.Ok(result);
    }

    private void LogPhase(MediaQueryFilter filter, string phase, TimeSpan elapsed, int rowCount) =>
        _log.Here()
            .Debug(
                "Media overview query phase {Phase} completed for {MediaType}: page {Page}, page size {PageSize}, sort {Sort}, {RowCount} rows in {ElapsedMilliseconds} ms",
                phase,
                filter.MediaType,
                filter.Parameters.Page,
                filter.Parameters.PageSize,
                filter.Parameters.Sort,
                rowCount,
                elapsed.TotalMilliseconds
            );
}
