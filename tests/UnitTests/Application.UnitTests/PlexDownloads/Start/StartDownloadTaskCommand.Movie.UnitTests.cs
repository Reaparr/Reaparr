namespace Reaparr.Application.UnitTests;

public class StartDownloadTaskCommandMovieUnitTests : BaseUnitTest<StartDownloadTaskCommandHandler>
{
    [Test]
    public async Task ShouldHaveFailedResult_WhenGivenAnInvalidId()
    {
        // Arrange
        await SetupDatabase(63209);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(Guid.Empty), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldKeepIndividualPause_WhenUserStartsDuringScheduledPause()
    {
        await SetupDatabase(77903, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<TimeProvider>().Setup(x => x.GetUtcNow()).Returns(DateTimeOffset.UnixEpoch);
        Mock.Container.Resolve<IUserSettings>().DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new() { ["Thursday"] = new() { ["00:00"] = DownloadSchedule.Pause } },
        };
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(file.Id), CancellationToken);

        result.IsFailed.ShouldBeTrue();
        (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBe(DownloadStatus.Paused);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenServerIsPausedByUser()
    {
        // Arrange
        await SetupDatabase(55109, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);
        await dbContext
            .PlexServers.Where(x => x.Id == movieTask.PlexServerId)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsDownloadsPausedByUser, true), CancellationToken);
        var file = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Setup(x => x.GetLifecycleRevision(file.Id)).Returns(0L);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldStartMoveJob_WhenDownloadTaskIsInDownloadFinishedStatus()
    {
        // Arrange
        await SetupDatabase(11234, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieDownloadTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieDownloadTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        await dbContext.SaveChangesAsync(CancellationToken);

        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert: move job started, download job never touched
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Once());
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenStartMoveDownloadFileJobFails()
    {
        // Arrange
        await SetupDatabase(11235, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieDownloadTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieDownloadTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        await dbContext.SaveChangesAsync(CancellationToken);

        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("Move scheduler error"));

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldContain(x => x.Message.Contains("Move scheduler error"));
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldAuthorizeOnlyTheCapturedRevision_WhenResumingFirstManualMovePause()
    {
        await SetupDatabase(11237, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.MovePaused)).ShouldBe(1);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.SetupSequence(x => x.GetLifecycleRevision(key.Id)).Returns(0L).Returns(1L);
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.StartMoveDownloadFileJob(key, CancellationToken, 0L)).ReturnsAsync(Result.Ok());
        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(file.ParentId), CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MovePaused);
        dispatcher.Verify(x => x.GetLifecycleRevision(key.Id), Times.Once());
        dispatcher.VerifyNoOtherCalls();
        moves.Verify(x => x.StartMoveDownloadFileJob(key, CancellationToken, 0L), Times.Once());
        moves.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                        CancellationToken
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldKeepMovePausedStatus_WhenStartMoveDownloadFileJobFails()
    {
        // Arrange
        await SetupDatabase(11236, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var fileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);
        await dbContext.SetDownloadStatus(fileTask.ToKey(), DownloadStatus.MovePaused);

        Mock.Mock<IDownloadTaskUpdateDispatcher>().Setup(x => x.GetLifecycleRevision(fileTask.Id)).Returns(19L);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(fileTask.ToKey(), CancellationToken, 19L))
            .ReturnsAsync(Result.Fail("Move scheduler error"))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await dbContext.GetDownloadTaskFileAsync(fileTask.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.MovePaused
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldStartMoveJob_WhenDownloadTaskIsInMoveErrorStatus()
    {
        // Arrange
        await SetupDatabase(55678, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieDownloadTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieDownloadTasks.SetDownloadStatus(DownloadStatus.MoveError);
        await dbContext.SaveChangesAsync(CancellationToken);

        var expectedKey = movieDownloadTasks.Single().ToKey();
        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(expectedKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(expectedKey, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert: explicit start retries the move job without touching the download job
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await dbContext.GetDownloadTaskStatusAsync(expectedKey, CancellationToken)).ShouldBe(DownloadStatus.MoveError);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Once());
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenNoDownloadableChildTasksExist()
    {
        // Arrange — seed two movies; delete all file tasks of the first so its downloadable child list is empty
        await SetupDatabase(11101, x =>
        {
            x.MovieDownloadTasksCount = 2;
        });

        var dbContext = IDbContext;
        var movieTasks = await dbContext.DownloadTaskMovie.ToListAsync(CancellationToken);
        movieTasks.Count.ShouldBeGreaterThanOrEqualTo(2);

        var firstMovieId = movieTasks[0].Id;
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.ParentId == firstMovieId)
            .ExecuteDeleteAsync(CancellationToken);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(firstMovieId), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenSelectedChildIsInCompletedPhase()
    {
        // Arrange
        await SetupDatabase(11102, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieFileTasks.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenStartDownloadTaskJobFails()
    {
        // Arrange
        await SetupDatabase(11103, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var movieTask = await IDbContext.DownloadTaskMovie.FirstAsync(CancellationToken);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Setup(x => x.GetLifecycleRevision(file.Id)).Returns(0L);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("Scheduler error"));

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldPreserveBothErrors_WhenRestoringRejectedMovieStartFails()
    {
        // Arrange
        await SetupDatabase(11108, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var fileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);
        await dbContext.SetDownloadStatus(fileTask.ToKey(), DownloadStatus.Paused);

        var key = fileTask.ToKey();
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Paused);
        using var real = Mock.Create<DownloadTaskUpdateDispatcher>();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(() => real.GetLifecycleRevision(key.Id))
            .Verifiable(Times.Exactly(2));
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(key, DownloadStatus.Paused, 0L, DownloadStatus.Queued, CancellationToken)
            )
            .Returns(() =>
                real.TryChangeStatusAsync(key, DownloadStatus.Paused, 0L, DownloadStatus.Queued, CancellationToken)
            )
            .Verifiable(Times.Once());
        var restoreError = new Error("Could not restore paused file");
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(key, DownloadStatus.Queued, 1L, DownloadStatus.Paused, CancellationToken.None)
            )
            .ReturnsAsync((false, Result.Fail(restoreError)))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(fileTask.ToKey(), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(fileTask.ToKey(), CancellationToken))
            .ReturnsAsync(Result.Fail("Scheduler error"))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors[0].Message.ShouldBe("Scheduler error");
        result.Errors[1].ShouldBeSameAs(restoreError);
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldSkipStartDownloadJob_WhenTaskIsAlreadyDownloading()
    {
        // Arrange
        await SetupDatabase(11104, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieFileTasks.SetDownloadStatus(DownloadStatus.Downloading);
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.GetLifecycleRevision(movieFileTasks.Single().Id))
            .Returns(0L);

        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Once());
    }

    [Test]
    public async Task ShouldSkipStartMoveJob_WhenFileIsAlreadyMoving()
    {
        // Arrange
        await SetupDatabase(11105, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieFileTasks.SetDownloadStatus(DownloadStatus.Moving);
        await dbContext.SaveChangesAsync(CancellationToken);

        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Once());
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.SourceUnavailable)]
    public async Task ShouldStartDownloadJob_WhenMovieTaskIsManuallyRetried(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(11106, x =>
        {
            x.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieFileTasks.SetDownloadStatus(status);
        await dbContext.SaveChangesAsync(CancellationToken);

        var movieTask = await dbContext.DownloadTaskMovie.FirstAsync(CancellationToken);

        var key = movieFileTasks.Single().ToKey();
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(status);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([]);

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(movieTask.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.StartDownloadTaskJob(movieFileTasks.Single().ToKey(), CancellationToken), Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(
            status == DownloadStatus.Paused ? DownloadStatus.Queued : status
        );
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Once());
    }
}
