namespace Reaparr.Application;

public sealed record RebuildMediaOverviewCommand(IReadOnlyCollection<PlexMediaType>? MediaTypes = null)
    : ICommand<Result>;

public sealed class RebuildMediaOverviewCommandValidator : AbstractValidator<RebuildMediaOverviewCommand>
{
    public RebuildMediaOverviewCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.MediaTypes)
            .Must(types =>
                types is null
                || (types.Count > 0 && types.All(type => MediaOverviewRebuildCoordinator.AllMediaTypes.Contains(type)))
            );
    }
}

public sealed class RebuildMediaOverviewCommandHandler : ICommandHandler<RebuildMediaOverviewCommand, Result>
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IMediaOverviewRebuildCoordinator _coordinator;
    private readonly ILogger _log;

    public RebuildMediaOverviewCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        IMediaOverviewRebuildCoordinator coordinator,
        ILogger log
    )
    {
        _dbContextFactory = dbContextFactory;
        _coordinator = coordinator;
        _log = log.ForContext<RebuildMediaOverviewCommandHandler>();
    }

    public async Task<Result> ExecuteAsync(RebuildMediaOverviewCommand command, CancellationToken cancellationToken)
    {
        var mediaTypes = command.MediaTypes ?? MediaOverviewRebuildCoordinator.AllMediaTypes;
        var requested = Stopwatch.GetTimestamp();
        using var lease = await _coordinator.AcquireRebuildLeaseAsync(cancellationToken);
        using var timing = new MediaOverviewTiming(_log, mediaTypes, Stopwatch.GetElapsedTime(requested));

        var results = new List<Result>(mediaTypes.Count);
        foreach (var mediaType in mediaTypes.Distinct())
        {
            var result = await RebuildRootAsync(mediaType, timing, cancellationToken);
            results.Add(result);
        }

        return results.Merge();
    }

    private async Task<Result> RebuildRootAsync(
        PlexMediaType mediaType,
        MediaOverviewTiming timing,
        CancellationToken cancellationToken
    )
    {
        timing.StartRebuild(mediaType);
        using var context = await _dbContextFactory.CreateAsync();

        switch (mediaType)
        {
            case PlexMediaType.Movie:
            {
                var snapshots = await context
                    .PlexMovies.Select(x => new MediaOverviewMovieSnapshot
                    {
                        PlexMovieId = x.Id,
                        PlexLibraryId = x.PlexLibraryId,
                        SearchTitle = x.SearchTitle,
                        Year = x.Year,
                        AddedAt = x.AddedAt,
                        UpdatedAt = x.UpdatedAt,
                        Duration = x.Duration,
                        MediaSize = x.MediaSize,
                        VideoQuality = x.VideoQuality,
                        TitleRank = 0,
                        YearRank = 0,
                        AddedAtRank = 0,
                        UpdatedAtRank = 0,
                        DurationRank = 0,
                        MediaSizeRank = 0,
                        QualityRank = 0,
                    })
                    .ToListAsync(cancellationToken);
                timing.RecordPhase("Load");
                snapshots.AssignRanks();
                timing.RecordPhase("Rank");

                return await ReplaceAsync(timing, snapshots, cancellationToken);
            }
            case PlexMediaType.TvShow:
            {
                var snapshots = await context
                    .PlexTvShows.AsNoTracking()
                    .Select(x => new MediaOverviewTvShowSnapshot
                    {
                        PlexTvShowId = x.Id,
                        PlexLibraryId = x.PlexLibraryId,
                        SearchTitle = x.SearchTitle,
                        Year = x.Year,
                        AddedAt = x.AddedAt,
                        UpdatedAt = x.UpdatedAt,
                        Duration = x.Duration,
                        MediaSize = x.MediaSize,
                        Quality = x.VideoQuality,
                        TitleRank = 0,
                        YearRank = 0,
                        AddedAtRank = 0,
                        UpdatedAtRank = 0,
                        DurationRank = 0,
                        MediaSizeRank = 0,
                        QualityRank = 0,
                    })
                    .ToListAsync(cancellationToken);
                timing.RecordPhase("Load");
                snapshots.AssignRanks();
                timing.RecordPhase("Rank");

                return await ReplaceAsync(timing, snapshots, cancellationToken);
            }
            case PlexMediaType.MusicArtist:
            {
                var source = await context
                    .PlexMusicArtists.Select(x => new
                    {
                        x.Id,
                        x.PlexLibraryId,
                        x.SearchTitle,
                        x.AddedAt,
                        x.UpdatedAt,
                        x.Duration,
                        x.MediaSize,
                    })
                    .ToListAsync(cancellationToken);
                var snapshots = source
                    .Select(x => new MediaOverviewMusicArtistSnapshot
                    {
                        PlexArtistId = x.Id,
                        PlexLibraryId = x.PlexLibraryId,
                        SearchTitle = x.SearchTitle,
                        NavigationTitleLabel = MediaNavigationIndexBuilder.GetTitleLabel(x.SearchTitle),
                        Duration = x.Duration,
                        AddedAt = x.AddedAt,
                        UpdatedAt = x.UpdatedAt,
                        MediaSize = x.MediaSize,
                        TitleRank = 0,
                        AddedAtRank = 0,
                        UpdatedAtRank = 0,
                        DurationRank = 0,
                        MediaSizeRank = 0,
                    })
                    .ToList();
                timing.RecordPhase("Load");
                snapshots.AssignRanks(
                    source.ToDictionary(
                        x => x.Id,
                        x => new MediaOverviewRankValue(
                            x.SearchTitle,
                            null,
                            x.AddedAt,
                            x.UpdatedAt,
                            x.Duration,
                            x.MediaSize
                        )
                    )
                );
                timing.RecordPhase("Rank");
                return await ReplaceAsync(timing, snapshots, cancellationToken);
            }
            case PlexMediaType.PhotoAlbum:
            {
                var source = await context
                    .PlexPhotoAlbums.Select(x => new
                    {
                        x.Id,
                        x.PlexLibraryId,
                        x.SearchTitle,
                        x.AddedAt,
                        x.UpdatedAt,
                        Duration = x.Memberships.Sum(edge => edge.PlexPhotoMediaData!.Duration ?? 0),
                        MediaSize = x.Memberships.Sum(edge => edge.PlexPhotoMediaData!.Size),
                    })
                    .ToListAsync(cancellationToken);
                var snapshots = source
                    .Select(x => new MediaOverviewPhotoAlbumSnapshot
                    {
                        PlexPhotoAlbumId = x.Id,
                        PlexLibraryId = x.PlexLibraryId,
                        SearchTitle = x.SearchTitle,
                        NavigationTitleLabel = MediaNavigationIndexBuilder.GetTitleLabel(x.SearchTitle),
                        Duration = x.Duration,
                        AddedAt = x.AddedAt,
                        UpdatedAt = x.UpdatedAt,
                        MediaSize = x.MediaSize,
                        TitleRank = 0,
                        AddedAtRank = 0,
                        UpdatedAtRank = 0,
                        DurationRank = 0,
                        MediaSizeRank = 0,
                    })
                    .ToList();
                timing.RecordPhase("Load");
                snapshots.AssignRanks(
                    source.ToDictionary(
                        x => x.Id,
                        x => new MediaOverviewRankValue(
                            x.SearchTitle,
                            null,
                            x.AddedAt,
                            x.UpdatedAt,
                            x.Duration,
                            x.MediaSize
                        )
                    )
                );
                timing.RecordPhase("Rank");
                return await ReplaceAsync(timing, snapshots, cancellationToken);
            }
            case PlexMediaType.OtherVideos:
            {
                var source = await context
                    .PlexOtherVideos.Select(x => new
                    {
                        x.Id,
                        x.PlexLibraryId,
                        x.SearchTitle,
                        x.Year,
                        x.AddedAt,
                        x.UpdatedAt,
                        x.Duration,
                        x.MediaSize,
                        x.VideoQuality,
                    })
                    .ToListAsync(cancellationToken);
                var snapshots = source
                    .Select(x => new MediaOverviewOtherVideoSnapshot
                    {
                        PlexOtherVideoId = x.Id,
                        PlexLibraryId = x.PlexLibraryId,
                        SearchTitle = x.SearchTitle,
                        NavigationTitleLabel = MediaNavigationIndexBuilder.GetTitleLabel(x.SearchTitle),
                        Year = x.Year,
                        AddedAt = x.AddedAt,
                        UpdatedAt = x.UpdatedAt,
                        Duration = x.Duration,
                        MediaSize = x.MediaSize,
                        VideoQuality = x.VideoQuality,
                        TitleRank = 0,
                        YearRank = 0,
                        AddedAtRank = 0,
                        UpdatedAtRank = 0,
                        DurationRank = 0,
                        MediaSizeRank = 0,
                        QualityRank = 0,
                    })
                    .ToList();
                timing.RecordPhase("Load");
                snapshots.AssignRanks(
                    source.ToDictionary(
                        x => x.Id,
                        x => new MediaOverviewRankValue(
                            x.SearchTitle,
                            x.Year,
                            x.AddedAt,
                            x.UpdatedAt,
                            x.Duration,
                            x.MediaSize
                        )
                    )
                );
                timing.RecordPhase("Rank");
                return await ReplaceAsync(timing, snapshots, cancellationToken);
            }
            default:
                return Result.Fail(
                    "Media type {PlexMediaType} cannot be rebuilt as a root overview snapshot",
                    mediaType
                );
        }
    }

    private async Task<Result> ReplaceAsync<TSnapshot>(
        MediaOverviewTiming timing,
        IList<TSnapshot> snapshots,
        CancellationToken cancellationToken
    )
        where TSnapshot : class
    {
        using var context = await _dbContextFactory.CreateAsync();
        var result = await context.ReplaceOverviewSnapshotAsync(snapshots, cancellationToken);
        timing.RecordPhase("Replace", result.IsSuccess ? snapshots.Count : 0);
        return result;
    }
}
