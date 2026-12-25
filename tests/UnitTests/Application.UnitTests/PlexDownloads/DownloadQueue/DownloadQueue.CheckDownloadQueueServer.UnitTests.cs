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
        Sut.Setup();
        var result = await Sut.CheckDownloadQueue([]);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBeGreaterThan(0);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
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
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        // Arrange
        // Set up a task that's actually downloading in the database
        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Where(x => x.PlexServerId == 1)
            .IncludeAll()
            .ToListAsync(CancellationToken);

        var firstMovieDownloadTask = downloadTasks[0];
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == firstMovieDownloadTask.Children.First().Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync(schedulerStillActive ? [firstMovieDownloadTask.Children.First().ToKey()] : []);
        // Act
        var result = await Sut.CheckDownloadQueueServer(1);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldContain(
                schedulerStillActive ? "server is already downloading" : "already a downloadTask downloading"
            );
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldNotStartNextDownloadTask_WhenJobIsStillRunningBeforeDatabaseStatusIsDownloading()
    {
        // Arrange
        await SetupDatabase(78971, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var activeTask = downloadTasks[0].Children[0];
        activeTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([activeTask.ToKey()]);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();

        // Act
        var result = await Sut.CheckDownloadQueueServer(activeTask.PlexServerId);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBeGreaterThan(0);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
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

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .Returns(
                (int serverId) =>
                    Task.FromResult<List<DownloadTaskKey>>(serverId == activeServerId ? [activeTask.ToKey()] : [])
            );
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();

        // Act
        var result = await Sut.CheckDownloadQueueServer(targetServerId);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.PlexServerId.ShouldBe(targetServerId);
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x =>
                    x.StartDownloadTaskJob(
                        It.Is<DownloadTaskKey>(key => key.PlexServerId == targetServerId),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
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

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();

        // Act
        var result = await Sut.CheckDownloadQueueServer(server.Id);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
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

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(It.IsAny<int>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Never());

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk()
            .Verifiable(Times.Never());

        // Act
        var result = await Sut.CheckDownloadQueueServer(server.Id);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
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
            config.MovieCount = 10;
            config.MovieDownloadTasksCount = 5;
        });

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Completed);
        await IDbContext.SaveChangesAsync(CancellationToken);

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
        downloadTasks[0].Children[0].DownloadTaskType.ShouldBe(DownloadTaskType.MovieData);
        result.Value.ShouldNotBeNull().Id.ShouldBe(downloadTasks[0].Children[0].Id);
    }

    [Test]
    public async Task ShouldHaveNextQueuedDownloadTask_WhenGivenATvShowsDownloadTasksWithCompleted()
    {
        // Arrange
        await SetupDatabase(25225, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.TvShowCount = 10;
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 2;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });
        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Completed);
        await IDbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([]);

        // Act
        var result = await Sut.CheckDownloadQueueServer(1);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull().Id.ShouldBe(downloadTasks[0].Children[0].Children[0].Children[0].Id);
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.Moving)]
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

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Where(x => x.PlexServerId == 1)
            .IncludeAll()
            .ToListAsync(CancellationToken);

        // The active Quartz key refers to the file-level task.
        var firstMovieDownloadTask = downloadTasks[0];
        var firstFileTaskId = firstMovieDownloadTask.Children.First().Id;
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == firstFileTaskId)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DownloadStatus, status), CancellationToken);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([firstMovieDownloadTask.Children.First().ToKey()]);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();

        // Act
        var result = await Sut.CheckDownloadQueueServer(1);

        // Assert
        // Should succeed and start the next queued task (any queued task that's not the finished one)
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Id.ShouldNotBe(firstFileTaskId);
        result.Value.DownloadStatus.ShouldBe(DownloadStatus.Queued);

        // Verify that StartDownloadTaskJob was called
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Once
            );
    }

    [Test]
    public async Task ShouldNotStartNextDownloadTask_WhenJobIsStillRunningAndDatabaseStatusIsDownloading()
    {
        // Arrange
        // This test verifies that we still block when a task is actively downloading
        await SetupDatabase(66451, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Where(x => x.PlexServerId == 1)
            .IncludeAll()
            .ToListAsync(CancellationToken);

        // Set the first task to Downloading (actively downloading)
        var firstMovieDownloadTask = downloadTasks[0];
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == firstMovieDownloadTask.Children.First().Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([firstMovieDownloadTask.Children.First().ToKey()]);

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnOk();

        // Act
        var result = await Sut.CheckDownloadQueueServer(1);

        // Assert
        // Should fail because there's an active download
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBeGreaterThan(0);

        // Verify that StartDownloadTaskJob was NOT called
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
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
