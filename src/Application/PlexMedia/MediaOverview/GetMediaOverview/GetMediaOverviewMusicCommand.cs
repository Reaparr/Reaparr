using FlexQuery.NET;

namespace Reaparr.Application;

public sealed record GetMediaOverviewMusicCommand(MediaQueryFilter Filter) : ICommand<Result<PagedMediaQueryResult>>;

public sealed class GetMediaOverviewMusicCommandValidator : AbstractValidator<GetMediaOverviewMusicCommand>
{
    public GetMediaOverviewMusicCommandValidator()
    {
        RuleFor(x => x.Filter.MediaType).Equal(PlexMediaType.MusicArtist);
        RuleFor(x => x.Filter.ComparisonState)
            .Must(x =>
                x
                    is null
                        or PlexMediaComparisonState.NotCompared
                        or PlexMediaComparisonState.Pending
                        or PlexMediaComparisonState.Owned
                        or PlexMediaComparisonState.Missing
                        or PlexMediaComparisonState.Partial
            );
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

public sealed class GetMediaOverviewMusicCommandHandler
    : ICommandHandler<GetMediaOverviewMusicCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ILogger _log;

    public GetMediaOverviewMusicCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        ILogger log
    )
    {
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _log = log.ForContext<GetMediaOverviewMusicCommandHandler>();
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetMediaOverviewMusicCommand command,
        CancellationToken cancellationToken
    )
    {
        var filter = command.Filter;
        using var timing = new MediaOverviewTiming(_log, filter);
        var options = filter.Parameters.ToQueryOptions();
        var sort = options.ResolveSort();
        if (filter.ComparisonState.HasValue || sort is null || sort.Value.Field == SortType.AudioQuality)
        {
            timing.RecordSnapshotPath(
                "canonical",
                filter.ComparisonState.HasValue ? "comparison_state" : "unsupported_sort"
            );
            var mediaResult = await _commandExecutor.Send(
                new GetMusicArtistMediaByTypeCommand(filter),
                cancellationToken
            );
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        using var context = await _dbContextFactory.CreateAsync();
        var allowedLibraryIds = await context.ResolveAllowedLibraryIdsAsync(
            filter,
            PlexMediaType.MusicArtist,
            cancellationToken
        );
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
                    && !context.MediaOverviewMusicArtistSnapshots.Any(x => x.PlexLibraryId == library.Id)
                    && context.PlexMusicArtists.Any(x => x.PlexLibraryId == library.Id),
                cancellationToken
            )
        )
        {
            timing.RecordPhase("SnapshotMissing");
            timing.RecordSnapshotPath("canonical", "snapshot_missing");
            var mediaResult = await _commandExecutor.Send(
                new GetMusicArtistMediaByTypeCommand(filter),
                cancellationToken
            );
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        timing.RecordPhase("SnapshotExists");
        timing.RecordSnapshotPath("snapshot");

        var candidates = context
            .PlexMusicArtists.ApplyFilter(options)
            .WhereStreamLanguagesMatch(context, filter)
            .WhereSearchTitleContains(filter.SearchTerms);
        var snapshots = context.MediaOverviewMusicArtistSnapshots.Where(snapshot =>
            allowedLibraryIds.Contains(snapshot.PlexLibraryId)
            && candidates.Any(artist => artist.Id == snapshot.PlexArtistId)
        );
        var orderedSnapshots = snapshots.ApplyRankOrder(sort.Value);
        var ids = await orderedSnapshots
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(x => x.PlexArtistId)
            .ToListAsync(cancellationToken);
        timing.RecordPhase("PageIds");
        var aggregate = await snapshots
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), MediaSize = group.Sum(x => x.MediaSize) })
            .FirstOrDefaultAsync(cancellationToken);
        var totalCount = aggregate?.Count ?? 0;
        var mediaSize = aggregate?.MediaSize ?? 0;
        timing.RecordPhase("Aggregate");
        var items = await context
            .PlexMusicArtists.Where(x => ids.Contains(x.Id))
            .Select(x => new PlexMediaSlimDTO
            {
                Id = x.Id,
                Title = x.Title,
                SortIndex = 0, // CreatePageResultAsync assigns the one-based position after restoring page order.
                Year = 0,
                Duration = x.Duration,
                MediaSize = x.MediaSize,
                ChildCount = x.ChildCount,
                GrandChildCount = x.Albums.Sum(album => album.ChildCount),
                AddedAt = x.AddedAt,
                UpdatedAt = x.UpdatedAt,
                PlexLibraryId = x.PlexLibraryId,
                PlexServerId = x.PlexServerId,
                Type = PlexMediaType.MusicArtist,
                HasThumb = x.HasThumb,
                PlexApiRatingKey = x.PlexApiRatingKey,
                PlexApiMetaDataKey = x.PlexApiMetaDataKey,
                Qualities = x
                    .Qualities.OrderBy(quality => quality.Id)
                    .Select(quality => new PlexMediaQualityDTO
                    {
                        VideoQuality = VideoQuality.None,
                        AudioQuality = quality.AudioQuality,
                        MediaId = quality.PlexMusicArtistId,
                        DataId = -1,
                        MediaDataType = PlexMediaType.MusicArtist,
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);
        items = items.RestorePageOrder(ids);
        timing.RecordPhase("Items", items.Count);
        var comparisonResult = await _commandExecutor.Send(
            new ApplyComparisonStateCommand(
                items,
                PlexMediaType.MusicArtist,
                filter.PlexLibraryId > 0 ? filter.PlexLibraryId : null
            ),
            cancellationToken
        );
        timing.RecordPhase("ApplyComparison");

        if (comparisonResult.IsFailed)
            return comparisonResult.LogIfFailed().ToResult<PagedMediaQueryResult>();

        var result = await context.CreatePageResultAsync(
            filter,
            options,
            allowedLibraryIds,
            items,
            totalCount,
            mediaSize,
            cancellationToken
        );
        result.NavigationIndexes = await BuildNavigationIndexesAsync(snapshots, sort.Value, cancellationToken);
        timing.RecordPhase("Statistics");
        result.Roles = await context
            .PlexMusicArtistActors.Where(x => ids.Contains(x.PlexMusicArtistId))
            .Select(x => x.PlexActorId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
        result.Countries = await context
            .PlexMusicArtistCountries.Where(x => ids.Contains(x.PlexMusicArtistId))
            .Select(x => x.CountryId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
        result.Genres = await context
            .PlexMusicArtistGenres.Where(x => ids.Contains(x.PlexMusicArtistId))
            .Select(x => x.GenresId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
        timing.RecordPhase("Metadata");
        result.Qualities = [];
        return Result.Ok(result);
    }

    private static Task<List<MediaNavigationIndexDTO>> BuildNavigationIndexesAsync(
        IQueryable<MediaOverviewMusicArtistSnapshot> snapshots,
        Sort sort,
        CancellationToken cancellationToken
    )
    {
        var navigationRows = snapshots.SelectNavigationRows(sort);
        return MediaNavigationIndexBuilder.BuildAsync(navigationRows, sort, cancellationToken);
    }
}
