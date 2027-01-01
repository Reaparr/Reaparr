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
                        It.Is<PauseDownloadTaskCommand>(c =>
                            c.DownloadTaskGuid == downloadingKey.Id && c.AutoPause && c.DownloadOnly
                        ),
                        CancellationToken.None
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
            .Setup(x =>
                x.Send(new PauseDownloadTaskCommand(first.Id, true) { DownloadOnly = true }, CancellationToken.None)
            )
            .ReturnsAsync(Result.Fail(failure))
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(new PauseDownloadTaskCommand(second.Id, true) { DownloadOnly = true }, CancellationToken.None)
            )
            .ReturnsAsync(secondResult)
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(new PauseDownloadTaskCommand(last.Id, true) { DownloadOnly = true }, CancellationToken.None)
            )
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

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLeaveManualHoldUnchanged_WhenScheduleStopsActiveTransfers(bool manuallyPaused)
    {
        // Arrange
        await SetupDatabase(77933, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        await db
            .PlexServers.Where(x => x.Id == key.PlexServerId)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsDownloadsPausedByUser, manuallyPaused), CancellationToken);
        (await db.IsDownloadsPausedByUser(key.PlexServerId)).ShouldBe(manuallyPaused);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .ReturnsAsync([key])
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    new PauseDownloadTaskCommand(key.Id, true) { DownloadOnly = true, IsCustomSchedule = false },
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(
            new PausePlexServerDownloadsCommand(key.PlexServerId) { IsCustomSchedule = false }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.IsDownloadsPausedByUser(key.PlexServerId)).ShouldBe(manuallyPaused);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ServerDownloadControlProcessed(It.IsAny<int>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldRejectRequestWithoutPausing_WhenServerIdIsNotPositive(int serverId)
    {
        // Arrange
        await SetupDatabase(42215);

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(serverId));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Has404NotFoundError().ShouldBeFalse();

        (await IDbContext.PlexServers.SingleAsync(CancellationToken)).IsDownloadsPausedByUser.ShouldBeFalse();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ServerDownloadControlProcessed(It.IsAny<int>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReturnNotFoundWithoutMutation_WhenServerDoesNotExist()
    {
        // Arrange
        await SetupDatabase(42216);
        const int missingServerId = 999_999;

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(missingServerId));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());

        (await IDbContext.PlexServers.SingleAsync(CancellationToken)).IsDownloadsPausedByUser.ShouldBeFalse();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ServerDownloadControlProcessed(It.IsAny<int>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldNotStopJobsOrReportSuccess_WhenPauseUpdatesNoServer()
    {
        // Arrange
        await SetupDatabase(42219, config => config.PlexServerCount = 2);
        using var db = IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Select(x => x.IsDownloadsPausedByUser).ShouldBe([false, false]);
        // Simulate the target no longer matching the enabled-server filter at write time.
        await ((DbContext)db).Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER SkipPause BEFORE UPDATE OF IsDownloadsPausedByUser ON PlexServers
            WHEN OLD.Id = (SELECT MAX(Id) FROM PlexServers)
            BEGIN SELECT RAISE(IGNORE); END;
            """,
            CancellationToken
        );

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(servers[1].Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();
        using var after = IDbContext;
        var persisted = await after.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        persisted
            .Select(x => (x.Id, x.IsDownloadsPausedByUser))
            .ShouldBe([(servers[0].Id, false), (servers[1].Id, false)]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ServerDownloadControlProcessed(It.IsAny<int>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPauseServerAndStopEveryDownloadingJob_WhenMultipleDownloadsAreActive(bool retry)
    {
        // Arrange
        await SetupDatabase(42217, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var server = await db.PlexServers.AsNoTracking().SingleAsync(CancellationToken);
        var files = await db.DownloadTaskMovieFile.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files.Count.ShouldBe(3);
        if (retry)
            await db.PlexServers.ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            );
        (await db.IsDownloadsPausedByUser(server.Id)).ShouldBe(retry);
        var keys = files.Select(x => x.ToKey()).ToList();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(server.Id))
            .Returns(async () =>
            {
                using var observed = IDbContext;
                (
                    await observed.PlexServers.Select(x => x.IsDownloadsPausedByUser).SingleAsync(CancellationToken)
                ).ShouldBeTrue();
                return keys;
            })
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        foreach (var key in keys)
            executor
                .Setup(x =>
                    x.Send(new PauseDownloadTaskCommand(key.Id, true) { DownloadOnly = true }, CancellationToken.None)
                )
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(server.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.PlexServers.AsNoTracking().SingleAsync(CancellationToken)).IsDownloadsPausedByUser.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        executor.Verify();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.ServerDownloadControlProcessed(server.Id, TelemetryAction.Pause, true), Times.Once());
    }

    [Test]
    public async Task ShouldPauseOnlyRequestedServer_WhenAnotherServerExists()
    {
        // Arrange
        await SetupDatabase(42218, config => config.PlexServerCount = 2);
        var db = IDbContext;
        var servers = await db.PlexServers.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(2);
        var target = servers[1];
        var control = servers[0];
        servers.Select(x => x.IsDownloadsPausedByUser).ShouldBe([false, false]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(target.Id))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(control.Id))
            .ReturnsAsync([])
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PausePlexServerDownloadsCommand(target.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var after = await db.PlexServers.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after.Select(x => (x.Id, x.IsDownloadsPausedByUser)).ShouldBe([(control.Id, false), (target.Id, true)]);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<PauseDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(x => x.ServerDownloadControlProcessed(target.Id, TelemetryAction.Pause, true), Times.Once());
    }
}
