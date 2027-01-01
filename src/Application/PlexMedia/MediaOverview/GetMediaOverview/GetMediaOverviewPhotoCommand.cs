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
        var filter = command.Filter;
        using var timing = new MediaOverviewTiming(_log, filter);
        var options = filter.Parameters.ToQueryOptions();
        var sort = options.ResolveSort();
        if (sort is null)
        {
            timing.RecordSnapshotPath("canonical", "unsupported_sort");
            var mediaResult = await _commandExecutor.Send(
                new GetPhotoAlbumMediaByTypeCommand(filter),
                cancellationToken
            );
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        using var context = await _dbContextFactory.CreateAsync();
        var allowedLibraryIds = await context.ResolveAllowedLibraryIdsAsync(filter, cancellationToken);
        timing.RecordPhase("ResolveLibraries");
        if (allowedLibraryIds.Count == 0)
        {
            timing.RecordSnapshotPath("empty", "no_allowed_libraries");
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
            await context.PlexLibraries.AnyAsync(
                library =>
                    allowedLibraryIds.Contains(library.Id)
                    && !context.MediaOverviewPhotoAlbumSnapshots.Any(x => x.PlexLibraryId == library.Id)
                    && context.PlexPhotoAlbums.Any(x => x.PlexLibraryId == library.Id),
                cancellationToken
            )
        )
        {
            timing.RecordPhase("SnapshotMissing");
            timing.RecordSnapshotPath("canonical", "snapshot_missing");
            var mediaResult = await _commandExecutor.Send(
                new GetPhotoAlbumMediaByTypeCommand(filter),
                cancellationToken
            );
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        timing.RecordPhase("SnapshotExists");
        timing.RecordSnapshotPath("snapshot");

        var candidates = context.PlexPhotoAlbums.ApplyFilter(options).WhereSearchTitleContains(filter.SearchTerms);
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
        timing.RecordPhase("PageIds");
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

        timing.RecordPhase("Aggregate");
        var items = await context
            .PlexPhotoAlbums.Where(x => ids.Contains(x.Id))
            .ProjectToMediaSlimDTO()
            .ToListAsync(cancellationToken);
        items = items.RestorePageOrder(ids);

        timing.RecordPhase("Items", items.Count);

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

        timing.RecordPhase("Statistics");
        result.Qualities = items
            .SelectMany(x => x.Qualities)
            .Select(x => x.VideoQuality.ToId())
            .Distinct()
            .OrderBy(x => x)
            .ToList();
        timing.RecordPhase("Metadata");
        return Result.Ok(result);
    }
}
