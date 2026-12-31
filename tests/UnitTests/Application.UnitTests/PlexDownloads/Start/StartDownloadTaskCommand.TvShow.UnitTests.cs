namespace Reaparr.Application.UnitTests;

public class StartDownloadTaskCommandTvShowUnitTests : BaseUnitTest<StartDownloadTaskCommandHandler>
{
    [Test]
    public async Task ShouldNotPauseDownloadTasksInFileTransfer_WhenADownloadTaskIsAlreadyTransferring()
    {
        // Arrange
        await SetupDatabase(96318, x =>
        {
            x.TvShowDownloadTasksCount = 5;
            x.TvShowSeasonDownloadTasksCount = 2;
            x.TvShowEpisodeCount = 2;
        });

        var dbContext = IDbContext;
        var tvShowDownloadTasks = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .ToListAsync(CancellationToken);

        var alreadyMergingTask = tvShowDownloadTasks.First();
        var pausedMergeTask = tvShowDownloadTasks.Last();

        alreadyMergingTask.SetDownloadStatus(DownloadStatus.Moving);
        pausedMergeTask.SetDownloadStatus(DownloadStatus.MovePaused);
        await dbContext.SaveChangesAsync(CancellationToken);

        var pausedFiles = await dbContext.GetDownloadableChildTasks(pausedMergeTask.ToKey(), CancellationToken);
        var selected = pausedFiles.First().ToKey();
        (await dbContext.GetDownloadStatusAsync(selected)).ShouldBe(DownloadStatus.MovePaused);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(selected.Id)).Returns(7L).Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(selected, CancellationToken, 7L))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask).Verifiable(Times.Once);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(pausedMergeTask.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldNotPauseTheActiveDownloads_WhenThatActiveDownloadTaskIsStarted()
    {
        // Arrange
        await SetupDatabase(31917, x =>
        {
            x.TvShowDownloadTasksCount = 5;
            x.TvShowSeasonDownloadTasksCount = 2;
            x.TvShowEpisodeCount = 2;
        });

        var dbContext = IDbContext;
        var tvShowDownloadTasks = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .ToListAsync(CancellationToken);

        tvShowDownloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        var lastDownloadTask = tvShowDownloadTasks.Last();
        lastDownloadTask.SetDownloadStatus(DownloadStatus.Queued);
        await dbContext.SaveChangesAsync(CancellationToken);

        var orderedDownloadTasks = await IDbContext.GetDownloadableChildTasks(
            lastDownloadTask.ToKey(),
            CancellationToken
        );
        orderedDownloadTasks.Count.ShouldBeGreaterThan(0);
        var downloadingTask = orderedDownloadTasks.First();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Setup(x => x.GetLifecycleRevision(downloadingTask.Id)).Returns(0L);

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == downloadingTask.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([downloadingTask.ToKey()]);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        Mock.SetupCommand(It.IsAny<PauseDownloadTaskCommand>).ReturnOk();
        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(lastDownloadTask.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var downloadTasks = await IDbContext.GetDownloadableChildTasks(lastDownloadTask.ToKey(), CancellationToken);
        downloadTasks.Count(x => x.DownloadStatus == DownloadStatus.Downloading).ShouldBe(1);
        downloadTasks.Count(x => x.DownloadStatus == DownloadStatus.Queued).ShouldBe(downloadTasks.Count - 1);

        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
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
    public async Task ShouldStartPausedEpisode_WhenStartingPausedTvShowTask()
    {
        // Arrange
        await SetupDatabase(44821, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 1;
            x.TvShowEpisodeCount = 5;
            x.TvShowEpisodeDownloadTasksCount = 5;
        });

        var tvShow = await IDbContext.DownloadTaskTvShow.AsNoTracking().FirstAsync(CancellationToken);
        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(tvShow.ToKey(), CancellationToken);

        orderedChildTasks.Count.ShouldBeGreaterThan(1);
        var queuedTask = orderedChildTasks[0];
        var pausedTask = orderedChildTasks[1];

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == queuedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Queued), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == pausedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused), CancellationToken);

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(tvShow.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await IDbContext.GetDownloadStatusAsync(pausedTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await IDbContext.GetDownloadStatusAsync(queuedTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.Is<DownloadTaskKey>(k => k.Id == pausedTask.Id), CancellationToken),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldStartFirstPausedEpisodeAndQueueOtherPausedEpisodes_WhenStartingTvShowTask()
    {
        // Arrange
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        await SetupDatabase(44822, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 1;
            x.TvShowEpisodeCount = 3;
            x.TvShowEpisodeDownloadTasksCount = 3;
        });

        var tvShow = await IDbContext.DownloadTaskTvShow.AsNoTracking().FirstAsync(CancellationToken);
        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(tvShow.ToKey(), CancellationToken);

        orderedChildTasks.Count.ShouldBeGreaterThan(1);
        var firstPausedTask = orderedChildTasks[0];
        var secondPausedTask = orderedChildTasks[1];

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == firstPausedTask.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused).SetProperty(x => x.DownloadSpeed, 1111),
                CancellationToken
            );
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == secondPausedTask.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused).SetProperty(x => x.DownloadSpeed, 9999),
                CancellationToken
            );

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(tvShow.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.Is<DownloadTaskKey>(k => k.Id == firstPausedTask.Id), CancellationToken),
                Times.Once()
            );
        result.Errors.Count.ShouldBe(0);
        var after = await IDbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            orderedChildTasks.OrderBy(x => x.Id).Select(x => new { x.Id, DownloadStatus = DownloadStatus.Queued })
        );
    }

    [Test]
    public async Task ShouldStartFirstStoppedEpisodeAndQueueOtherStoppedEpisodes_WhenStartingTvShowTask()
    {
        // Arrange
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        await SetupDatabase(44823, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 1;
            x.TvShowEpisodeCount = 3;
            x.TvShowEpisodeDownloadTasksCount = 3;
        });

        var tvShow = await IDbContext.DownloadTaskTvShow.AsNoTracking().FirstAsync(CancellationToken);
        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(tvShow.ToKey(), CancellationToken);

        orderedChildTasks.Count.ShouldBeGreaterThan(2);
        var firstStoppedTask = orderedChildTasks[0];
        var secondStoppedTask = orderedChildTasks[1];

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == firstStoppedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == secondStoppedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(tvShow.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(It.Is<DownloadTaskKey>(k => k.Id == firstStoppedTask.Id), CancellationToken),
                Times.Once()
            );
        result.Errors.Count.ShouldBe(0);
        var after = await IDbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            orderedChildTasks.OrderBy(x => x.Id).Select(x => new { x.Id, DownloadStatus = DownloadStatus.Queued })
        );
    }

    [Test]
    public async Task ShouldStartFirstStoppedEpisodeAndQueueOtherStoppedEpisodes_WhenStartingSeasonTask()
    {
        // Arrange
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        await SetupDatabase(44824, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 1;
            x.TvShowEpisodeCount = 3;
            x.TvShowEpisodeDownloadTasksCount = 3;
        });

        var season = await IDbContext.DownloadTaskTvShowSeason.AsNoTracking().FirstAsync(CancellationToken);
        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(season.ToKey(), CancellationToken);

        orderedChildTasks.Count.ShouldBeGreaterThan(2);
        var firstStoppedTask = orderedChildTasks[0];
        var secondStoppedTask = orderedChildTasks[1];

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == firstStoppedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == secondStoppedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(season.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(It.Is<DownloadTaskKey>(k => k.Id == firstStoppedTask.Id), CancellationToken),
                Times.Once()
            );
        result.Errors.Count.ShouldBe(0);
        var after = await IDbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            orderedChildTasks.OrderBy(x => x.Id).Select(x => new { x.Id, DownloadStatus = DownloadStatus.Queued })
        );
    }

    [Test]
    public async Task ShouldQueueOtherStoppedChildren_WhenStartingStoppedTvShowWithStoppedSeasons()
    {
        // Arrange
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        await SetupDatabase(44825, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 2;
            x.TvShowEpisodeDownloadTasksCount = 2;
        });

        var tvShow = await IDbContext.DownloadTaskTvShow.AsNoTracking().FirstAsync(CancellationToken);

        await IDbContext
            .DownloadTaskTvShow.Where(x => x.Id == tvShow.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowSeason.Where(x => x.ParentId == tvShow.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);
        await IDbContext.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped),
            CancellationToken
        );

        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(tvShow.ToKey(), CancellationToken);
        orderedChildTasks.Count.ShouldBeGreaterThan(1);

        var firstStoppedTask = orderedChildTasks[0];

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(tvShow.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(It.Is<DownloadTaskKey>(k => k.Id == firstStoppedTask.Id), CancellationToken),
                Times.Once()
            );
        result.Errors.Count.ShouldBe(0);
        var after = await IDbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            orderedChildTasks.OrderBy(x => x.Id).Select(x => new { x.Id, DownloadStatus = DownloadStatus.Queued })
        );
    }

    [Test]
    public async Task ShouldStartNextStoppedChild_WhenFirstChildIsCompletedOnStoppedTvShow()
    {
        // Arrange
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        await SetupDatabase(44826, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 2;
            x.TvShowEpisodeDownloadTasksCount = 2;
        });

        var tvShow = await IDbContext.DownloadTaskTvShow.AsNoTracking().FirstAsync(CancellationToken);

        await IDbContext
            .DownloadTaskTvShow.Where(x => x.Id == tvShow.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowSeason.Where(x => x.ParentId == tvShow.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped), CancellationToken);
        await IDbContext.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped),
            CancellationToken
        );

        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(tvShow.ToKey(), CancellationToken);
        orderedChildTasks.Count.ShouldBeGreaterThan(2);

        var completedTask = orderedChildTasks[0];
        var taskToStart = orderedChildTasks[1];

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == completedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Completed), CancellationToken);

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(tvShow.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.Is<DownloadTaskKey>(k => k.Id == taskToStart.Id), CancellationToken),
                Times.Once()
            );
        result.Errors.Count.ShouldBe(0);
        var after = await IDbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            orderedChildTasks
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    DownloadStatus = x.Id == completedTask.Id ? DownloadStatus.Completed : DownloadStatus.Queued,
                })
        );
    }

    [Test]
    public async Task ShouldPauseTheActiveDownloads_WhenAnotherDownloadTaskIsStarted()
    {
        // Arrange
        await SetupDatabase(76276, x =>
        {
            x.TvShowDownloadTasksCount = 5;
            x.TvShowSeasonDownloadTasksCount = 2;
            x.TvShowEpisodeCount = 2;
        });

        var dbContext = IDbContext;
        var tvShowDownloadTasks = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .ToListAsync(CancellationToken.None);

        tvShowDownloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        var lastDownloadTask = tvShowDownloadTasks.Last();
        lastDownloadTask.SetDownloadStatus(DownloadStatus.Queued);
        await dbContext.SaveChangesAsync(CancellationToken);

        var orderedDownloadTasks = await IDbContext.GetDownloadableChildTasks(
            lastDownloadTask.ToKey(),
            CancellationToken
        );
        orderedDownloadTasks.Count.ShouldBeGreaterThan(1);
        var selected = orderedDownloadTasks[0].ToKey();
        var active = orderedDownloadTasks[1].ToKey();
        (await dbContext.SetDownloadStatus(active, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        (await dbContext.GetDownloadStatusAsync(selected)).ShouldBe(DownloadStatus.Queued);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var pause = new PauseDownloadTaskCommand(active.Id) { DownloadOnly = true };
        var handler = Mock.Create<PauseDownloadTaskCommandHandler>();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(active.PlexServerId))
            .ReturnsAsync([active, selected])
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.IsDownloading(selected, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(selected, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.IsDownloading(active, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(active, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(pause, CancellationToken))
            .Returns(() => handler.ExecuteAsync(pause, CancellationToken))
            .Verifiable(Times.Once());
        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(lastDownloadTask.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var downloadTasks = await IDbContext.GetDownloadableChildTasks(lastDownloadTask.ToKey(), CancellationToken);
        result.Errors.Count.ShouldBe(0);
        downloadTasks
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe(
                orderedDownloadTasks.Select(x =>
                    (x.ToKey(), x.Id == active.Id ? DownloadStatus.Paused : DownloadStatus.Queued)
                )
            );
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Once());
    }

    [Test]
    public async Task ShouldStopNewJobAndPreserveTaskStates_WhenPausingActiveDownloadFails()
    {
        // Arrange
        await SetupDatabase(76277, x =>
        {
            x.TvShowDownloadTasksCount = 5;
            x.TvShowSeasonDownloadTasksCount = 2;
            x.TvShowEpisodeCount = 2;
        });

        var dbContext = IDbContext;
        var tvShowDownloadTasks = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .ToListAsync(CancellationToken.None);

        tvShowDownloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        var lastDownloadTask = tvShowDownloadTasks.Last();
        lastDownloadTask.SetDownloadStatus(DownloadStatus.Queued);
        await dbContext.SaveChangesAsync(CancellationToken);

        var orderedDownloadTasks = await IDbContext.GetDownloadableChildTasks(
            lastDownloadTask.ToKey(),
            CancellationToken
        );
        orderedDownloadTasks.Count.ShouldBeGreaterThan(1);
        var downloadingTask = orderedDownloadTasks[1];
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.GetLifecycleRevision(orderedDownloadTasks[0].Id))
            .Returns(0L);

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == downloadingTask.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        var before = await dbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        var startedKey = orderedDownloadTasks[0].ToKey();

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([downloadingTask.ToKey()]);

        Mock.Mock<IDownloadTaskScheduler>()
            .SetupSequence(x => x.IsDownloading(startedKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.StopDownloadTaskJob(
                    startedKey,
                    It.Is<CancellationToken>(token => token != CancellationToken && !token.IsCancellationRequested),
                    true
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        Mock.SetupCommand(It.IsAny<PauseDownloadTaskCommand>).ReturnsAsync(Result.Fail("Pause command failed"));
        Mock.PublishEvent(It.IsAny<CheckDownloadQueueEvent>).Returns(Task.CompletedTask);

        // Act
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(lastDownloadTask.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.ShouldContain(x => x.Message.Contains("Pause command failed"));
        var after = await dbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToListAsync(CancellationToken);
        after.ShouldBe(before);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldNotQueueMovePausedSibling_WhenStartingPausedTvShow()
    {
        // Arrange — a paused download must resume without changing a sibling's transfer phase.
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        await SetupDatabase(11107, x =>
        {
            x.TvShowDownloadTasksCount = 1;
            x.TvShowSeasonDownloadTasksCount = 1;
            x.TvShowEpisodeCount = 3;
            x.TvShowEpisodeDownloadTasksCount = 3;
        });

        var tvShow = await IDbContext.DownloadTaskTvShow.AsNoTracking().FirstAsync(CancellationToken);
        var orderedChildTasks = await IDbContext.GetDownloadableChildTasks(tvShow.ToKey(), CancellationToken);
        orderedChildTasks.Count.ShouldBeGreaterThan(1);

        var firstPausedTask = orderedChildTasks[0];
        var secondPausedTask = orderedChildTasks[1];

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == firstPausedTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == secondPausedTask.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.MovePaused),
                CancellationToken
            );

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
        var result = await Sut.ExecuteAsync(new StartDownloadTaskCommand(tvShow.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(
                        It.Is<DownloadTaskKey>(key => key.Id == firstPausedTask.Id),
                        CancellationToken
                    ),
                Times.Once()
            );
        result.Errors.Count.ShouldBe(0);
        (await IDbContext.GetDownloadStatusAsync(firstPausedTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await IDbContext.GetDownloadStatusAsync(secondPausedTask.ToKey())).ShouldBe(DownloadStatus.MovePaused);
    }
}
