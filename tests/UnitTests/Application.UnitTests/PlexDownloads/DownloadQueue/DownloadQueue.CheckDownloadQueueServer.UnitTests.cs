namespace Reaparr.Application.UnitTests;

public class DownloadQueueCheckDownloadQueueUnitTests : BaseUnitTest<DownloadQueue>
{
    public DownloadQueueCheckDownloadQueueUnitTests() =>
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());

    [Test]
    public async Task ShouldHaveNoUpdates_WhenGivenAnEmptyList()
    {
        // Arrange
        await SetupDatabase(54691);

        // Act
        var result = await Sut.CheckDownloadQueue([], CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain("plexServerIds");
        Sut.IsBusy.ShouldBeFalse();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldHaveNoStartCommands_WhenServerIsAlreadyDownloading(bool schedulerStillActive)
    {
        await SetupDatabase(78970, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        // Arrange
        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Where(x => x.PlexServerId == 1)
            .IncludeAll()
            .ToListAsync(CancellationToken);

        var resumable = downloadTasks[0].Children.Single().ToKey();
        var active = downloadTasks[1].Children.Single().ToKey();
        (await dbContext.SetDownloadStatus(resumable, DownloadStatus.AutoPaused)).ShouldBe(1);
        (await dbContext.SetDownloadStatus(active, DownloadStatus.Downloading)).ShouldBe(1);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync(schedulerStillActive ? [active] : []);
        // Act
        var result = await Sut.CheckDownloadQueueServer(1);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldContain(
                schedulerStillActive ? "server is already downloading" : "already a downloadTask downloading"
            );
        result.ValueOrDefault.ShouldBeNull();
        (await dbContext.GetDownloadStatusAsync(resumable)).ShouldBe(DownloadStatus.AutoPaused);
        (await dbContext.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.Downloading);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotStartNextDownloadTask_WhenJobIsStillRunningBeforeDatabaseStatusIsDownloading(
        bool priorJobStillRegistered
    )
    {
        // Arrange
        await SetupDatabase(78971, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var prior = files[0].ToKey();
        var active = files[1].ToKey();
        (await db.SetDownloadStatus(prior, DownloadStatus.Moving, DownloadStatus.Queued)).ShouldBe(1);
        files[1].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        files[2].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(active.PlexServerId))
            .ReturnsAsync(priorJobStillRegistered ? [prior, active] : [active])
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(active.PlexServerId, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ValueOrDefault.ShouldBeNull();
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldBe("Cannot select the next download task because server is already downloading one");
        var remaining = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe([
                (prior, DownloadStatus.Moving),
                (active, DownloadStatus.Queued),
                (files[2].ToKey(), DownloadStatus.Queued),
            ]);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldStartDownloadTask_WhenAnotherServerHasActiveDownloadJob()
    {
        // Arrange
        await SetupDatabase(78972, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var otherLibrary = await dbContext
            .PlexLibraries.OrderByDescending(x => x.PlexServerId)
            .FirstAsync(CancellationToken);
        var movedTask = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderByDescending(x => x.Id)
            .FirstAsync(CancellationToken);
        new List<DownloadTaskMovie> { movedTask }.SetRelationshipIds(otherLibrary.PlexServerId, otherLibrary.Id);
        await dbContext.SaveChangesAsync(CancellationToken);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var serverIds = downloadTasks.Select(x => x.PlexServerId).Distinct().Order().ToArray();
        serverIds.Length.ShouldBe(2);

        var activeServerId = serverIds[0];
        var targetServerId = serverIds[1];
        var activeTask = downloadTasks.First(x => x.PlexServerId == activeServerId).Children[0];
        var targetTask = downloadTasks.First(x => x.PlexServerId == targetServerId).Children[0];
        activeTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        targetTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);

        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(activeServerId)).ReturnsAsync([activeTask.ToKey()]);
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(targetServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(targetTask.ToKey(), CancellationToken))
            .ReturnOk()
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(targetServerId, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().ToKey().ShouldBe(targetTask.ToKey());
        (await dbContext.GetDownloadStatusAsync(activeTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(targetTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnSuccessWithoutScheduling_WhenNoTasksAreAvailable()
    {
        // Arrange
        await SetupDatabase(70114, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var serverId = await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var file = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await dbContext.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused);
        (await dbContext.GetDownloadTaskStatusAsync(file.ToKey(), CancellationToken)).ShouldBe(DownloadStatus.Paused);

        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId)).ReturnsAsync([]).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var result = await Sut.CheckDownloadQueueServer(serverId, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBeNull();
        scheduler.Verify();
    }

    [Test]
    public async Task ShouldLeaveFileEligibleForReconnect_WhenServerDisconnectsDuringSchedulerLookup()
    {
        // Arrange
        await SetupDatabase(70115, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var statuses = db.PlexServerStatuses.Where(x => x.PlexServerId == key.PlexServerId);
        (await db.IsServerOnline(key.PlexServerId)).ShouldBeTrue();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .Returns(async () =>
            {
                await statuses.ExecuteUpdateAsync(p => p.SetProperty(x => x.IsSuccessful, false), CancellationToken);
                return [];
            })
            .Verifiable(Times.Once());
        var queue = Sut;

        // Act
        var disconnected = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);

        // Assert
        disconnected.IsFailed.ShouldBeTrue();
        disconnected.Errors.ShouldHaveSingleItem().Message.ShouldContain("offline");
        disconnected.ValueOrDefault.ShouldBeNull();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();

        await statuses.ExecuteUpdateAsync(p => p.SetProperty(x => x.IsSuccessful, true), CancellationToken);
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId)).ReturnsAsync([]);
        scheduler.Setup(x => x.StartDownloadTaskJob(key, CancellationToken)).ReturnOk().Verifiable(Times.Once());
        var reconnected = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        reconnected.IsSuccess.ShouldBeTrue();
        reconnected.Errors.ShouldBeEmpty();
        reconnected.Value.ShouldNotBeNull().ToKey().ShouldBe(key);
        scheduler.Verify(x => x.StartDownloadTaskJob(key, CancellationToken), Times.Once());
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldSkipWithoutCooldown_WhenServerIsPausedOrDisabledDuringSchedulerLookup(bool pause)
    {
        // Arrange
        await SetupDatabase(70116, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        (await db.IsServerOnline(key.PlexServerId)).ShouldBeTrue();
        var server = db.PlexServers.IgnoreIsEnabledFilter().Where(x => x.Id == key.PlexServerId);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .Returns(async () =>
            {
                await server.ExecuteUpdateAsync(
                    p => p.SetProperty(x => x.IsDownloadsPausedByUser, pause).SetProperty(x => x.IsEnabled, pause),
                    CancellationToken
                );
                return [];
            })
            .Verifiable(Times.Once());
        var queue = Sut;

        // Act
        var blocked = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);

        // Assert
        blocked.IsSuccess.ShouldBeTrue();
        blocked.Errors.ShouldBeEmpty();
        blocked.Value.ShouldBeNull();
        (await db.IsDownloadsPausedByUser(key.PlexServerId)).ShouldBe(pause);
        (await db.IsServerDisabled(key.PlexServerId)).ShouldBe(!pause);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();

        await server.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsDownloadsPausedByUser, false).SetProperty(x => x.IsEnabled, true),
            CancellationToken
        );
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId)).ReturnsAsync([]);
        scheduler.Setup(x => x.StartDownloadTaskJob(key, CancellationToken)).ReturnOk();
        var resumed = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        resumed.IsSuccess.ShouldBeTrue();
        resumed.Errors.ShouldBeEmpty();
        resumed.Value.ShouldNotBeNull().ToKey().ShouldBe(key);
        scheduler.Verify(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId), Times.Exactly(2));
        scheduler.Verify(x => x.StartDownloadTaskJob(key, CancellationToken), Times.Once());
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRecheckDetectedZoneBeforeDispatch_WhenLocationChangesDuringSchedulerLookup()
    {
        // Arrange
        await SetupDatabase(77932, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        server.Id.ShouldBe(key.PlexServerId);
        server.LocationTimeZone.ShouldBeNull();
        var settings = Mock.Container.Resolve<IUserSettings>();
        settings.DateTimeSettings.TimeZone = "UTC";
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("", server.MachineIdentifier) with
            {
                DownloadSchedule = new ServerDownloadSchedule
                {
                    Enabled = true,
                    Days = new() { ["Thursday"] = new() { ["09:00"] = DownloadSchedule.Pause } },
                },
            }
        );
        var clock = new Mock<TimeProvider>();
        clock.Setup(x => x.GetUtcNow()).Returns(DateTimeOffset.UnixEpoch);
        using var calendar = Mock.Create<ServerDownloadCalendar>(new NamedParameter("clock", clock.Object));
        var queue = Mock.Create<DownloadQueue>(
            new NamedParameter("timeProvider", clock.Object),
            new NamedParameter("calendar", calendar)
        );
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(server.Id))
            .Returns(async () =>
            {
                await db.PlexServers.ExecuteUpdateAsync(
                    p => p.SetProperty(x => x.LocationTimeZone, "Asia/Tokyo"),
                    CancellationToken
                );
                return [];
            })
            .Verifiable(Times.Once());

        // Act
        var result = await queue.CheckDownloadQueueServer(server.Id, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotStartDownloads_WhenServerIsPausedByUser()
    {
        // Arrange
        await SetupDatabase(70112, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.AsTracking().FirstAsync(CancellationToken);
        server.IsDownloadsPausedByUser = true;
        await dbContext.SaveChangesAsync(CancellationToken);

        (await dbContext.IsDownloadsPausedByUser(server.Id)).ShouldBeTrue();

        // Act
        var result = await Sut.CheckDownloadQueueServer(server.Id, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSkipDownloadQueue_WhenServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(70113, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken);

        await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == server.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);

        (await dbContext.IsServerDisabled(server.Id)).ShouldBeTrue();

        // Act
        var result = await Sut.CheckDownloadQueueServer(server.Id, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldHaveOneDownloadTaskStarted_WhenGivenMovieDownloadTasks()
    {
        // Arrange
        await SetupDatabase(5000, config =>
        {
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([]);

        // Act
        var result = await Sut.CheckDownloadQueueServer(downloadTasks[0].PlexServerId);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var startedDownloadTask = downloadTasks[0].Children[0];
        result.Value.ShouldNotBeNull().Id.ShouldBe(startedDownloadTask.Id);
    }

    [Test]
    public async Task ShouldHaveNextQueuedDownloadTask_WhenGivenAMovieDownloadTasksWithCompleted()
    {
        // Arrange
        await SetupDatabase(45430, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var movies = await db
            .DownloadTaskMovie.AsTracking()
            .IncludeAll()
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(CancellationToken);
        movies[0].SetDownloadStatus(DownloadStatus.Completed);
        await db.SaveChangesAsync(CancellationToken);
        var completed = movies[0].Children.Single().ToKey();
        var next = movies[1].Children.Single().ToKey();
        var later = movies[2].Children.Single().ToKey();
        (await db.GetDownloadStatusAsync(completed)).ShouldBe(DownloadStatus.Completed);
        (await db.GetDownloadStatusAsync(next)).ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(later)).ShouldBe(DownloadStatus.Queued);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(next.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.StartDownloadTaskJob(next, CancellationToken)).ReturnOk().Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(next.PlexServerId, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().ToKey().ShouldBe(next);
        (await db.GetDownloadStatusAsync(completed)).ShouldBe(DownloadStatus.Completed);
        (await db.GetDownloadStatusAsync(next)).ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(later)).ShouldBe(DownloadStatus.Queued);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldHaveNextQueuedDownloadTask_WhenGivenATvShowsDownloadTasksWithCompleted()
    {
        // Arrange
        await SetupDatabase(25225, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 2;
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 2;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var shows = await db
            .DownloadTaskTvShow.AsTracking()
            .IncludeAll()
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(CancellationToken);
        shows[0].SetDownloadStatus(DownloadStatus.Completed);
        var seasons = shows[1].Children.OrderBy(x => x.CreatedAt).ToArray();
        seasons[0].SetDownloadStatus(DownloadStatus.Completed);
        var episodes = seasons[1].Children.OrderBy(x => x.CreatedAt).ToArray();
        episodes[0].Children.SetDownloadStatus(DownloadStatus.Completed);
        await db.SaveChangesAsync(CancellationToken);
        var next = episodes[1].Children.Single().ToKey();
        var files = await db.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files.Count.ShouldBe(8);
        files.Where(x => x.DownloadStatus == DownloadStatus.Queued).ShouldHaveSingleItem().ToKey().ShouldBe(next);
        files.Where(x => x.Id != next.Id).ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Completed);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(next.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.StartDownloadTaskJob(next, CancellationToken)).ReturnOk().Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(next.PlexServerId, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().ToKey().ShouldBe(next);
        var remaining = await db.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining.Select(x => (x.ToKey(), x.DownloadStatus)).ShouldBe(files.Select(x => (x.ToKey(), x.DownloadStatus)));
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.Moving)]
    [Arguments(DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.AutoMovePaused)]
    [Arguments(DownloadStatus.MoveError)]
    [Arguments(DownloadStatus.MoveFinished)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldStartNextDownloadTask_WhenPriorJobIsStillRegisteredAfterDownloadFinished(
        DownloadStatus status
    )
    {
        // Arrange: Quartz still reports the prior download while the move pipeline advances it.
        await SetupDatabase(88234, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var prior = files[0].ToKey();
        var finished = files[1].ToKey();
        var next = files[2].ToKey();
        (await db.SetDownloadStatus(prior, status, DownloadStatus.Queued)).ShouldBe(1);
        (await db.SetDownloadStatus(finished, DownloadStatus.Completed, DownloadStatus.Queued)).ShouldBe(1);
        files[2].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(next.PlexServerId))
            .ReturnsAsync([finished, prior])
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.StartDownloadTaskJob(next, CancellationToken)).ReturnOk().Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(next.PlexServerId, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().ToKey().ShouldBe(next);
        result.Value.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var remaining = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe([(prior, status), (finished, DownloadStatus.Completed), (next, DownloadStatus.Queued)]);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotStartNextDownloadTask_WhenJobIsStillRunningAndDatabaseStatusIsDownloading()
    {
        // Arrange
        // A previous transfer may still be registered alongside the active download.
        await SetupDatabase(66451, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        using var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var prior = files[0].ToKey();
        var active = files[1].ToKey();
        var next = files[2].ToKey();
        (await db.SetDownloadStatus(prior, DownloadStatus.Moving, DownloadStatus.Queued)).ShouldBe(1);
        (await db.SetDownloadStatus(active, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(active.PlexServerId))
            .ReturnsAsync([prior, active])
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(active.PlexServerId, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result
            .Errors.Single()
            .Message.ShouldBe("Cannot select the next download task because server is already downloading one");
        result.ValueOrDefault.ShouldBeNull();
        var remaining = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe([
                (prior, DownloadStatus.Moving),
                (active, DownloadStatus.Downloading),
                (next, DownloadStatus.Queued),
            ]);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReadOnlyEligibleFilesAndPreserveMixedMediaSelectionOrder()
    {
        // Arrange
        await SetupDatabase(88410, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 12;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 2;
            config.TvShowEpisodeDownloadTasksCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 2;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 2;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var original = await db.GetAllDownloadTasksByServerAsync(serverId, cancellationToken: CancellationToken);
        var files = original.Flatten(x => x.Children).Where(x => x.IsDownloadable).ToArray();
        var eligible = files.Where(x => x.DownloadTaskType != DownloadTaskType.MovieData).ToArray();
        eligible
            .Select(x => x.DownloadTaskType)
            .Distinct()
            .Order()
            .ShouldBe(
                new[]
                {
                    DownloadTaskType.EpisodeData,
                    DownloadTaskType.MusicTrackData,
                    DownloadTaskType.PhotoAsset,
                    DownloadTaskType.OtherVideoData,
                }.Order()
            );
        foreach (var file in files.Where(x => x.DownloadTaskType == DownloadTaskType.MovieData))
            await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Completed);
        var full = await db.GetAllDownloadTasksByServerAsync(serverId, cancellationToken: CancellationToken);
        var expected = Sut.GetNextDownloadTask(full, out _).Value.ShouldNotBeNull().ToKey();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(serverId)).ReturnsAsync([]).Verifiable(Times.Once());
        scheduler.Setup(x => x.StartDownloadTaskJob(expected, CancellationToken)).ReturnOk().Verifiable(Times.Once());

        // Act
        var candidates = await db.GetDownloadQueueCandidatesAsync(serverId, [DownloadStatus.Queued], CancellationToken);
        var result = await Sut.CheckDownloadQueueServer(serverId, CancellationToken);

        // Assert
        candidates
            .Flatten(x => x.Children)
            .Where(x => x.IsDownloadable)
            .Select(x => x.Id)
            .ShouldBe(eligible.Select(x => x.Id));
        candidates.Count.ShouldBeLessThan(full.Count);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().ToKey().ShouldBe(expected);
        scheduler.Verify();
    }

    [Test]
    public async Task ShouldNotStartNextDownloadTask_WhenActiveJobFileWasDeleted()
    {
        // Arrange: the Quartz job is still registered, but its persisted file row was already removed.
        await SetupDatabase(88235, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files.Count.ShouldBe(3);
        var activeKey = files[0].ToKey();
        (
            await db.DownloadTaskMovieFile.Where(x => x.Id == activeKey.Id).ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(activeKey.PlexServerId))
            .ReturnsAsync([activeKey])
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckDownloadQueueServer(activeKey.PlexServerId, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ValueOrDefault.ShouldBeNull();
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldBe("Cannot select the next download task because server is already downloading one");
        var remaining = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe(files.Skip(1).Select(x => (x.ToKey(), DownloadStatus.Queued)));
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldReturnInvalidId_WhenServerIdIsNotPositive(int serverId)
    {
        // Arrange
        await SetupDatabase(88236);

        // Act
        var result = await Sut.CheckDownloadQueueServer(serverId, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ValueOrDefault.ShouldBeNull();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Message.ShouldBe($"The plexServerId parameter has an invalid id of {serverId}");
        error.Metadata[ResultExtensions.StatusCodeName].ShouldBe(400);
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }
}
