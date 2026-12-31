using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class MoveDownloadFileJobQueueUnitTests : BaseUnitTest<MoveDownloadFileJobQueue>
{
    [Test]
    [Arguments(PlexMediaType.Movie, DownloadStatus.DownloadFinished)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MoveError)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.DownloadFinished)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.MoveError)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.DownloadFinished)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.MoveError)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.DownloadFinished)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.MoveError)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.DownloadFinished)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.MoveError)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.AutoMovePaused)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.AutoMovePaused)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.AutoMovePaused)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.AutoMovePaused)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.AutoMovePaused)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MovePaused)]
    public async Task ShouldScheduleOnlyReadyFilesAcrossAllFamilies_WhenCheckingMoveQueue(
        PlexMediaType type,
        DownloadStatus status
    )
    {
        // Arrange
        await SetupDatabase(88301, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 1;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoDownloadTasksCount = 1;
            config.OtherVideoFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var photoLibrary = await dbContext.PlexLibraries.SingleAsync(x => x.Type == PlexMediaType.PhotoAlbum);
        var album = FakeData
            .GetDownloadTaskPhotoFolder(new Seed(88301), config =>
            {
                config.PhotoImageDownloadTasksCount = 1;
            })
            .Generate();
        var photoFile = album.Files.Single();
        foreach (var node in new DownloadTaskBase[] { album, photoFile })
        {
            node.PlexServerId = photoLibrary.PlexServerId;
            node.PlexLibraryId = photoLibrary.Id;
        }
        dbContext.DownloadTaskPhotoFolders.Add(album);
        var files = new DownloadTaskFileBase[]
        {
            await dbContext.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken),
            await dbContext.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken),
            photoFile,
            await dbContext.DownloadTaskMusicTrackFiles.AsTracking().SingleAsync(CancellationToken),
            await dbContext.DownloadTaskOtherVideoFiles.AsTracking().SingleAsync(CancellationToken),
        };
        var createdAt = new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc);
        foreach (var file in files)
        {
            file.DownloadStatus = DownloadStatus.Queued;
        }
        var target = files.Single(x => x.MediaType == type);
        var readyControl = files.First(x => x.Id != target.Id);
        target.DownloadStatus = status;
        readyControl.DownloadStatus = status;
        await dbContext.SaveChangesAsync(CancellationToken);
        var controlCreatedAt = createdAt.AddMinutes(5);
        var queuedCreatedAt = createdAt.AddMinutes(-10);
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            set =>
                set.SetProperty(
                    x => x.CreatedAt,
                    x =>
                        x.Id == target.Id ? createdAt
                        : x.Id == readyControl.Id ? controlCreatedAt
                        : queuedCreatedAt
                ),
            CancellationToken
        );
        await dbContext.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            set =>
                set.SetProperty(
                    x => x.CreatedAt,
                    x =>
                        x.Id == target.Id ? createdAt
                        : x.Id == readyControl.Id ? controlCreatedAt
                        : queuedCreatedAt
                ),
            CancellationToken
        );
        await dbContext.DownloadTaskPhotoImageFiles.ExecuteUpdateAsync(
            set =>
                set.SetProperty(
                    x => x.CreatedAt,
                    x =>
                        x.Id == target.Id ? createdAt
                        : x.Id == readyControl.Id ? controlCreatedAt
                        : queuedCreatedAt
                ),
            CancellationToken
        );
        await dbContext.DownloadTaskMusicTrackFiles.ExecuteUpdateAsync(
            set =>
                set.SetProperty(
                    x => x.CreatedAt,
                    x =>
                        x.Id == target.Id ? createdAt
                        : x.Id == readyControl.Id ? controlCreatedAt
                        : queuedCreatedAt
                ),
            CancellationToken
        );
        await dbContext.DownloadTaskOtherVideoFiles.ExecuteUpdateAsync(
            set =>
                set.SetProperty(
                    x => x.CreatedAt,
                    x =>
                        x.Id == target.Id ? createdAt
                        : x.Id == readyControl.Id ? controlCreatedAt
                        : queuedCreatedAt
                ),
            CancellationToken
        );
        var before = files
            .Select(x =>
                (
                    x.Id,
                    x.DownloadStatus,
                    x.Id == target.Id ? createdAt
                    : x.Id == readyControl.Id ? controlCreatedAt
                    : queuedCreatedAt
                )
            )
            .OrderBy(x => x.Id)
            .ToArray();
        var expectedKey = target.ToKey();
        var eligible = status is DownloadStatus.DownloadFinished or DownloadStatus.AutoMovePaused;
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.StartMoveDownloadFileJob(It.Is<DownloadTaskKey>(key => key == expectedKey), CancellationToken)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(eligible ? Times.Once() : Times.Never());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                eligible ? Times.Once() : Times.Never()
            );
        var after = await dbContext
            .DownloadTaskMovieFile.Select(x => new
            {
                x.Id,
                x.DownloadStatus,
                x.CreatedAt,
            })
            .Concat(
                dbContext.DownloadTaskTvShowEpisodeFile.Select(x => new
                {
                    x.Id,
                    x.DownloadStatus,
                    x.CreatedAt,
                })
            )
            .Concat(
                dbContext.DownloadTaskPhotoImageFiles.Select(x => new
                {
                    x.Id,
                    x.DownloadStatus,
                    x.CreatedAt,
                })
            )
            .Concat(
                dbContext.DownloadTaskMusicTrackFiles.Select(x => new
                {
                    x.Id,
                    x.DownloadStatus,
                    x.CreatedAt,
                })
            )
            .Concat(
                dbContext.DownloadTaskOtherVideoFiles.Select(x => new
                {
                    x.Id,
                    x.DownloadStatus,
                    x.CreatedAt,
                })
            )
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        after.Select(x => (x.Id, x.DownloadStatus, x.CreatedAt)).ShouldBe(before);
    }

    [Test]
    public async Task ShouldReturnSuccessResult_WhenNoDownloadTaskIsReadyToMove()
    {
        // Arrange — tasks exist but none are in DownloadFinished state
        await SetupDatabase(9876, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 3;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        downloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never);

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert: returns success — "nothing to move" is not an error, just a no-op
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never
            );
    }

    [Test]
    public async Task ShouldNotRunFileMoveJob_WhenNoDownloadTaskIsAvailable()
    {
        // Arrange
        await SetupDatabase(9, config => config.PlexServerCount = 1);

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert: no task available is not an error, job is never started
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never
            );
    }

    [Test]
    public async Task ShouldReturnFailureResult_WhenStartMoveDownloadFileJobFails()
    {
        // Arrange
        await SetupDatabase(6661, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        downloadTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedKey = downloadTasks.Single().ToKey();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var startResult = Result.Fail("Scheduler failed to start job");
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.StartMoveDownloadFileJob(It.Is<DownloadTaskKey>(key => key == expectedKey), CancellationToken)
            )
            .ReturnsAsync(startResult)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert: the scheduler failure is propagated back to the caller
        result.ShouldNotBeNull();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.ShouldBe(startResult.Errors);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), CancellationToken), Times.Once);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
    }

    [Test]
    [Arguments(PlexServerDeletionState.Pending)]
    [Arguments(PlexServerDeletionState.Deleting)]
    [Arguments(PlexServerDeletionState.Failed)]
    [Arguments(PlexServerDeletionState.Active, false, true)]
    [Arguments(PlexServerDeletionState.Active, true, false)]
    public async Task ShouldSkipOlderMove_WhenItsFileIsHiddenFromTheWorker(
        PlexServerDeletionState state,
        bool serverEnabled = true,
        bool libraryEnabled = true
    )
    {
        // Arrange
        await SetupDatabase(88334, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var libraries = await db
            .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var movies = await db
            .DownloadTaskMovie.AsTracking()
            .IncludeAll()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        movies.Count.ShouldBe(2);
        for (var i = 0; i < movies.Count; i++)
        {
            new[] { movies[i] }.SetRelationshipIds(libraries[i].PlexServerId, libraries[i].Id);
            var file = movies[i].Children.Single();
            file.DownloadStatus = i == 0 ? DownloadStatus.DownloadFinished : DownloadStatus.AutoMovePaused;
            file.CurrentFileTransferBytesOffset = file.FileDataTransferred = 12 + i;
            db.Entry(file).Property(nameof(file.CreatedAt)).CurrentValue = DateTime.UnixEpoch.AddMinutes(i);
        }
        await db.SaveChangesAsync(CancellationToken);
        var hidden = movies[0].Children.Single().ToKey();
        var eligible = movies[1].Children.Single().ToKey();
        hidden.PlexServerId.ShouldNotBe(eligible.PlexServerId);
        if (!libraryEnabled)
            (
                await db
                    .PlexLibraries.Where(x => x.Id == hidden.PlexLibraryId)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsEnabled, false), CancellationToken)
            ).ShouldBe(1);
        (
            await db
                .PlexServers.Where(x => x.Id == hidden.PlexServerId)
                .ExecuteUpdateAsync(
                    u => u.SetProperty(x => x.DeletionState, state).SetProperty(x => x.IsEnabled, serverEnabled),
                    CancellationToken
                )
        ).ShouldBe(1);
        (await db.GetDownloadTaskFileAsync(hidden, CancellationToken)).ShouldBeNull();
        (await db.GetDownloadTaskFileAsync(eligible, CancellationToken)).ShouldNotBeNull().ToKey().ShouldBe(eligible);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var scheduler = Mock.Mock<IMoveDownloadFileScheduler>();
        scheduler
            .Setup(x => x.StartMoveDownloadFileJob(eligible, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = await db
            .DownloadTaskMovieFile.AsNoTracking()
            .OrderBy(x => x.CreatedAt)
            .ToArrayAsync(CancellationToken);
        saved
            .Select(x => (x.ToKey(), x.DownloadStatus, x.CurrentFileTransferBytesOffset, x.FileDataTransferred))
            .ShouldBe([
                (hidden, DownloadStatus.DownloadFinished, 12L, 12L),
                (eligible, DownloadStatus.AutoMovePaused, 13L, 13L),
            ]);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexServerDeletionState.Active)]
    [Arguments(PlexServerDeletionState.Pending)]
    public async Task ShouldMoveDisabledPhotosOnlyWhileServerIsActive_WhenCheckingMoveQueue(
        PlexServerDeletionState state
    )
    {
        // Arrange
        await SetupDatabase(88335, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var photo = await db.DownloadTaskPhotoImageFiles.AsTracking().SingleAsync(CancellationToken);
        var server = await db.PlexServers.AsTracking().SingleAsync(CancellationToken);
        var library = await db.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        var key = photo.ToKey();
        (key.PlexServerId, key.PlexLibraryId).ShouldBe((server.Id, library.Id));
        photo.DownloadStatus = DownloadStatus.AutoMovePaused;
        photo.FileDataTransferred = photo.CurrentFileTransferBytesOffset = 23;
        server.IsEnabled = library.IsEnabled = false;
        server.DeletionState = state;
        await db.SaveChangesAsync(CancellationToken);
        var visible = state == PlexServerDeletionState.Active;
        ((await db.GetDownloadTaskFileAsync(key, CancellationToken))?.ToKey()).ShouldBe(visible ? key : null);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var scheduler = Mock.Mock<IMoveDownloadFileScheduler>();
        scheduler
            .Setup(x => x.StartMoveDownloadFileJob(key, CancellationToken, null))
            .ReturnOk()
            .Verifiable(visible ? Times.Once() : Times.Never());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var saved = await db.DownloadTaskPhotoImageFiles.AsNoTracking().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (key, DownloadStatus.AutoMovePaused, 23L, 23L)
        );
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreferOldestDownloadTask_WhenBothAreEligibleToMove()
    {
        // Arrange — both a movie and a TV episode are DownloadFinished; the SUT must pick the oldest
        await SetupDatabase(1122, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieFileTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        var episodeFileTasks = await dbContext
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .ToListAsync(CancellationToken);
        episodeFileTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        var now = new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc);
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == movieFileTasks.First().Id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.CreatedAt, now.AddMinutes(10)),
                cancellationToken: CancellationToken
            );
        await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == episodeFileTasks.First().Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, now), cancellationToken: CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);

        var expectedKey = episodeFileTasks.First().ToKey();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        DownloadTaskKey? capturedKey = null;
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x =>
                x.StartMoveDownloadFileJob(It.Is<DownloadTaskKey>(key => key == expectedKey), CancellationToken)
            )
            .Callback<DownloadTaskKey, CancellationToken, long?>((k, _, _) => capturedKey = k)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert: the oldest file is preferred regardless of type
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), CancellationToken), Times.Once);
        capturedKey.ShouldNotBeNull();
        capturedKey.ShouldBe(expectedKey);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
    }

    [Test]
    public async Task ShouldScheduleDownloadFinished_WhenMoveErrorIsOlder()
    {
        // Arrange
        await SetupDatabase(7788, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken);
        movieFileTasks.SetDownloadStatus(DownloadStatus.MoveError);
        var episodeFileTasks = await dbContext
            .DownloadTaskTvShowEpisodeFile.AsTracking()
            .ToListAsync(CancellationToken);
        episodeFileTasks.SetDownloadStatus(DownloadStatus.DownloadFinished);
        await dbContext.SaveChangesAsync(CancellationToken);

        var now = new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc);
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == movieFileTasks.First().Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, now), cancellationToken: CancellationToken);
        await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == episodeFileTasks.First().Id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.CreatedAt, now.AddMinutes(10)),
                cancellationToken: CancellationToken
            );
        await dbContext.SaveChangesAsync(CancellationToken);

        var expectedKey = episodeFileTasks.First().ToKey();
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(expectedKey, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(x => x.StartMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), CancellationToken), Times.Once());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotScheduleWaitingMove_WhenHostIsStopping(bool stopsDuringSelection)
    {
        // Arrange
        await SetupDatabase(88333, config => config.MovieDownloadTasksCount = 2);
        var dbContext = IDbContext;
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            update => update.SetProperty(file => file.DownloadStatus, DownloadStatus.DownloadFinished),
            CancellationToken
        );
        var before = await dbContext
            .DownloadTaskMovieFile.OrderBy(file => file.Id)
            .Select(file => new
            {
                file.Id,
                file.DownloadStatus,
                file.CurrentFileTransferBytesOffset,
            })
            .ToListAsync(CancellationToken);
        before
            .Select(file => file.DownloadStatus)
            .ShouldBe([DownloadStatus.DownloadFinished, DownloadStatus.DownloadFinished]);
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();
        Mock.Mock<IHostApplicationLifetime>()
            .SetupSequence(x => x.ApplicationStopping)
            .Returns(stopsDuringSelection ? CancellationToken.None : stopping.Token)
            .Returns(stopping.Token);

        // Act
        var result = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken.None);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (
            await dbContext
                .DownloadTaskMovieFile.OrderBy(file => file.Id)
                .Select(file => new
                {
                    file.Id,
                    file.DownloadStatus,
                    file.CurrentFileTransferBytesOffset,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(before);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                scheduler =>
                    scheduler.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IHostApplicationLifetime>()
            .VerifyGet(x => x.ApplicationStopping, Times.Exactly(stopsDuringSelection ? 2 : 1));
    }

    [Test]
    public async Task ShouldSkipExecutingFileIdAndDeferChecksUntilLastDeferralReleases()
    {
        // Arrange
        await SetupDatabase(88410, config => config.MovieDownloadTasksCount = 2);
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMovieFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var now = new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc);
        files[0].DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(files[0]).Property(nameof(DownloadTaskBase.CreatedAt)).CurrentValue = now;
        files[1].DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(files[1]).Property(nameof(DownloadTaskBase.CreatedAt)).CurrentValue = now.AddMinutes(5);
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var scheduler = Mock.Mock<IMoveDownloadFileScheduler>();
        scheduler
            .Setup(x => x.StartMoveDownloadFileJob(files[1].ToKey(), CancellationToken, null))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartMoveDownloadFileJob(files[0].ToKey(), CancellationToken.None, null))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act: skipping executingFileId selects the next oldest task.
        var skipped = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken, executingFileId: files[0].Id);

        // Act: while deferred, checks do not schedule until the last deferral disposes.
        await using (Sut.DeferChecks())
        {
            await using (Sut.DeferChecks())
            {
                var deferred = await Sut.CheckMoveDownloadFileJobQueue(CancellationToken);
                (deferred.IsSuccess, deferred.Errors.Count).ShouldBe((true, 0));
            }
            scheduler.Verify(
                x => x.StartMoveDownloadFileJob(files[0].ToKey(), It.IsAny<CancellationToken>(), It.IsAny<long?>()),
                Times.Never()
            );
        }

        // Assert
        (skipped.IsSuccess, skipped.Errors.Count).ShouldBe((true, 0));
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }
}
