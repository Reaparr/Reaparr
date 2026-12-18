namespace Reaparr.Application.UnitTests;

public class PausePlexServerDownloadsCommandUnitTests : BaseCommandUnitTest<PausePlexServerDownloadsCommand>
{
    [Test]
    public async Task ShouldPauseServerAndStopAllActiveJobs()
    {
        // Arrange
        await SetupDatabase(42213, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.FirstAsync(CancellationToken)).Id;

        var movieFile = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);

        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == movieFile.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        var downloadingKey = movieFile.ToKey();

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(plexServerId))
            .ReturnsAsync([downloadingKey]);
        Mock.SetupCommand(It.IsAny<PauseDownloadTaskCommand>).ReturnsAsync(Result.Ok());

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(plexServerId));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.ServerDownloadControlProcessed(plexServerId, TelemetryAction.Pause, true), Times.Once());

        var server = await dbContext.PlexServers.GetAsync(plexServerId, CancellationToken);
        server.ShouldNotBeNull();
        server.IsDownloadsPausedByUser.ShouldBeTrue();

        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.GetCurrentlyDownloadingKeysByServer(plexServerId), Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == downloadingKey.Id),
                        CancellationToken
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepServerPausedAndReportFailuresUnlessCancelled_WhenStoppingActiveDownloads(bool cancelled)
    {
        // Arrange
        await SetupDatabase(42214, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var server = await db.PlexServers.AsNoTracking().SingleAsync(CancellationToken);
        server.IsDownloadsPausedByUser.ShouldBeFalse();
        var files = await db.DownloadTaskMovieFile.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files.Count.ShouldBe(3);
        var first = files[0].ToKey();
        var second = files[1].ToKey();
        var last = files[2].ToKey();
        var failure = new Error("Download still running");
        var secondResult = cancelled ? ResultExtensions.TaskIsCancelled("pause") : Result.Fail("Second stop failed");
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(server.Id))
            .ReturnsAsync([first, second, last])
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new PauseDownloadTaskCommand(first.Id), CancellationToken))
            .ReturnsAsync(Result.Fail(failure))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new PauseDownloadTaskCommand(second.Id), CancellationToken))
            .ReturnsAsync(secondResult)
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new PauseDownloadTaskCommand(last.Id), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(cancelled ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(server.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldBe([failure, secondResult.Errors.Single()]);
        (await db.PlexServers.AsNoTracking().SingleAsync(CancellationToken)).IsDownloadsPausedByUser.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        executor.Verify();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.ServerDownloadControlProcessed(server.Id, TelemetryAction.Pause, true), Times.Never());
    }
}
