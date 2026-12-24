using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class DeleteDownloadTasksByKeyCommandUnitTests : BaseUnitTest<DeleteDownloadTasksByKeyCommandHandler>
{
    [Test]
    public async Task ShouldDeleteMovieTask_WhenMovieKeyIsGiven()
    {
        // Arrange
        await SetupDatabase(86001, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieKey = await dbContext.DownloadTaskMovie.ProjectToKey().FirstAsync(CancellationToken);

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.Count == 1 && keys.Single().Id == movieKey.Id
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new DeleteDownloadTasksByKeyCommand([movieKey]), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        (await dbContext.DownloadTaskMovie.Where(x => x.Id == movieKey.Id).CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldDeleteMovieFileTask_WhenMovieFileKeyIsGiven()
    {
        // Arrange
        await SetupDatabase(86002, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.Count == 2),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new DeleteDownloadTasksByKeyCommand([movieFileKey]), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        (
            await dbContext.DownloadTaskMovieFile.Where(x => x.Id == movieFileKey.Id).CountAsync(CancellationToken)
        ).ShouldBe(0);
    }

    [Test]
    public async Task ShouldRemoveOrphanedParents_WhenLastEpisodeFileKeyIsGiven()
    {
        // Arrange
        await SetupDatabase(86003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var episodeFileKey = await dbContext
            .DownloadTaskTvShowEpisodeFile.ProjectToKey()
            .SingleAsync(CancellationToken);

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.Count == 4),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new DeleteDownloadTasksByKeyCommand([episodeFileKey]), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        (await dbContext.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskTvShowEpisode.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskTvShowSeason.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldNotRemoveRemainingEpisodes_WhenOnlyOneOfTwoIsDeleted()
    {
        // Arrange — one season with two episodes; deleting one file should not orphan the season.
        await SetupDatabase(86004, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var episodeFileKeys = await dbContext
            .DownloadTaskTvShowEpisodeFile.ProjectToKey()
            .ToListAsync(CancellationToken);
        episodeFileKeys.Count.ShouldBe(2);
        var retainedFileKey = episodeFileKeys[1];
        var deletedEpisodeId = await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == episodeFileKeys[0].Id)
            .Select(x => x.ParentId)
            .SingleAsync(CancellationToken);
        var deletedEpisodeKey = await dbContext
            .DownloadTaskTvShowEpisode.Where(x => x.Id == deletedEpisodeId)
            .ProjectToKey()
            .SingleAsync(CancellationToken);
        var retainedEpisodeId = await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == retainedFileKey.Id)
            .Select(x => x.ParentId)
            .SingleAsync(CancellationToken);
        var retainedSeasonId = await dbContext
            .DownloadTaskTvShowSeason.Select(x => x.Id)
            .SingleAsync(CancellationToken);
        var retainedShowId = await dbContext.DownloadTaskTvShow.Select(x => x.Id).SingleAsync(CancellationToken);

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(k => k.Id)
                            .SequenceEqual(new[] { episodeFileKeys[0], deletedEpisodeKey }.OrderBy(k => k.Id))
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act — delete only the first episode file
        var result = await Sut.ExecuteAsync(
            new DeleteDownloadTasksByKeyCommand([episodeFileKeys[0]]),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        (await dbContext.DownloadTaskTvShowEpisodeFile.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedFileKey.Id,
        ]);
        (await dbContext.DownloadTaskTvShowEpisode.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedEpisodeId,
        ]);

        // Season and TvShow parent must still exist because one episode remains.
        (await dbContext.DownloadTaskTvShowSeason.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedSeasonId,
        ]);
        (await dbContext.DownloadTaskTvShow.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedShowId,
        ]);
    }

    [Test]
    public async Task ShouldDeleteMultipleKeysAtOnce()
    {
        // Arrange
        await SetupDatabase(86005, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });
        var dbContext = IDbContext;
        var allMovieKeys = await dbContext.DownloadTaskMovie.ProjectToKey().ToListAsync(CancellationToken);
        allMovieKeys.Count.ShouldBe(3);

        var toDeleteKeys = allMovieKeys.Take(2).ToList();
        var retainedMovieKey = allMovieKeys.Single(x => !toDeleteKeys.Contains(x));
        var retainedFileId = await dbContext
            .DownloadTaskMovieFile.Where(x => x.ParentId == retainedMovieKey.Id)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(k => k.Id).SequenceEqual(toDeleteKeys.OrderBy(k => k.Id))
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new DeleteDownloadTasksByKeyCommand(toDeleteKeys), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        (await dbContext.DownloadTaskMovie.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedMovieKey.Id,
        ]);
        (await dbContext.DownloadTaskMovieFile.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedFileId,
        ]);
    }

    [Test]
    [Arguments("delete")]
    [Arguments("clear-selection")]
    [Arguments("clear-server")]
    public async Task ShouldRollBackEarlierDeletesWithoutPublishing_WhenLaterTableRejectsDelete(string operation)
    {
        await SetupDatabase(86007, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var roots = await db.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var keys = roots.Select(x => x.ToKey()).ToList();
        keys.Count.ShouldBe(2);
        var serverId = keys.Select(x => x.PlexServerId).Distinct().Single();
        var before = roots.Flatten(x => x.Children).Select(x => x.ToKey()).OrderBy(x => x.Id).ToArray();
        before.Length.ShouldBe(6);
        foreach (var key in before)
            (await db.SetDownloadStatus(key, DownloadStatus.Completed)).ShouldBe(1);
        var movieFile = before.Single(x => x.Type == DownloadTaskType.MovieData);
        await db.CreateDownloadClientLog(
            movieFile,
            NotificationLevel.Information,
            DownloadStatus.Completed,
            "Keep log"
        );
        var table = db.Model.FindEntityType(typeof(DownloadTaskTvShowEpisodeFile))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectDelete BEFORE DELETE ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'episode delete rejected'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();

        var result = operation switch
        {
            "delete" => await Sut.ExecuteAsync(new DeleteDownloadTasksByKeyCommand(keys), CancellationToken),
            "clear-selection" => (
                await new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
                    db,
                    dispatcher.Object
                ).ExecuteAsync(new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(keys), CancellationToken)
            ).ToResult(),
            "clear-server" => (
                await new ClearCompletedDownloadTasksByServerIdCommandHandler(db).ExecuteAsync(
                    new ClearCompletedDownloadTasksByServerIdCommand(serverId),
                    CancellationToken
                )
            ).ToResult(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain("episode delete rejected");
        using var after = IDbContext;
        (await after.GetDownloadTaskKeysByStatusAsync(before, [DownloadStatus.Completed], CancellationToken))
            .OrderBy(x => x.Id)
            .ShouldBe(before);
        (
            await after.DownloadTaskMovieFileLogs.SingleAsync(x => x.Message == "Keep log", CancellationToken)
        ).DownloadTaskFileId.ShouldBe(movieFile.Id);
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSucceed_WhenNoneOfTheKeysExistInDatabase()
    {
        // Arrange — keys that do not exist; no error, no rows deleted.
        await SetupDatabase(86006, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var nonExistentKey = new DownloadTaskKey
        {
            Id = Guid.NewGuid(),
            Type = DownloadTaskType.Movie,
            PlexServerId = 1,
            PlexLibraryId = 1,
        };

        var actual = (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var file = (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();

        // Act
        var result = await Sut.ExecuteAsync(
            new DeleteDownloadTasksByKeyCommand([
                nonExistentKey,
                actual with
                {
                    PlexLibraryId = actual.PlexLibraryId + 1,
                },
                file with
                {
                    PlexServerId = file.PlexServerId + 1,
                },
            ]),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey().ShouldBe(actual);
        (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey().ShouldBe(file);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }
}
