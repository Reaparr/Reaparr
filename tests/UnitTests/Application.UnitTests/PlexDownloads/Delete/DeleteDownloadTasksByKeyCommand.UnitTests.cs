using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class DeleteDownloadTasksByKeyCommandUnitTests : BaseCommandUnitTest<DeleteDownloadTasksByKeyCommand>
{
    private Mock<IDownloadTaskUpdateDispatcher> SetupDeletion(IReadOnlyCollection<DownloadTaskKey> expected)
    {
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(k => k.Id).SequenceEqual(expected.OrderBy(k => k.Id))
                    ),
                    It.IsAny<IReadOnlyCollection<DownloadTaskKey>>(),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        return dispatcher;
    }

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
        var movieKey = await dbContext.DownloadTaskMovie.ProjectToKey().SingleAsync(CancellationToken);
        (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ParentId.ShouldBe(movieKey.Id);
        var dispatcher = SetupDeletion([movieKey]);

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand([movieKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(0);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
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
        var movieKey = await dbContext.DownloadTaskMovie.ProjectToKey().SingleAsync(CancellationToken);
        var file = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        file.ParentId.ShouldBe(movieKey.Id);
        var movieFileKey = file.ToKey();
        var dispatcher = SetupDeletion([movieFileKey, movieKey]);

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldAllowClearingCompletedMovie_WhenStoppedPartIsDeleted()
    {
        // Arrange
        await SetupDatabase(86008, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        using var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var parts = movie.Children.OrderBy(x => x.Id).ToArray();
        parts.Length.ShouldBe(2);
        movie.DownloadStatus = parts[0].DownloadStatus = DownloadStatus.Stopped;
        parts[1].DownloadStatus = DownloadStatus.Completed;
        await db.SaveChangesAsync(CancellationToken);
        var root = movie.ToKey();
        var removed = parts[0].ToKey();
        var retained = parts[1].ToKey();
        var dispatcher = SetupDeletion([removed]);

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand([removed]));

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        using var after = IDbContext;
        (await after.GetDownloadStatusAsync(removed)).ShouldBeNull();
        (await after.GetDownloadStatusAsync(retained)).ShouldBe(DownloadStatus.Completed);
        (await after.GetDownloadStatusAsync(root)).ShouldBe(DownloadStatus.Completed);
        var snapshot = (await after.GetDownloadSnapshotByServerAsync(root.PlexServerId, CancellationToken))
            .Single()
            .Downloads.Single();
        (snapshot.Id, snapshot.Status, snapshot.Children.Single().Id).ShouldBe(
            (root.Id, DownloadStatus.Completed, retained.Id)
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();

        SetupDeletion([root]);
        var clear = await new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
            after,
            dispatcher.Object
        ).ExecuteAsync(new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([root]), CancellationToken);
        clear.IsSuccess.ShouldBeTrue(clear.ToString());
        clear.Errors.ShouldBeEmpty();
        clear.Value.ShouldBe(1);
        (await after.GetDownloadStatusAsync(root)).ShouldBeNull();
        (await after.GetDownloadStatusAsync(retained)).ShouldBeNull();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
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
        var show = await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var season = await dbContext.DownloadTaskTvShowSeason.SingleAsync(CancellationToken);
        var episode = await dbContext.DownloadTaskTvShowEpisode.SingleAsync(CancellationToken);
        var file = await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        (file.ParentId, episode.ParentId, season.ParentId).ShouldBe((episode.Id, season.Id, show.Id));
        var dispatcher = SetupDeletion([file.ToKey(), episode.ToKey(), season.ToKey(), show.ToKey()]);

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand([file.ToKey()]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskTvShowEpisode.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskTvShowSeason.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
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
        (await dbContext.SetDownloadStatus(episodeFileKeys[0], DownloadStatus.Stopped)).ShouldBe(1);
        (await dbContext.SetDownloadStatus(deletedEpisodeKey, DownloadStatus.Stopped)).ShouldBe(1);
        (await dbContext.SetDownloadStatus(retainedFileKey, DownloadStatus.Completed)).ShouldBe(1);
        await dbContext.DetermineDownloadStatus(retainedFileKey, CancellationToken);
        (await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Stopped
        );
        var dispatcher = SetupDeletion([episodeFileKeys[0], deletedEpisodeKey]);

        // Act — delete only the first episode file
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand([episodeFileKeys[0]]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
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
        (await dbContext.DownloadTaskTvShowSeason.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
        (await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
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

        var dispatcher = SetupDeletion(toDeleteKeys);

        // Act
        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTasksByKeyCommand([
                .. toDeleteKeys,
                toDeleteKeys[0],
                retainedMovieKey with
                {
                    PlexServerId = retainedMovieKey.PlexServerId + 1,
                },
                retainedMovieKey with
                {
                    Type = DownloadTaskType.MovieData,
                },
            ])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskMovie.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedMovieKey.Id,
        ]);
        (await dbContext.DownloadTaskMovieFile.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([
            retainedFileId,
        ]);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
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
            "delete" => await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand(keys)),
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
    public async Task ShouldRestoreDeletedHierarchyWithoutPublishing_WhenCancelledBeforeCommit()
    {
        await SetupDatabase(86008, config => config.MovieDownloadTasksCount = 2);
        using var db = IDbContext;
        var movies = await db
            .DownloadTaskMovie.Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        movies.Length.ShouldBe(2);
        var target = movies[0].ToKey();
        var file = movies[0].Children.Single().ToKey();
        await db.CreateDownloadClientLog(
            file,
            NotificationLevel.Information,
            movies[0].Children.Single().DownloadStatus,
            "Retain on cancellation"
        );
        var cancelled = new OperationCanceledException(CancellationToken);
        var context = new Mock<IReaparrDbContext>(MockBehavior.Strict);
        context
            .Setup(x =>
                x.ExecuteTransactionAsync(
                    It.IsAny<
                        Func<
                            IReaparrDbContext,
                            CancellationToken,
                            Task<(List<DownloadTaskKey> Removed, List<DownloadTaskKey> Parents)>
                        >
                    >(),
                    CancellationToken
                )
            )
            .Returns(
                async (
                    Func<
                        IReaparrDbContext,
                        CancellationToken,
                        Task<(List<DownloadTaskKey> Removed, List<DownloadTaskKey> Parents)>
                    > delete,
                    CancellationToken ct
                ) =>
                {
                    using var transactionDb = IDbContext;
                    return await transactionDb.ExecuteTransactionAsync<(
                        List<DownloadTaskKey> Removed,
                        List<DownloadTaskKey> Parents
                    )>(
                        async (transaction, token) =>
                        {
                            var (removed, parents) = await delete(transaction, token);
                            removed.ShouldBe([target]);
                            parents.ShouldBeEmpty();
                            (await transaction.DownloadTaskMovie.Select(x => x.Id).SingleAsync(token)).ShouldBe(
                                movies[1].Id
                            );
                            (await transaction.DownloadTaskMovieFile.Select(x => x.Id).SingleAsync(token)).ShouldBe(
                                movies[1].Children.Single().Id
                            );
                            throw cancelled;
                        },
                        ct
                    );
                }
            )
            .Verifiable(Times.Once());
        SetupDependencies(b => b.RegisterInstance(context.Object).As<IReaparrDbContext>());

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTasksByKeyCommand([target]));

        result.IsCancelled.ShouldBeTrue(result.ToString());
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(cancelled);
        context.Verify();
        using var after = IDbContext;
        var restored = await after
            .DownloadTaskMovie.Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        restored.Select(x => (x.ToKey(), x.DownloadStatus)).ShouldBe(movies.Select(x => (x.ToKey(), x.DownloadStatus)));
        restored
            .Select(x => x.Children.Single())
            .Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus))
            .ShouldBe(movies.Select(x => x.Children.Single()).Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus)));
        (
            await after.DownloadTaskMovieFileLogs.SingleAsync(
                x => x.Message == "Retain on cancellation",
                CancellationToken
            )
        ).DownloadTaskFileId.ShouldBe(file.Id);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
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
        var result = await TestHandlerExecuteAsync(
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
            ])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey().ShouldBe(actual);
        (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey().ShouldBe(file);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }
}
