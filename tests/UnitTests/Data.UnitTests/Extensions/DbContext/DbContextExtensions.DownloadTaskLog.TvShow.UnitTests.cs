namespace Reaparr.Data.UnitTests;

public class DbContextExtensionsDownloadTaskLogTvShowUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldPersistEpisodeDataLogWithAncestorIds_WhenMovieLogUsesTheSameId()
    {
        // Arrange
        await SetupDatabase(62306, config =>
        {
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var file = await dbContext
            .DownloadTaskTvShowEpisodeFile.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .SingleAsync(CancellationToken);
        var movieFile = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await dbContext.CreateDownloadClientLog(
            movieFile.ToKey(),
            NotificationLevel.Information,
            DownloadStatus.Downloading,
            "movie-control"
        );
        var movieLog = await dbContext.DownloadTaskMovieFileLogs.SingleAsync(CancellationToken);
        movieLog.DownloadTaskFileId.ShouldBe(movieFile.Id);
        ((DbContext)dbContext).ChangeTracker.Clear();

        // Act
        await dbContext.CreateDownloadClientLog(
            file.ToKey(),
            NotificationLevel.Warning,
            DownloadStatus.Downloading,
            "episode-log"
        );

        // Assert
        var log = await dbContext.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken);
        log.Id.ShouldBe(movieLog.Id);
        log.Message.ShouldBe("episode-log");
        log.LogLevel.ShouldBe(NotificationLevel.Warning);
        log.Status.ShouldBe(DownloadStatus.Downloading);
        log.DownloadTaskFileId.ShouldBe(file.Id);
        log.DownloadTaskTvShowEpisodeId.ShouldBe(file.ParentId);
        log.DownloadTaskTvShowSeasonId.ShouldBe(file.Parent!.ParentId);
        log.DownloadTaskTvShowId.ShouldBe(file.Parent.Parent!.ParentId);
        (await dbContext.DownloadTaskMovieFileLogs.Select(x => x.Message).ToListAsync(CancellationToken)).ShouldBe([
            "movie-control",
        ]);
    }

    [Test]
    [Arguments(DownloadTaskType.TvShow, 4)]
    [Arguments(DownloadTaskType.Season, 3)]
    [Arguments(DownloadTaskType.Episode, 2)]
    [Arguments(DownloadTaskType.EpisodeData, 1)]
    public async Task ShouldReadAndDeleteOnlyTheSelectedSubtree_WhenEpisodePartsShareAncestors(
        DownloadTaskType type,
        int expectedCount
    )
    {
        // Arrange
        await SetupDatabase(62307, config =>
        {
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 2;
            config.TvShowEpisodeDownloadTasksCount = 2;
            config.IncludeMultiPartEpisodes = true;
        });
        var db = IDbContext;
        var files = await db
            .DownloadTaskTvShowEpisodeFile.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        var first = files[0];
        var episode = first.Parent.ShouldNotBeNull();
        var season = episode.Parent.ShouldNotBeNull();
        var otherPart = files.Single(x => x.ParentId == episode.Id && x.Id != first.Id);
        var otherEpisode = files.First(x => x.Parent!.ParentId == season.Id && x.ParentId != episode.Id);
        var otherSeason = files.First(x =>
            x.Parent!.Parent!.ParentId == season.ParentId && x.Parent.ParentId != season.Id
        );
        var otherShow = files.First(x => x.Parent!.Parent!.ParentId != season.ParentId);
        var key = type switch
        {
            DownloadTaskType.TvShow => season.ToParentKey(),
            DownloadTaskType.Season => episode.ToParentKey(),
            DownloadTaskType.Episode => first.ToParentKey(),
            _ => first.ToKey(),
        };
        var logs = new[]
        {
            TvShowLog(first, "first"),
            TvShowLog(otherPart, "part"),
            TvShowLog(otherEpisode, "episode"),
            TvShowLog(otherSeason, "season"),
            TvShowLog(otherShow, "show"),
        };
        db.DownloadTaskTvShowEpisodeFileLogs.AddRange(logs);
        await db.SaveChangesAsync(CancellationToken);
        var before = await db.DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        before.Select(x => (x.Id, x.DownloadTaskFileId)).ShouldBe(logs.Select(x => (x.Id, x.DownloadTaskFileId)));

        // Act
        var read = await db.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        var delete = await db.DeleteDownloadTaskLogsAsync(key, CancellationToken);

        // Assert
        (read.IsSuccess, read.Errors.Count).ShouldBe((true, 0));
        read.Value.Select(x => (x.Id, x.Message)).ShouldBe(logs.Take(expectedCount).Select(x => (x.Id, x.Message)));
        (delete.IsSuccess, delete.Errors.Count).ShouldBe((true, 0));
        delete.Value.ShouldBe(expectedCount);
        var survivors = await db
            .DownloadTaskTvShowEpisodeFileLogs.AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        survivors
            .Select(x => (x.Id, x.DownloadTaskFileId, x.Message))
            .ShouldBe(logs.Skip(expectedCount).Select(x => (x.Id, x.DownloadTaskFileId, x.Message)));
    }

    [Test]
    public async Task ShouldPreserveEpisodeLogs_WhenServerOrLibraryScopeIsIncorrect()
    {
        // Arrange
        await SetupDatabase(62309, config =>
        {
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var file = await dbContext
            .DownloadTaskTvShowEpisodeFile.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
            .SingleAsync(CancellationToken);
        var log = TvShowLog(file, "episode-log");
        dbContext.DownloadTaskTvShowEpisodeFileLogs.Add(log);
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = file.ToParentKey();

        // Act
        foreach (
            var wrong in new[]
            {
                key with
                {
                    PlexServerId = key.PlexServerId + 1,
                },
                key with
                {
                    PlexLibraryId = key.PlexLibraryId + 1,
                },
            }
        )
        {
            var read = await dbContext.GetDownloadTaskLogsAsync(wrong, null, null, CancellationToken);
            read.IsSuccess.ShouldBeTrue();
            read.Errors.ShouldBeEmpty();
            read.Value.ShouldBeEmpty();
            var delete = await dbContext.DeleteDownloadTaskLogsAsync(wrong, CancellationToken);
            delete.IsSuccess.ShouldBeTrue();
            delete.Errors.ShouldBeEmpty();
            delete.Value.ShouldBe(0);
        }

        // Assert
        var survivor = await dbContext.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken);
        (survivor.Id, survivor.DownloadTaskFileId, survivor.Message).ShouldBe((log.Id, file.Id, "episode-log"));
    }

    private static DownloadTaskTvShowEpisodeFileLog TvShowLog(DownloadTaskTvShowEpisodeFile file, string message) =>
        new()
        {
            Message = message,
            LogLevel = NotificationLevel.Information,
            Status = DownloadStatus.Downloading,
            CreatedAt = new DateTime(2026, 10, 4, 10, 0, 0, DateTimeKind.Utc),
            DownloadTaskFileId = file.Id,
            DownloadTaskTvShowEpisodeId = file.ParentId,
            DownloadTaskTvShowSeasonId = file.Parent!.ParentId,
            DownloadTaskTvShowId = file.Parent.Parent!.ParentId,
        };
}
