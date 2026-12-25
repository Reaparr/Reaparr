namespace Reaparr.Application.UnitTests;

public class AutoPauseActiveDownloadsCommandUnitTests : BaseUnitTest<AutoPauseActiveDownloadsCommandHandler>
{
    [Test]
    public async Task ShouldPauseAllUniqueActiveDownloadsAcrossServers_WithAutoPauseFlag()
    {
        // Arrange
        await SetupDatabase(68101, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        var db = IDbContext;
        var libraries = await db
            .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var movies = await db
            .DownloadTaskMovie.AsTracking()
            .IncludeAll()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        movies.Count.ShouldBe(2);
        for (var i = 0; i < movies.Count; i++)
            new[] { movies[i] }.SetRelationshipIds(libraries[i].PlexServerId, libraries[i].Id);
        await db.SaveChangesAsync(CancellationToken);
        var fileTasks = await db
            .DownloadTaskMovieFile.AsNoTracking()
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        fileTasks
            .Select(x => (x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(libraries.Select(x => (x.PlexServerId, x.Id)));
        var keyA = fileTasks[0].ToKey();
        var keyB = fileTasks[1].ToKey();
        keyA.PlexServerId.ShouldNotBe(keyB.PlexServerId);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(keyA.PlexServerId))
            .ReturnsAsync([keyA, keyA])
            .Verifiable(Times.Exactly(2));

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(keyB.PlexServerId))
            .ReturnsAsync([keyB])
            .Verifiable(Times.Exactly(2));

        foreach (var key in new[] { keyA, keyB })
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.GetCurrentlyMovingKeysByServer(key.PlexServerId))
                .ReturnsAsync([])
                .Verifiable(Times.Exactly(2));

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == keyA.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == keyB.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();

        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == keyA.Id && c.AutoPause),
                        CancellationToken
                    ),
                Times.Exactly(2)
            );

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == keyB.Id && c.AutoPause),
                        CancellationToken
                    ),
                Times.Exactly(2)
            );
    }

    [Test]
    public async Task ShouldPauseActiveMoveKeys_WithAutoPauseFlag()
    {
        // Arrange
        await SetupDatabase(68103, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var serverId = await IDbContext.PlexServers.AsNoTracking().Select(x => x.Id).FirstAsync(CancellationToken);
        var moveKey = (await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken)).ToKey();

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(2));

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.GetCurrentlyMovingKeysByServer(serverId))
            .ReturnsAsync([moveKey])
            .Verifiable(Times.Exactly(2));

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == moveKey.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == moveKey.Id && c.AutoPause),
                        CancellationToken
                    ),
                Times.Exactly(2)
            );
    }

    [Test]
    public async Task ShouldRunSecondSnapshotPass_WhenLateArrivalAppears()
    {
        // Arrange
        await SetupDatabase(68104, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        var serverId = await IDbContext.PlexServers.AsNoTracking().Select(x => x.Id).FirstAsync(CancellationToken);
        var fileTasks = await IDbContext.DownloadTaskMovieFile.AsNoTracking().ToListAsync(CancellationToken);
        var firstPassKey = fileTasks[0].ToKey();
        var secondPassKey = fileTasks[1].ToKey();

        Mock.Mock<IDownloadTaskScheduler>()
            .SetupSequence(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([firstPassKey])
            .ReturnsAsync([secondPassKey]);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.GetCurrentlyMovingKeysByServer(serverId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(2));

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == firstPassKey.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == secondPassKey.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.GetCurrentlyDownloadingKeysByServer(serverId), Times.Exactly(2));
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == firstPassKey.Id && c.AutoPause),
                        CancellationToken
                    ),
                Times.Once
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == secondPassKey.Id && c.AutoPause),
                        CancellationToken
                    ),
                Times.Once
            );
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenPauseCommandFails()
    {
        // Arrange
        await SetupDatabase(68102, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var serverId = await IDbContext.PlexServers.AsNoTracking().Select(x => x.Id).FirstAsync(CancellationToken);
        var fileTask = await IDbContext.DownloadTaskMovieFile.AsNoTracking().FirstAsync(CancellationToken);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([fileTask.ToKey()])
            .Verifiable(Times.Exactly(2));

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.GetCurrentlyMovingKeysByServer(serverId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(2));

        var error = new Error("pause failed");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == fileTask.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Fail(error))
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.ShouldAllBe(x => ReferenceEquals(x, error));
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
    }

    [Test]
    public async Task ShouldPauseRemainingTargetsAndReturnFailedResult_WhenOnePauseFails()
    {
        // Arrange
        await SetupDatabase(68205, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var fileTasks = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        fileTasks.Count.ShouldBe(2);
        fileTasks.ShouldAllBe(x => x.PlexServerId == serverId);
        var failingKey = fileTasks[0].ToKey();
        var succeedingKey = fileTasks[1].ToKey();

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([failingKey])
            .Verifiable(Times.Exactly(2));

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.GetCurrentlyMovingKeysByServer(serverId))
            .ReturnsAsync([succeedingKey])
            .Verifiable(Times.Exactly(2));

        var failures = new Queue<Result>([Result.Fail("first failure"), Result.Fail("second failure")]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == failingKey.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(() => failures.Dequeue())
            .Verifiable(Times.Exactly(2));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == succeedingKey.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Select(x => x.Message).ShouldBe(["first failure", "second failure"]);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPauseEachUniqueMusicAndOtherDownloadOrMoveOnBothPasses_WhenAutoPausing()
    {
        // Arrange
        await SetupDatabase(88280, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
            c.PlexOtherVideoLibraryCount = 1;
            c.OtherVideoDownloadTasksCount = 1;
            c.OtherVideoFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var music = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
        var video = await dbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
        var keys = new[] { music.ToKey(), video.ToKey() };
        var serverId = music.PlexServerId;
        (await dbContext.GetDownloadTaskKeysAsync(keys.Select(x => x.Id).ToList(), CancellationToken))
            .OrderBy(x => x.Id)
            .ShouldBe(keys.OrderBy(x => x.Id));
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId))
            .ReturnsAsync([music.ToKey(), music.ToKey()])
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.GetCurrentlyMovingKeysByServer(serverId))
            .ReturnsAsync([music.ToKey(), video.ToKey()])
            .Verifiable(Times.Exactly(2));
        foreach (var key in keys)
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == key.Id && c.AutoPause),
                        CancellationToken
                    )
                )
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await dbContext.GetDownloadTaskFileAsync(music.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Queued
        );
        (await dbContext.GetDownloadTaskFileAsync(video.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Queued
        );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c =>
                            !keys.Any(k => k.Id == c.DownloadTaskGuid) || !c.AutoPause
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPropagateCancellationWithoutTakingAnotherSnapshot_WhenAutoPauseIsCancelled()
    {
        // Arrange
        await SetupDatabase(88310, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var file = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
        var cancelled = Result.Try((Action)(() => throw new OperationCanceledException(CancellationToken)));
        cancelled.IsCancelled.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(file.PlexServerId))
            .ReturnsAsync([file.ToKey()])
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.GetCurrentlyMovingKeysByServer(file.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == file.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.ShouldBeSameAs(cancelled);
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await dbContext.GetDownloadTaskFileAsync(file.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Queued
        );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldStopAutoPausingWithoutSnapshottingRemainingServers_WhenPauseIsCancelled()
    {
        // Arrange
        await SetupDatabase(68206, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var libraries = await db.PlexLibraries.Where(x => x.Type == PlexMediaType.Movie).ToListAsync(CancellationToken);
        var seed = new Seed(68206);
        foreach (var library in libraries)
        {
            var movie = FakeData.GetMovieDownloadTask(seed).Generate();
            new[] { movie }.SetRelationshipIds(library.PlexServerId, library.Id);
            db.DownloadTaskMovie.Add(movie);
        }
        await db.SaveChangesAsync(CancellationToken);
        var keys = (await db.DownloadTaskMovieFile.AsNoTracking().ToListAsync(CancellationToken)).ToDictionary(
            x => x.PlexServerId,
            x => x.ToKey()
        );
        keys.Count.ShouldBe(2);
        var cancelled = ResultExtensions.TaskIsCancelled(nameof(PauseDownloadTaskCommand));
        DownloadTaskKey? selected = null;
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.Is<int>(id => keys.ContainsKey(id))))
            .Callback<int>(id => selected = keys[id])
            .ReturnsAsync(() => [selected!])
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.GetCurrentlyMovingKeysByServer(It.Is<int>(id => id == selected!.PlexServerId)))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x =>
                x.Send(
                    It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == selected!.Id && c.AutoPause),
                    CancellationToken
                )
            )
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new AutoPauseActiveDownloadsCommand(), CancellationToken);

        // Assert
        result.ShouldBeSameAs(cancelled);
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var untouched = keys.Values.Single(key => key != selected);
        downloads.Verify();
        moves.Verify();
        commands.Verify();
        downloads.Verify(x => x.GetCurrentlyDownloadingKeysByServer(untouched.PlexServerId), Times.Never());
        moves.Verify(x => x.GetCurrentlyMovingKeysByServer(untouched.PlexServerId), Times.Never());
        commands.VerifyNoOtherCalls();
    }
}
