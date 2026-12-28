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
            files[index].DownloadSpeed = 100 + index;
            files[index].FileTransferSpeed = 200 + index;
            files[index].TimeRemaining = 30 + index;
            files[index].FileDataTransferred = 256 + index;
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

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await db.DownloadTaskMovieFile.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.ParentId, x.DataReceived, x.FileDataTransferred, x.CurrentFileTransferBytesOffset))
            .ShouldBe(
                files.Select(x =>
                    (x.Id, x.ParentId, x.DataReceived, x.FileDataTransferred, x.CurrentFileTransferBytesOffset)
                )
            );
        after
            .Select(x => (x.DownloadSpeed, x.FileTransferSpeed, x.TimeRemaining))
            .ShouldBe([(0L, 0L, 0), (0L, 0L, 0), (0L, 0L, 0), (103L, 203L, 33)]);
        calendar.Verify();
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

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public async Task ShouldStopRecoveryAndReportCancellation_WhenCancelledDuringDispatch(int fileCount)
    {
        // Arrange
        await SetupDatabase(68134, config => config.MovieDownloadTasksCount = fileCount);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files.Count.ShouldBe(fileCount);
        var keys = files.Select(file => file.ToKey()).ToArray();
        foreach (var key in keys)
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading)).ShouldBe(1);

        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(key => keys.Contains(key)),
                    DownloadStatus.AutoPaused,
                    token
                )
            )
            .Callback(cts.Cancel)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), token);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        foreach (var key in keys)
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Downloading);
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.MoveError)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldPreserveSiblingStatusAndProgress_WhenRecoveringMovingMoviePart(DownloadStatus siblingStatus)
    {
        // Arrange
        await SetupDatabase(68120, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        var files = movie.Children.OrderBy(x => x.Id).ToArray();
        files.Length.ShouldBe(2);
        files[0].DownloadStatus = siblingStatus;
        files[0].DataReceived = 777;
        files[0].FileDataTransferred = 555;
        files[0].CurrentFileTransferBytesOffset = 333;
        files[1].DownloadStatus = DownloadStatus.Moving;
        files[1].DataReceived = 444;
        files[1].FileDataTransferred = 222;
        files[1].CurrentFileTransferBytesOffset = 111;
        await db.SaveChangesAsync(CancellationToken);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x =>
                x.TrackDownloadPausedAsync(files[1].Id, DownloadTaskType.MovieData, DownloadStatus.AutoMovePaused)
            )
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await db.DownloadTaskMovieFile.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x =>
                (
                    x.Id,
                    x.ParentId,
                    x.DownloadStatus,
                    x.DataReceived,
                    x.FileDataTransferred,
                    x.CurrentFileTransferBytesOffset
                )
            )
            .ShouldBe([
                (files[0].Id, movie.Id, siblingStatus, 777L, 555L, 333L),
                (files[1].Id, movie.Id, DownloadStatus.AutoMovePaused, 444L, 222L, 111L),
            ]);
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }
}
