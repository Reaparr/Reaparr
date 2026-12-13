using FlexQuery.NET;

namespace Reaparr.Application;

public sealed record GetMediaOverviewOtherVideoCommand(MediaQueryFilter Filter)
    : ICommand<Result<PagedMediaQueryResult>>;

public sealed class GetMediaOverviewOtherVideoCommandValidator : AbstractValidator<GetMediaOverviewOtherVideoCommand>
{
    public GetMediaOverviewOtherVideoCommandValidator()
    {
        RuleFor(x => x.Filter.MediaType).Equal(PlexMediaType.OtherVideos);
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

public sealed class GetMediaOverviewOtherVideoCommandHandler
    : ICommandHandler<GetMediaOverviewOtherVideoCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ILogger _log;

    public GetMediaOverviewOtherVideoCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        ILogger log
    )
    {
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _log = log.ForContext<GetMediaOverviewOtherVideoCommandHandler>();
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetMediaOverviewOtherVideoCommand command,
        CancellationToken cancellationToken
    )
    {
        var filter = command.Filter;
        using var timing = new MediaOverviewTiming(_log, filter);
        var options = filter.Parameters.ToQueryOptions();
        var sort = options.ResolveSort();
        if (sort is null)
        {
            var mediaResult = await _commandExecutor.Send(
                new GetOtherVideoMediaByTypeCommand(filter),
                cancellationToken
            );
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        using var context = await _dbContextFactory.CreateAsync();
        var allowedLibraryIds = await context.ResolveAllowedLibraryIdsAsync(
            filter,
            PlexMediaType.OtherVideos,
            cancellationToken
        );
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
            !await context.MediaOverviewOtherVideoSnapshots.AnyAsync(
                x => allowedLibraryIds.Contains(x.PlexLibraryId),
                cancellationToken
            )
        )
        {
            timing.RecordPhase("SnapshotMissing");
            var mediaResult = await _commandExecutor.Send(
                new GetOtherVideoMediaByTypeCommand(filter),
                cancellationToken
            );
            timing.RecordPhase("CanonicalFallback", mediaResult.ValueOrDefault?.Items.Count);
            return mediaResult.LogIfFailed();
        }

        timing.RecordPhase("SnapshotExists");

        var candidates = context.PlexOtherVideos.ApplyFilter(options);
        var snapshots = context.MediaOverviewOtherVideoSnapshots.Where(snapshot =>
            allowedLibraryIds.Contains(snapshot.PlexLibraryId)
            && candidates.Any(otherVideo => otherVideo.Id == snapshot.PlexOtherVideoId)
        );
        var orderedSnapshots = snapshots.ApplyRankOrder(sort.Value);
        var ids = await orderedSnapshots
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(x => x.PlexOtherVideoId)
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
            .PlexOtherVideos.Where(x => ids.Contains(x.Id))
            .Select(x => new PlexMediaSlimDTO
            {
                Id = x.Id,
                Title = x.Title,
                SortIndex = 0, // CreatePageResultAsync assigns the one-based position after restoring page order.
                Year = x.Year,
                Duration = x.Duration,
                MediaSize = x.MediaSize,
                ChildCount = x.ChildCount,
                GrandChildCount = 0,
                AddedAt = x.AddedAt,
                UpdatedAt = x.UpdatedAt,
                PlexLibraryId = x.PlexLibraryId,
                PlexServerId = x.PlexServerId,
                Type = PlexMediaType.OtherVideos,
                HasThumb = x.HasThumb,
                PlexApiRatingKey = x.PlexApiRatingKey,
                PlexApiMetaDataKey = x.PlexApiMetaDataKey,
                Qualities = new List<PlexMediaQualityDTO>(),
            })
            .ToListAsync(cancellationToken);
        var qualities = await context
            .PlexOtherVideoData.Where(x => ids.Contains(x.PlexOtherVideoId))
            .OrderBy(x => x.VideoQuality)
            .Select(x => new PlexMediaQualityDTO
            {
                VideoQuality = x.VideoQuality,
                MediaDataType = PlexMediaType.OtherVideos,
                DataId = x.Id,
                MediaId = x.PlexOtherVideoId,
            })
            .ToListAsync(cancellationToken);
        var qualitiesByMediaId = qualities.ToLookup(x => x.MediaId);
        foreach (var item in items)
            item.Qualities.AddRange(qualitiesByMediaId[item.Id]);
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

        result.Roles = await context
            .PlexOtherVideoActors.Where(x => ids.Contains(x.PlexOtherVideoId))
            .Select(x => x.PlexActorId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
        result.Countries = await context
            .PlexOtherVideoCountries.Where(x => ids.Contains(x.PlexOtherVideoId))
            .Select(x => x.CountryId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
        result.Genres = await context
            .PlexOtherVideoGenres.Where(x => ids.Contains(x.PlexOtherVideoId))
            .Select(x => x.GenresId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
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
