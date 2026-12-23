using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class RebuildMediaOverviewCommandUnitTests : BaseCommandUnitTest<RebuildMediaOverviewCommand>
{
    [Test]
    public async Task ShouldAvoidAllPersistentWrites_WhenEveryRootIsUnchanged()
    {
        SetupDependencies(builder =>
            builder
                .RegisterType<MediaOverviewRebuildCoordinator>()
                .As<IMediaOverviewRebuildCoordinator>()
                .SingleInstance()
        );
        await SetupDatabase(76202, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.MovieCount = 2;
            config.TvShowCount = 2;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.MusicArtistCount = 2;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
            config.PhotoAlbumCount = 2;
            config.PhotoCount = 1;
            config.OtherVideoCount = 2;
        });
        var initial = await TestHandlerExecuteAsync(new RebuildMediaOverviewCommand());
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.Count.ShouldBe(0);
        await using var context = (ReaparrDbContext)IDbContext;
        (await context.MediaOverviewMovieSnapshots.CountAsync(CancellationToken)).ShouldBe(2);
        (await context.MediaOverviewTvShowSnapshots.CountAsync(CancellationToken)).ShouldBe(2);
        (await context.MediaOverviewMusicArtistSnapshots.CountAsync(CancellationToken)).ShouldBe(2);
        (await context.MediaOverviewPhotoAlbumSnapshots.CountAsync(CancellationToken)).ShouldBe(2);
        (await context.MediaOverviewOtherVideoSnapshots.CountAsync(CancellationToken)).ShouldBe(2);
        Type[] roots =
        [
            typeof(MediaOverviewMovieSnapshot),
            typeof(MediaOverviewTvShowSnapshot),
            typeof(MediaOverviewMusicArtistSnapshot),
            typeof(MediaOverviewPhotoAlbumSnapshot),
            typeof(MediaOverviewOtherVideoSnapshot),
        ];
        foreach (var root in roots)
        {
            var table = context.Model.FindEntityType(root)!.GetTableName()!;
            foreach (var operation in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                var sql =
                    $"CREATE TRIGGER \"Reject{operation}{table}\" BEFORE {operation} ON \"{table}\" "
                    + "BEGIN SELECT RAISE(ABORT, 'unexpected snapshot write'); END;";
                await context.Database.ExecuteSqlRawAsync(sql, CancellationToken);
            }
        }

        var result = await TestHandlerExecuteAsync(new RebuildMediaOverviewCommand());

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    public async Task ShouldPublishExactMembershipAndRanks_WhenMoviesChangeOrDisappear()
    {
        await SetupDatabase(76203, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
            config.MovieCount = 2;
        });
        await using var context = (ReaparrDbContext)IDbContext;
        var movies = await context.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        movies.Count.ShouldBe(4);
        var library = movies[0].PlexLibraryId;
        var otherLibrary = movies.First(x => x.PlexLibraryId != library).PlexLibraryId;
        MediaOverviewMovieSnapshot Row(int index) =>
            new()
            {
                PlexMovieId = movies[index].Id,
                PlexLibraryId = library,
                TitleRank = 0,
                YearRank = 0,
                AddedAtRank = 0,
                UpdatedAtRank = 0,
                DurationRank = 0,
                MediaSizeRank = 0,
                QualityRank = 0,
            };
        async Task Publish(ReaparrDbContext db, params MediaOverviewMovieSnapshot[] rows)
        {
            var result = await db.ReplaceOverviewSnapshotAsync(rows, CancellationToken);
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            var actual = await db
                .MediaOverviewMovieSnapshots.AsNoTracking()
                .OrderBy(x => x.PlexMovieId)
                .ToListAsync(CancellationToken);
            actual.Select(Values).ShouldBe(rows.OrderBy(x => x.PlexMovieId).Select(Values));
        }
        static object Values(MediaOverviewMovieSnapshot x) =>
            new
            {
                x.PlexMovieId,
                x.PlexLibraryId,
                x.TitleRank,
                x.YearRank,
                x.AddedAtRank,
                x.UpdatedAtRank,
                x.DurationRank,
                x.MediaSizeRank,
                x.QualityRank,
            };

        await Publish(context, Row(0));
        await Publish(context, Row(1));
        await Publish(context, Row(1), Row(0));
        var ids = await context
            .MediaOverviewMovieSnapshots.OrderBy(x => x.PlexMovieId)
            .Select(x => x.Id)
            .ToArrayAsync(CancellationToken);
        await Publish(context, Row(0), Row(1));
        (
            await context
                .MediaOverviewMovieSnapshots.OrderBy(x => x.PlexMovieId)
                .Select(x => x.Id)
                .ToArrayAsync(CancellationToken)
        ).ShouldBe(ids);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var interrupted = await context.ReplaceOverviewSnapshotAsync(new[] { Row(1) }, cancelled.Token);
        interrupted.IsCancelled.ShouldBeTrue();
        (
            await context
                .MediaOverviewMovieSnapshots.OrderBy(x => x.PlexMovieId)
                .Select(x => x.Id)
                .ToArrayAsync(CancellationToken)
        ).ShouldBe(ids);
        await Publish(context, Row(0));
        var changed = Row(0);
        changed.TitleRank = 1;
        await Publish(context, changed);
        changed.YearRank = 2;
        await Publish(context, changed);
        changed.AddedAtRank = 3;
        await Publish(context, changed);
        changed.UpdatedAtRank = 4;
        await Publish(context, changed);
        changed.DurationRank = 5;
        await Publish(context, changed);
        changed.MediaSizeRank = 6;
        await Publish(context, changed);
        changed.QualityRank = 7;
        await Publish(context, changed);
        changed.PlexLibraryId = otherLibrary;
        await Publish(context, changed);
        await Publish(context);
        await Publish(context);

        // A delete can commit between ranking and publishing the already materialized rows.
        var stale = Row(0);
        var survivor = Row(1);
        await context.PlexMovies.Where(x => x.Id == stale.PlexMovieId).ExecuteDeleteAsync(CancellationToken);
        var publication = await context.ReplaceOverviewSnapshotAsync(new[] { stale, survivor }, CancellationToken);
        publication.IsSuccess.ShouldBeTrue();
        var remaining = await context.MediaOverviewMovieSnapshots.SingleAsync(CancellationToken);
        Values(remaining).ShouldBe(Values(survivor));
    }

    [Test]
    public async Task ShouldDropVanishedParentsWithoutOrphanOrForeignKeyFailure_WhenDeleteCommitsBetweenStagingAndPublication()
    {
        await SetupDatabase(76205, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
        });
        await using var context = (ReaparrDbContext)IDbContext;
        var movies = await context.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        movies.Count.ShouldBe(2);

        MediaOverviewMovieSnapshot Row(int index) =>
            new()
            {
                PlexMovieId = movies[index].Id,
                PlexLibraryId = movies[index].PlexLibraryId,
                TitleRank = 0,
                YearRank = 0,
                AddedAtRank = 0,
                UpdatedAtRank = 0,
                DurationRank = 0,
                MediaSizeRank = 0,
                QualityRank = 0,
            };

        // Force the parent to vanish after temp staging, at the start of the replacement write.
        var initial = await context.ReplaceOverviewSnapshotAsync(new[] { Row(1) }, CancellationToken);
        initial.IsSuccess.ShouldBeTrue();
        var snapshots = context.Model.FindEntityType(typeof(MediaOverviewMovieSnapshot))!.GetTableName()!;
        var source = context.Model.FindEntityType(typeof(PlexMovie))!.GetTableName()!;
        var trigger = $"""
            CREATE TRIGGER RemoveStagedMovie BEFORE DELETE ON "{snapshots}"
            BEGIN DELETE FROM "{source}" WHERE Id = {movies[0].Id}; END;
            """;
        await context.Database.ExecuteSqlRawAsync(trigger, CancellationToken);

        var publication = await context.ReplaceOverviewSnapshotAsync(new[] { Row(0), Row(1) }, CancellationToken);

        publication.IsSuccess.ShouldBeTrue();
        publication.Errors.Count.ShouldBe(0);
        (await context.PlexMovies.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(movies[1].Id);

        var remaining = await context
            .MediaOverviewMovieSnapshots.AsNoTracking()
            .OrderBy(x => x.PlexMovieId)
            .ToListAsync(CancellationToken);
        remaining.Count.ShouldBe(1);
        remaining[0].PlexMovieId.ShouldBe(movies[1].Id);
    }

    [Test]
    public async Task ShouldCompareTextExactlyAndHandleNulls_WhenOnlyArtistMetadataChanges()
    {
        await SetupDatabase(76204, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        await using var context = (ReaparrDbContext)IDbContext;
        var artist = await context.PlexMusicArtists.SingleAsync(CancellationToken);
        var row = new MediaOverviewMusicArtistSnapshot
        {
            PlexArtistId = artist.Id,
            PlexLibraryId = artist.PlexLibraryId,
            SearchTitle = "Artist",
            NavigationTitleLabel = "A",
            AddedAt = DateTime.UnixEpoch,
            UpdatedAt = null,
            TitleRank = 0,
            AddedAtRank = 0,
            UpdatedAtRank = 0,
            DurationRank = 0,
            MediaSizeRank = 0,
        };
        async Task Publish(ReaparrDbContext db)
        {
            var result = await db.ReplaceOverviewSnapshotAsync(new[] { row }, CancellationToken);
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            var stored = await db.MediaOverviewMusicArtistSnapshots.AsNoTracking().SingleAsync(CancellationToken);
            stored.PlexArtistId.ShouldBe(artist.Id);
            stored.SearchTitle.ShouldBe(row.SearchTitle);
            stored.NavigationTitleLabel.ShouldBe(row.NavigationTitleLabel);
            stored.UpdatedAt.ShouldBe(row.UpdatedAt);
            stored.Duration.ShouldBe(row.Duration);
            stored.MediaSize.ShouldBe(row.MediaSize);
            stored.AddedAt.ShouldBe(row.AddedAt);
        }

        await Publish(context);
        row.SearchTitle = "artist";
        await Publish(context);
        row.NavigationTitleLabel = "B";
        await Publish(context);
        row.UpdatedAt = DateTime.UnixEpoch;
        await Publish(context);
        row.UpdatedAt = null;
        await Publish(context);
        row.Duration = 123;
        await Publish(context);
        row.MediaSize = 5000000000L;
        await Publish(context);
        row.AddedAt = DateTime.UnixEpoch.AddDays(1);
        await Publish(context);
    }

    [Test]
    public async Task ShouldPreserveExistingSnapshot_WhenReplacementInsertFails()
    {
        // Arrange
        SetupDependencies(builder =>
            builder
                .RegisterType<MediaOverviewRebuildCoordinator>()
                .As<IMediaOverviewRebuildCoordinator>()
                .SingleInstance()
        );
        await SetupDatabase(76201, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });

        var initialResult = await TestHandlerExecuteAsync(new RebuildMediaOverviewCommand([PlexMediaType.Movie]));
        initialResult.IsSuccess.ShouldBeTrue();
        initialResult.Errors.Count.ShouldBe(0);

        await using var setupContext = (ReaparrDbContext)IDbContext;
        // Force a real replacement: an identical rebuild must never reach the insert trigger.
        (
            await setupContext.MediaOverviewMovieSnapshots.ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.TitleRank, -1),
                CancellationToken
            )
        ).ShouldBe(3);
        var snapshotTable = setupContext.Model.FindEntityType(typeof(MediaOverviewMovieSnapshot))!.GetTableName()!;
        var quotedTable = $"\"{snapshotTable.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        var triggerSql =
            $"CREATE TRIGGER \"FailMovieSnapshotInsert\" BEFORE INSERT ON {quotedTable} "
            + "BEGIN SELECT RAISE(ABORT, 'snapshot insert failure'); END;";
        await setupContext.Database.ExecuteSqlRawAsync(triggerSql, CancellationToken);

        var before = await setupContext
            .MediaOverviewMovieSnapshots.OrderBy(x => x.PlexMovieId)
            .Select(x => new
            {
                x.Id,
                x.PlexMovieId,
                x.PlexLibraryId,
                x.TitleRank,
                x.YearRank,
                x.AddedAtRank,
                x.UpdatedAtRank,
                x.DurationRank,
                x.MediaSizeRank,
                x.QualityRank,
            })
            .ToListAsync(CancellationToken);
        before.Count.ShouldBe(3);

        // Act
        var result = await TestHandlerExecuteAsync(new RebuildMediaOverviewCommand([PlexMediaType.Movie]));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);

        await using var assertContext = (ReaparrDbContext)IDbContext;
        var after = await assertContext
            .MediaOverviewMovieSnapshots.OrderBy(x => x.PlexMovieId)
            .Select(x => new
            {
                x.Id,
                x.PlexMovieId,
                x.PlexLibraryId,
                x.TitleRank,
                x.YearRank,
                x.AddedAtRank,
                x.UpdatedAtRank,
                x.DurationRank,
                x.MediaSizeRank,
                x.QualityRank,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe(before);
    }
}
