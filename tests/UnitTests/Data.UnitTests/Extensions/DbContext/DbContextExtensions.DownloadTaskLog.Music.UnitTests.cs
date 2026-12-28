namespace Reaparr.Data.UnitTests;

public class DbContextExtensionsDownloadTaskLogMusicUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(DownloadTaskType.MusicTrackData)]
    public async Task ShouldPersistMusicLogWithAncestorIds_WhenMovieLogUsesTheSameId(DownloadTaskType type)
    {
        // Arrange
        await SetupDatabase(62301, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 1;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var file = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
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
        var movieLogId = await dbContext.DownloadTaskMovieFileLogs.Select(x => x.Id).SingleAsync(CancellationToken);
        movieLogId.ShouldBe(1);

        // Act
        await dbContext.CreateDownloadClientLog(
            file.ToKey() with
            {
                Type = type,
            },
            NotificationLevel.Warning,
            DownloadStatus.Downloading,
            "track-log"
        );

        // Assert
        var log = await dbContext.DownloadTaskTrackFileLogs.SingleAsync(CancellationToken);
        log.Id.ShouldBe(movieLogId);
        log.Message.ShouldBe("track-log");
        log.LogLevel.ShouldBe(NotificationLevel.Warning);
        log.Status.ShouldBe(DownloadStatus.Downloading);
        log.DownloadTaskFileId.ShouldBe(file.Id);
        log.DownloadTaskTrackId.ShouldBe(file.ParentId);
        log.DownloadTaskAlbumId.ShouldBe(file.Parent!.ParentId);
        log.DownloadTaskArtistId.ShouldBe(file.Parent.Parent!.ParentId);
        (await dbContext.DownloadTaskMovieFileLogs.Select(x => x.Message).ToListAsync(CancellationToken)).ShouldBe([
            "movie-control",
        ]);
    }

    [Test]
    [Arguments(DownloadTaskType.MusicArtist, true)]
    [Arguments(DownloadTaskType.MusicAlbum, false)]
    [Arguments(DownloadTaskType.MusicTrack, false)]
    [Arguments(DownloadTaskType.MusicTrackData, false)]
    public async Task ShouldReturnOrderedMusicLogsForRequestedScope_WhenSiblingLogsExist(
        DownloadTaskType type,
        bool incremental
    )
    {
        // Arrange
        await SetupDatabase(62302, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 2;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var musicFiles = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        var file = musicFiles[0];
        var sibling = musicFiles[1];
        dbContext.DownloadTaskTrackFileLogs.AddRange(
            MusicLog(file, "track-1"),
            MusicLog(file, "track-2"),
            MusicLog(file, "track-3"),
            MusicLog(sibling, "sibling")
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var logs = await dbContext
            .DownloadTaskTrackFileLogs.Where(x => x.DownloadTaskFileId == file.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        logs.Select(x => x.Message).ShouldBe(["track-1", "track-2", "track-3"]);
        var key = file.ToKey() with
        {
            Type = type,
            Id = type switch
            {
                DownloadTaskType.MusicArtist => file.Parent!.Parent!.ParentId,
                DownloadTaskType.MusicAlbum => file.Parent!.ParentId,
                DownloadTaskType.MusicTrack => file.ParentId,
                _ => file.Id,
            },
        };

        // Act
        var result = await dbContext.GetDownloadTaskLogsAsync(
            key,
            incremental ? logs[0].Id : null,
            incremental ? 1 : null,
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var expected = incremental ? new[] { logs[1] } : logs.ToArray();
        result.Value.Select(x => (x.Id, x.Message)).ShouldBe(expected.Select(x => (x.Id, x.Message)));
    }

    [Test]
    [Arguments(DownloadTaskType.MusicArtist, 4)]
    [Arguments(DownloadTaskType.MusicAlbum, 3)]
    [Arguments(DownloadTaskType.MusicTrack, 2)]
    [Arguments(DownloadTaskType.MusicTrackData, 1)]
    public async Task ShouldDeleteOnlyRequestedMusicLogs_WhenSiblingLogsExist(DownloadTaskType type, int expectedCount)
    {
        // Arrange
        await SetupDatabase(62303, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 2;
            config.MusicAlbumDownloadTasksCount = 2;
            config.MusicTrackDownloadTasksCount = 2;
            config.MusicTrackFileDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var musicFiles = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.Parent!.Parent!.ParentId)
            .ThenBy(x => x.Parent!.ParentId)
            .ThenBy(x => x.ParentId)
            .ThenBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        musicFiles.Length.ShouldBe(16);
        var file = musicFiles[0];
        var logs = new[]
        {
            MusicLog(file, "first part"),
            MusicLog(musicFiles[1], "second part"),
            MusicLog(musicFiles[2], "other track"),
            MusicLog(musicFiles[4], "other album"),
            MusicLog(musicFiles[8], "other artist"),
        };
        dbContext.DownloadTaskTrackFileLogs.AddRange(logs);
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = file.ToKey() with
        {
            Type = type,
            Id = type switch
            {
                DownloadTaskType.MusicArtist => file.Parent!.Parent!.ParentId,
                DownloadTaskType.MusicAlbum => file.Parent!.ParentId,
                DownloadTaskType.MusicTrack => file.ParentId,
                _ => file.Id,
            },
        };

        // Act
        var read = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        var result = await dbContext.DeleteDownloadTaskLogsAsync(key, CancellationToken);

        // Assert
        (read.IsSuccess, read.Errors.Count).ShouldBe((true, 0));
        read.Value.Select(x => (x.Id, x.Message)).ShouldBe(logs.Take(expectedCount).Select(x => (x.Id, x.Message)));
        (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, expectedCount));
        using var after = IDbContext;
        var survivors = await after.DownloadTaskTrackFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        survivors
            .Select(x =>
                (
                    x.Id,
                    x.DownloadTaskFileId,
                    x.DownloadTaskTrackId,
                    x.DownloadTaskAlbumId,
                    x.DownloadTaskArtistId,
                    x.Message
                )
            )
            .ShouldBe(
                logs.Skip(expectedCount)
                    .Select(x =>
                        (
                            x.Id,
                            x.DownloadTaskFileId,
                            x.DownloadTaskTrackId,
                            x.DownloadTaskAlbumId,
                            x.DownloadTaskArtistId,
                            x.Message
                        )
                    )
            );
        var retained = await after.DownloadTaskMusicTrackFiles.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        retained
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(musicFiles.OrderBy(x => x.Id).Select(x => (x.Id, x.ParentId, x.DownloadStatus)));
    }

    private static DownloadTaskTrackFileLog MusicLog(DownloadTaskMusicTrackFile file, string message) =>
        new()
        {
            Message = message,
            LogLevel = NotificationLevel.Information,
            Status = DownloadStatus.Downloading,
            CreatedAt = new DateTime(2026, 10, 4, 10, 0, 0, DateTimeKind.Utc),
            DownloadTaskFileId = file.Id,
            DownloadTaskTrackId = file.ParentId,
            DownloadTaskAlbumId = file.Parent!.ParentId,
            DownloadTaskArtistId = file.Parent.Parent!.ParentId,
        };
}
