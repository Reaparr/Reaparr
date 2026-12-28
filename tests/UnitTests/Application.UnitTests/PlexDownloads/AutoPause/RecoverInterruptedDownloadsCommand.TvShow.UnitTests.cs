namespace Reaparr.Application.UnitTests;

public class RecoverInterruptedDownloadsCommandTvShowUnitTests : BaseUnitTest<RecoverInterruptedDownloadsCommandHandler>
{
    [Test]
    public async Task ShouldRecoverInterruptedTvShowEpisodeFiles_WhenActiveStatusesExist()
    {
        // Arrange
        await SetupDatabase(68115, config =>
        {
            config.PlexServerCount = 1;
            config.TvShowCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 4;
        });
        var db = IDbContext;
        var files = await db
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(4);
        var statuses = new[]
        {
            DownloadStatus.Downloading,
            DownloadStatus.Moving,
            DownloadStatus.MoveFinished,
            DownloadStatus.Paused,
        };
        for (var index = 0; index < statuses.Length; index++)
        {
            files[index].DownloadStatus = statuses[index];
            files[index].DataReceived = 512 + index;
            files[index].CurrentFileTransferBytesOffset = 128 + index;
        }
        await db.SaveChangesAsync(CancellationToken);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await db
            .DownloadTaskTvShowEpisodeFile.AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.ParentId, x.DataReceived, x.CurrentFileTransferBytesOffset))
            .ShouldBe(files.Select(x => (x.Id, x.ParentId, x.DataReceived, x.CurrentFileTransferBytesOffset)));
        calendar.Verify();
        after
            .Select(x => x.DownloadStatus)
            .ShouldBe([
                DownloadStatus.AutoPaused,
                DownloadStatus.AutoMovePaused,
                DownloadStatus.Completed,
                DownloadStatus.Paused,
            ]);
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
    }

    [Test]
    public async Task ShouldNotDispatchStatusChanges_WhenTvShowEpisodeFilesAreAlreadyIdle()
    {
        // Arrange
        await SetupDatabase(68116, config =>
        {
            config.PlexServerCount = 1;
            config.TvShowCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var files = await IDbContext.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == files[0].Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused), CancellationToken);
        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == files[1].Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.MovePaused),
                CancellationToken
            );

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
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
    }
}
