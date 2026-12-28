using Microsoft.Extensions.Hosting;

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
            config.TvShowEpisodeDownloadTasksCount = 5;
        });
        var db = IDbContext;
        var files = await db
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(5);
        var statuses = new[]
        {
            DownloadStatus.Downloading,
            DownloadStatus.Moving,
            DownloadStatus.MoveFinished,
            DownloadStatus.Paused,
            DownloadStatus.MovePaused,
        };
        for (var index = 0; index < statuses.Length; index++)
        {
            files[index].DownloadStatus = statuses[index];
            files[index].DataReceived = 512 + index;
            files[index].FileDataTransferred = 256 + index;
            files[index].DownloadSpeed = 100 + index;
            files[index].FileTransferSpeed = 200 + index;
            files[index].TimeRemaining = 30 + index;
            files[index].CurrentFileTransferBytesOffset = 128 + index;
        }
        db.Entry(files[4]).CurrentValues.SetValues(new { CreatedAt = files[1].CreatedAt.AddMinutes(-1) });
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
            .Select(x =>
                (x.ToKey(), x.ParentId, x.DataReceived, x.FileDataTransferred, x.CurrentFileTransferBytesOffset)
            )
            .ShouldBe(
                files.Select(x =>
                    (x.ToKey(), x.ParentId, x.DataReceived, x.FileDataTransferred, x.CurrentFileTransferBytesOffset)
                )
            );
        after
            .Select(x => (x.DownloadSpeed, x.FileTransferSpeed, x.TimeRemaining))
            .ShouldBe([(0L, 0L, 0), (0L, 0L, 0), (0L, 0L, 0), (103L, 203L, 33), (104L, 204L, 34)]);
        after[4].CreatedAt.ShouldBeLessThan(after[1].CreatedAt);
        calendar.Verify();
        after
            .Select(x => x.DownloadStatus)
            .ShouldBe([
                DownloadStatus.AutoPaused,
                DownloadStatus.AutoMovePaused,
                DownloadStatus.Completed,
                DownloadStatus.Paused,
                DownloadStatus.MovePaused,
            ]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.VerifyNoOtherCalls();
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var interrupted = files[1].ToKey();
        moves.Setup(x => x.StartMoveDownloadFileJob(interrupted, CancellationToken, null)).ReturnsAsync(Result.Ok());
        var scheduled = await Mock.Create<MoveDownloadFileJobQueue>().CheckMoveDownloadFileJobQueue(CancellationToken);
        scheduled.IsSuccess.ShouldBeTrue();
        scheduled.Errors.ShouldBeEmpty();
        moves.Verify(x => x.StartMoveDownloadFileJob(interrupted, CancellationToken, null), Times.Once());
        moves.VerifyNoOtherCalls();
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
