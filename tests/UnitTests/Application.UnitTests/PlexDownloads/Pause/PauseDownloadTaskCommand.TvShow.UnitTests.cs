namespace Reaparr.Application.UnitTests;

public class PauseDownloadTaskCommandTvShowUnitTests : BaseCommandUnitTest<PauseDownloadTaskCommand>
{
    [Test]
    public async Task ShouldCallStopDownloadJob_WhenTaskIsDownloadingAndAtLeastOneValidIdIsGiven()
    {
        // Arrange
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(4));
        await SetupDatabase(19965, config =>
        {
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 2;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var tvShowDownloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            cancellationToken: CancellationToken
        );
        var testDownloadTask = tvShowDownloadTasks.First().ToKey();
        var downloadableTasks = await IDbContext.GetDownloadableChildTaskKeys(testDownloadTask, CancellationToken);

        downloadableTasks.Count.ShouldBeGreaterThan(0);
        var downloadingKey = downloadableTasks.First();

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == downloadingKey.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.IsDownloading(
                    It.Is<DownloadTaskKey>(key => key.Id == downloadingKey.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.IsDownloading(
                    It.Is<DownloadTaskKey>(key => key.Id != downloadingKey.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(false);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>(), true, true))
            .ReturnOk()
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(testDownloadTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldPauseDownloadingAndMovingTasks_WhenMultipleChildrenAreActive()
    {
        // Arrange
        await SetupDatabase(45112, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 3;
        });

        var tvShowDownloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            cancellationToken: CancellationToken
        );
        var testDownloadTask = tvShowDownloadTasks.First().ToKey();
        var fileTasks = await IDbContext
            .DownloadTaskTvShowEpisodeFile.AsNoTracking()
            .Where(x => x.PlexServerId == testDownloadTask.PlexServerId)
            .OrderBy(x => x.FullTitle)
            .ToListAsync(CancellationToken);

        fileTasks.Count.ShouldBeGreaterThan(2);
        var downloadingKey = fileTasks[0].ToKey();
        var movingKey = fileTasks[1].ToKey();
        var inactiveKey = fileTasks[2].ToKey();

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == downloadingKey.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading)
                        .SetProperty(x => x.DownloadSpeed, 1234),
                CancellationToken
            );
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == movingKey.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Moving)
                        .SetProperty(x => x.FileTransferSpeed, 4321),
                CancellationToken
            );

        SetupDependencies(builder =>
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>()
        );

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.IsDownloading(
                    It.Is<DownloadTaskKey>(key => key.Id == downloadingKey.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x =>
                x.IsDownloading(
                    It.Is<DownloadTaskKey>(key => key.Id != downloadingKey.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(false);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>(), true, true))
            .ReturnOk();

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.IsDownloadFileMoving(
                    It.Is<DownloadTaskKey>(key => key.Id == movingKey.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.IsDownloadFileMoving(
                    It.Is<DownloadTaskKey>(key => key.Id != movingKey.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(testDownloadTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StopDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>(), true, true),
                Times.Once
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once
            );

        var downloadingTask = await IDbContext.GetDownloadTaskFileAsync(downloadingKey, CancellationToken);
        downloadingTask.ShouldNotBeNull();
        downloadingTask.DownloadStatus.ShouldBe(DownloadStatus.Paused);
        downloadingTask.DownloadSpeed.ShouldBe(0);

        var movingTask = await IDbContext.GetDownloadTaskFileAsync(movingKey, CancellationToken);
        movingTask.ShouldNotBeNull();
        movingTask.DownloadStatus.ShouldBe(DownloadStatus.MovePaused);
        movingTask.FileTransferSpeed.ShouldBe(0);

        var inactiveTask = await IDbContext.GetDownloadTaskFileAsync(inactiveKey, CancellationToken);
        inactiveTask.ShouldNotBeNull();
        inactiveTask.DownloadStatus.ShouldBe(DownloadStatus.Paused);
    }

    [Test]
    public async Task ShouldPauseMultipartEpisodeByPartPhase_WhenSiblingPartsAreDownloadingAndMoving()
    {
        // Arrange
        await SetupDatabase(45113, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
            config.IncludeMultiPartEpisodes = true;
        });
        var dbContext = IDbContext;
        var show = await dbContext.DownloadTaskTvShow.AsTracking().SingleAsync(CancellationToken);
        var season = await dbContext.DownloadTaskTvShowSeason.AsTracking().SingleAsync(CancellationToken);
        var episode = await dbContext.DownloadTaskTvShowEpisode.AsTracking().SingleAsync(CancellationToken);
        var files = await dbContext
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .OrderBy(x => x.FullTitle)
            .ToListAsync(CancellationToken);

        files.Count.ShouldBe(2);
        files.Select(x => x.ParentId).ShouldBe([episode.Id, episode.Id]);
        var downloadableKeys = await dbContext.GetDownloadableChildTaskKeys(show.ToKey(), CancellationToken);
        downloadableKeys.Count.ShouldBe(2);
        downloadableKeys.Select(x => x.Id).OrderBy(x => x).ShouldBe(files.Select(x => x.Id).OrderBy(x => x));

        var downloading = files[0];
        var moving = files[1];
        var downloadingKey = downloading.ToKey();
        var movingKey = moving.ToKey();

        downloading.DownloadStatus = DownloadStatus.Downloading;
        downloading.DataTotal = 4000;
        downloading.DataReceived = 3000;
        downloading.FileDataTransferred = 0;
        downloading.CurrentFileTransferBytesOffset = 0;
        downloading.DownloadSpeed = 1234;
        downloading.FileTransferSpeed = 77;
        downloading.TimeRemaining = 50;
        moving.DownloadStatus = DownloadStatus.Moving;
        moving.DataTotal = 5000;
        moving.DataReceived = 5000;
        moving.FileDataTransferred = 3200;
        moving.CurrentFileTransferBytesOffset = 3200;
        moving.DownloadSpeed = 0;
        moving.FileTransferSpeed = 4321;
        moving.TimeRemaining = 50;
        show.DownloadStatus = season.DownloadStatus = episode.DownloadStatus = DownloadStatus.Downloading;
        await dbContext.SaveChangesAsync(CancellationToken);

        var preDb = IDbContext;
        (await preDb.GetDownloadStatusAsync(downloadingKey)).ShouldBe(DownloadStatus.Downloading);
        (await preDb.GetDownloadStatusAsync(movingKey)).ShouldBe(DownloadStatus.Moving);
        (await preDb.GetDownloadStatusAsync(episode.ToKey())).ShouldBe(DownloadStatus.Downloading);
        (await preDb.GetDownloadStatusAsync(season.ToKey())).ShouldBe(DownloadStatus.Downloading);
        (await preDb.GetDownloadStatusAsync(show.ToKey())).ShouldBe(DownloadStatus.Downloading);

        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupDependencies(builder =>
        {
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(downloadingKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(downloadingKey, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(movingKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(movingKey, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var afterDb = IDbContext;
        var afterFiles = await afterDb
            .DownloadTaskTvShowEpisodeFile.AsNoTracking()
            .Where(x => x.ParentId == episode.Id)
            .OrderBy(x => x.FullTitle)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.DownloadStatus,
                x.DataTotal,
                x.DataReceived,
                x.FileDataTransferred,
                x.CurrentFileTransferBytesOffset,
                x.DownloadSpeed,
                x.FileTransferSpeed,
                x.TimeRemaining,
            })
            .ToListAsync(CancellationToken);
        afterFiles.ShouldBe([
            new
            {
                downloading.Id,
                downloading.ParentId,
                DownloadStatus = DownloadStatus.Paused,
                DataTotal = 4000L,
                DataReceived = 3000L,
                FileDataTransferred = 0L,
                CurrentFileTransferBytesOffset = 0L,
                DownloadSpeed = 0L,
                FileTransferSpeed = 0L,
                TimeRemaining = 0,
            },
            new
            {
                moving.Id,
                moving.ParentId,
                DownloadStatus = DownloadStatus.MovePaused,
                DataTotal = 5000L,
                DataReceived = 5000L,
                FileDataTransferred = 3200L,
                CurrentFileTransferBytesOffset = 3200L,
                DownloadSpeed = 0L,
                FileTransferSpeed = 0L,
                TimeRemaining = 0,
            },
        ]);
        (await afterDb.GetDownloadStatusAsync(episode.ToKey())).ShouldBe(DownloadStatus.Paused);
        (await afterDb.GetDownloadStatusAsync(season.ToKey())).ShouldBe(DownloadStatus.Paused);
        (await afterDb.GetDownloadStatusAsync(show.ToKey())).ShouldBe(DownloadStatus.Paused);

        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.IsDownloading(movingKey, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StopDownloadTaskJob(movingKey, It.IsAny<CancellationToken>(), true, It.IsAny<bool>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(x => x.IsDownloadFileMoving(downloadingKey, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(x => x.StopMoveDownloadFileJob(downloadingKey, It.IsAny<CancellationToken>()), Times.Never());
        calendar.Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    public async Task ShouldKeepMoveFinishedFileIntactAndPauseQueuedSibling_WhenPausingWholeShow()
    {
        // Arrange
        await SetupDatabase(45114, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var show = await dbContext.DownloadTaskTvShow.AsTracking().SingleAsync(CancellationToken);
        var season = await dbContext.DownloadTaskTvShowSeason.AsTracking().SingleAsync(CancellationToken);
        var episodes = await dbContext
            .DownloadTaskTvShowEpisode.AsTracking()
            .OrderBy(x => x.FullTitle)
            .ToListAsync(CancellationToken);
        var files = await dbContext
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .OrderBy(x => x.FullTitle)
            .ToListAsync(CancellationToken);

        episodes.Count.ShouldBe(2);
        files.Count.ShouldBe(2);
        files.Select(x => x.ParentId).ShouldBe([episodes[0].Id, episodes[1].Id]);
        var finished = files[0];
        var queued = files[1];
        var finishedEpisode = episodes[0];
        var queuedEpisode = episodes[1];
        var finishedKey = finished.ToKey();
        var queuedKey = queued.ToKey();

        finished.DownloadStatus = DownloadStatus.MoveFinished;
        finished.DataTotal = 5000;
        finished.DataReceived = 5000;
        finished.FileDataTransferred = 5000;
        finished.CurrentFileTransferBytesOffset = 5000;
        finished.DownloadSpeed = 1234;
        finished.FileTransferSpeed = 4321;
        finished.TimeRemaining = 50;
        queued.DownloadStatus = DownloadStatus.Queued;
        queued.DataTotal = 4000;
        queued.DataReceived = 1000;
        queued.FileDataTransferred = 0;
        queued.CurrentFileTransferBytesOffset = 0;
        queued.DownloadSpeed = 0;
        queued.FileTransferSpeed = 0;
        queued.TimeRemaining = 0;
        finishedEpisode.DownloadStatus = DownloadStatus.MoveFinished;
        queuedEpisode.DownloadStatus = DownloadStatus.Queued;
        show.DownloadStatus = season.DownloadStatus = DownloadStatus.MoveFinished;
        await dbContext.SaveChangesAsync(CancellationToken);

        var preDb = IDbContext;
        (await preDb.GetDownloadStatusAsync(finishedKey)).ShouldBe(DownloadStatus.MoveFinished);
        (await preDb.GetDownloadStatusAsync(queuedKey)).ShouldBe(DownloadStatus.Queued);
        (await preDb.GetDownloadStatusAsync(finishedEpisode.ToKey())).ShouldBe(DownloadStatus.MoveFinished);
        (await preDb.GetDownloadStatusAsync(queuedEpisode.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await preDb.GetDownloadStatusAsync(season.ToKey())).ShouldBe(DownloadStatus.MoveFinished);
        (await preDb.GetDownloadStatusAsync(show.ToKey())).ShouldBe(DownloadStatus.MoveFinished);

        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(queuedKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(show.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var afterDb = IDbContext;
        var afterFiles = await afterDb
            .DownloadTaskTvShowEpisodeFile.AsNoTracking()
            .OrderBy(x => x.FullTitle)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.DownloadStatus,
                x.DataTotal,
                x.DataReceived,
                x.FileDataTransferred,
                x.CurrentFileTransferBytesOffset,
                x.DownloadSpeed,
                x.FileTransferSpeed,
                x.TimeRemaining,
            })
            .ToListAsync(CancellationToken);
        afterFiles.ShouldBe([
            new
            {
                finished.Id,
                finished.ParentId,
                DownloadStatus = DownloadStatus.MoveFinished,
                DataTotal = 5000L,
                DataReceived = 5000L,
                FileDataTransferred = 5000L,
                CurrentFileTransferBytesOffset = 5000L,
                DownloadSpeed = 1234L,
                FileTransferSpeed = 4321L,
                TimeRemaining = 50,
            },
            new
            {
                queued.Id,
                queued.ParentId,
                DownloadStatus = DownloadStatus.Paused,
                DataTotal = 4000L,
                DataReceived = 1000L,
                FileDataTransferred = 0L,
                CurrentFileTransferBytesOffset = 0L,
                DownloadSpeed = 0L,
                FileTransferSpeed = 0L,
                TimeRemaining = 0,
            },
        ]);
        (await afterDb.GetDownloadStatusAsync(finishedEpisode.ToKey())).ShouldBe(DownloadStatus.MoveFinished);
        (await afterDb.GetDownloadStatusAsync(queuedEpisode.ToKey())).ShouldBe(DownloadStatus.Paused);
        (await afterDb.GetDownloadStatusAsync(season.ToKey())).ShouldBe(DownloadStatus.Paused);
        (await afterDb.GetDownloadStatusAsync(show.ToKey())).ShouldBe(DownloadStatus.Paused);

        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.IsDownloading(finishedKey, It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StopDownloadTaskJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        true,
                        It.IsAny<bool>()
                    ),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.IsDownloadFileMoving(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None), Times.Never());
        calendar.Verify(
            x => x.UpdateScheduledLimitsAsync(It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
