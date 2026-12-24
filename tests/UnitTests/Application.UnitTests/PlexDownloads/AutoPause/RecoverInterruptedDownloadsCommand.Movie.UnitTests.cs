using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class RecoverInterruptedDownloadsCommandMovieUnitTests : BaseUnitTest<RecoverInterruptedDownloadsCommandHandler>
{
    [Test]
    public async Task ShouldRecoverInterruptedMovieFiles_WhenActiveStatusesExist()
    {
        // Arrange
        await SetupDatabase(68111, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 4;
        });
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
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
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadPausedAsync(files[0].Id, DownloadTaskType.MovieData, DownloadStatus.AutoPaused))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        notifications
            .Setup(x =>
                x.TrackDownloadPausedAsync(files[1].Id, DownloadTaskType.MovieData, DownloadStatus.AutoMovePaused)
            )
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new UpdateScheduledDownloadLimitsCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await db.DownloadTaskMovieFile.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.ParentId, x.DataReceived, x.CurrentFileTransferBytesOffset))
            .ShouldBe(files.Select(x => (x.Id, x.ParentId, x.DataReceived, x.CurrentFileTransferBytesOffset)));
        Mock.Mock<ICommandExecutor>().Verify();
        notifications.Verify();
        // Recovery has no verified moved output from which to publish a completion notification.
        notifications.VerifyNoOtherCalls();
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
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.VerifyNoOtherCalls();

        // Boot checks the move queue only after recovery and scheduler setup have finished.
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var interrupted = files[1].ToKey();
        moves.Setup(x => x.StartMoveDownloadFileJob(interrupted, CancellationToken)).ReturnsAsync(Result.Ok());
        var scheduled = await Mock.Create<MoveDownloadFileJobQueue>().CheckMoveDownloadFileJobQueue(CancellationToken);
        scheduled.IsSuccess.ShouldBeTrue();
        scheduled.Errors.ShouldBeEmpty();
        moves.Verify(x => x.StartMoveDownloadFileJob(interrupted, CancellationToken), Times.Once());
        moves.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotDispatchStatusChanges_WhenMovieFilesAreAlreadyIdle()
    {
        // Arrange
        await SetupDatabase(68114, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        var files = await IDbContext.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == files[0].Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused), CancellationToken);
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == files[1].Id)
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

    [Test]
    public async Task ShouldReturnFailure_WhenAResetDoesNotPersist()
    {
        // Arrange
        await SetupDatabase(68117, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = files[0].ToKey();
        var control = files[1].ToKey();
        (await db.SetDownloadStatus(target, DownloadStatus.Downloading)).ShouldBe(1);
        (await db.SetDownloadStatus(control, DownloadStatus.Moving)).ShouldBe(1);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(target, DownloadStatus.AutoPaused, CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(control, DownloadStatus.AutoMovePaused, CancellationToken))
            .Returns(() => db.SetDownloadStatus(control, DownloadStatus.AutoMovePaused))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().Message.ShouldBe("Failed to recover 1 interrupted download task(s)");
        (await db.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Downloading);
        (await db.GetDownloadStatusAsync(control)).ShouldBe(DownloadStatus.AutoMovePaused);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }
}
