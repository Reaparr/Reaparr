using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class RebuildMediaOverviewCommandUnitTests : BaseCommandUnitTest<RebuildMediaOverviewCommand>
{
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
