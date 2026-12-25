namespace Reaparr.Application.UnitTests;

public class DeleteDownloadTaskFilesCommandUnitTests : BaseCommandUnitTest<DeleteDownloadTaskFilesCommand>
{
    [Test]
    public async Task ShouldDeletePlainFileFromDownloadDirectory_WhenTaskIsCompleted()
    {
        // Arrange
        await SetupDatabase(84001, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);

        // Completed tasks have the plain file (no .reaptemp) in the download directory.
        var plainFilePath = movieFileTask.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs => fs.AddFile(plainFilePath, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(plainFilePath).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldDeleteReapTempFileFromDownloadDirectory_WhenFileHasTempSuffix()
    {
        // Arrange
        await SetupDatabase(84002, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);

        // Active download: file still has .reaptemp suffix.
        var reapTempPath = movieFileTask.DownloadFilePath;
        SetupFileSystem(fs => fs.AddFile(reapTempPath, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(reapTempPath).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldDeleteBothReapTempAndPlainFiles_WhenBothExist()
    {
        // Arrange
        await SetupDatabase(84014, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);

        var reapTempPath = movieFileTask.DownloadFilePath;
        var plainPath = reapTempPath.RemoveReapTempSuffix();
        var destination = movieFileTask.DestinationFilePath;
        var directory = movieFileTask.DestinationDirectory;
        directory.ShouldNotBeNullOrEmpty();
        var stage = Path.Combine(directory, $".{movieFileKey.Id:N}{FilePathExtensions.TempDownloadFileSuffix}");
        var sibling = Path.Combine(directory, $".{Guid.Empty:N}{FilePathExtensions.TempDownloadFileSuffix}");
        byte[] previous = [17, 18];
        byte[] unrelated = [21, 22];

        SetupFileSystem(fs =>
        {
            fs.AddFile(reapTempPath, new MockFileData([]));
            fs.AddFile(plainPath, new MockFileData([]));
            fs.AddFile(stage, new MockFileData(new byte[] { 1, 2 }));
            fs.AddFile(destination, new MockFileData(previous));
            fs.AddFile(sibling, new MockFileData(unrelated));
        });

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(reapTempPath).ShouldBeFalse();
        file.Exists(plainPath).ShouldBeFalse();
        file.Exists(stage).ShouldBeFalse();
        (await file.ReadAllBytesAsync(destination, CancellationToken)).ShouldBe(previous);
        (await file.ReadAllBytesAsync(sibling, CancellationToken)).ShouldBe(unrelated);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldOnlyDiscardResumeDataAfterSourceDeletion_WhenMoveCleanupFails(bool sourceLocked)
    {
        await SetupDatabase(84021, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.AutoMovePaused;
        task.DataReceived = task.DataTotal = 4;
        task.FileDataTransferred = task.CurrentFileTransferBytesOffset = 2;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var source = task.DownloadFilePath;
        var stage = Path.Combine(task.DestinationDirectory, $".{task.Id:N}.reaptemp");
        var locked = sourceLocked ? source : stage;
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(source)).Returns(true);
        file.Setup(x => x.Exists(source.RemoveReapTempSuffix())).Returns(false);
        file.Setup(x => x.Exists(stage)).Returns(true);
        if (!sourceLocked)
            file.Setup(x => x.Delete(source)).Verifiable(Times.Once());
        file.Setup(x => x.Delete(locked)).Throws(new IOException("File in use")).Verifiable(Times.Once());
        Mock.Mock<IPath>()
            .Setup(x => x.GetFullPath(It.IsAny<string>()))
            .Returns((string path) => Path.GetFullPath(path));
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(sourceLocked ? Times.Never() : Times.Once());

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([key]));

        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.HasException<IOException>().ShouldBeTrue();
        result.Errors[1].Message.ShouldContain(locked);
        file.Verify();
        file.Verify(x => x.Delete(stage), sourceLocked ? Times.Never() : Times.Once());
        file.Verify(x => x.Delete(task.DestinationFilePath), Times.Never());
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe(
            sourceLocked ? (key, DownloadStatus.AutoMovePaused, 4L, 2L, 2L) : (key, DownloadStatus.Stopped, 0L, 0L, 0L)
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldIgnoreMismatchedOwner_WhenDeletingDisabledLibraryFiles(bool wrongServer)
    {
        await SetupDatabase(84022, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = files[0];
        var other = files[1];
        other.PlexLibraryId.ShouldBe(target.PlexLibraryId);
        var key = other.ToKey();
        var stale = wrongServer
            ? key with
            {
                PlexServerId = key.PlexServerId + 1,
            }
            : key with
            {
                PlexLibraryId = key.PlexLibraryId + 1,
            };
        (
            await db
                .PlexLibraries.Where(x => x.Id == target.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        (await db.GetDownloadTaskFilesAsync([target.ToKey(), key], CancellationToken)).ShouldBeEmpty();
        byte[] bytes = [17, 18, 19];
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(bytes));
            fs.AddFile(other.DownloadFilePath, new MockFileData(bytes));
        });

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey(), stale]));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(target.DownloadFilePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(other.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(other.DownloadStatus);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSucceed_WhenFileIsNotPresentOnDisk()
    {
        // Arrange — no files on disk; handler should succeed gracefully.
        await SetupDatabase(84003, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var movieFileKey = await IDbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);

        SetupFileSystem();

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    public async Task ShouldDeleteFiles_WhenMultipleKeysAreGiven()
    {
        // Arrange
        await SetupDatabase(84004, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var movieFileTasks = await dbContext.DownloadTaskMovieFile.ToListAsync(CancellationToken);
        movieFileTasks.Count.ShouldBe(2);
        var movieFileKeys = await dbContext.DownloadTaskMovieFile.ProjectToKey().ToListAsync(CancellationToken);

        var plainPaths = movieFileTasks.Select(t => t.DownloadFilePath.RemoveReapTempSuffix()).ToList();
        SetupFileSystem(fs =>
        {
            foreach (var path in plainPaths)
                fs.AddFile(path, new MockFileData([]));
        });

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand(movieFileKeys));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        foreach (var path in plainPaths)
            file.Exists(path).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldDeleteEmptyDirectoryAfterFileDeletion_WhenDirectoryBecomesEmpty()
    {
        // Arrange
        await SetupDatabase(84005, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);
        var plainFilePath = movieFileTask.DownloadFilePath.RemoveReapTempSuffix();

        SetupFileSystem(fs => fs.AddFile(plainFilePath, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var directory = Mock.Container.Resolve<IDirectory>();
        directory.Exists(movieFileTask.DownloadDirectory).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldNotDeleteDirectory_WhenOtherFilesRemainInIt()
    {
        // Arrange — place an unrelated sibling file in the same download directory so it stays
        // non-empty after the task's own file is deleted.
        await SetupDatabase(84006, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);

        var pathToDelete = movieFileTask.DownloadFilePath.RemoveReapTempSuffix();

        // Sibling file that is not owned by this task — directory must survive.
        var siblingPath = Path.Combine(movieFileTask.DownloadDirectory, "sibling.mkv");
        byte[] siblingBytes = [7, 8, 9];

        SetupFileSystem(fs =>
        {
            fs.AddFile(pathToDelete, new MockFileData([]));
            fs.AddFile(siblingPath, new MockFileData(siblingBytes));
        });

        // Act — only delete the task's file; sibling remains
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(pathToDelete).ShouldBeFalse();
        file.Exists(siblingPath).ShouldBeTrue();
        (await file.ReadAllBytesAsync(siblingPath, CancellationToken)).ShouldBe(siblingBytes);

        // Directory still exists because siblingPath is still there.
        var directory = Mock.Container.Resolve<IDirectory>();
        directory.Exists(movieFileTask.DownloadDirectory).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldHandleEpisodeFileKeys()
    {
        // Arrange — TV show episode file task
        await SetupDatabase(84007, config =>
        {
            config.PlexServerCount = 1;
            config.TvShowCount = 1;
            config.TvShowDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var episodeFileTask = await dbContext.DownloadTaskTvShowEpisodeFile.FirstAsync(CancellationToken);
        var episodeFileKey = await dbContext.DownloadTaskTvShowEpisodeFile.ProjectToKey().FirstAsync(CancellationToken);
        var plainFilePath = episodeFileTask.DownloadFilePath.RemoveReapTempSuffix();

        SetupFileSystem(fs => fs.AddFile(plainFilePath, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([episodeFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(plainFilePath).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldNotDeleteMoviesCategoryFolderOrDownloadRoot_WhenMovieFolderBecomesEmpty()
    {
        // Arrange
        // Scenario: the only movie in the category is deleted. The task folder empties out
        // and is removed, but recursion must stop at …/Movies/ (the category stop-root)
        // and must never touch …/Downloads/ above it.
        await SetupDatabase(84010, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);
        var plainFilePath = movieFileTask.DownloadFilePath.RemoveReapTempSuffix();

        // e.g. /Downloads/Movies/SomeMovie  →  category folder = /Downloads/Movies
        var movieTaskFolder = movieFileTask.DownloadDirectory;
        var moviesCategoryFolder = Path.GetDirectoryName(movieTaskFolder.TrimEnd(Path.DirectorySeparatorChar))!;

        var downloadRoot = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;

        SetupFileSystem(fs => fs.AddFile(plainFilePath, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        var directory = Mock.Container.Resolve<IDirectory>();
        file.Exists(plainFilePath).ShouldBeFalse();
        directory.Exists(movieTaskFolder).ShouldBeFalse(); // task folder removed (was empty)
        directory.Exists(moviesCategoryFolder).ShouldBeTrue(); // stopRoot — must survive
        directory.Exists(downloadRoot).ShouldBeTrue(); // download root — must survive
    }

    [Test]
    public async Task ShouldNotDeleteTvShowsCategoryFolderOrDownloadRoot_WhenSeasonAndShowFoldersBecomeEmpty()
    {
        // Arrange
        // Scenario: the only episode of a show is deleted. Season folder and show folder both
        // empty out and are removed, but recursion must stop at …/TvShows/ (the category
        // stop-root) and must never touch …/Downloads/ above it.
        await SetupDatabase(84011, config =>
        {
            config.PlexServerCount = 1;
            config.TvShowCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var episodeFileTask = await dbContext.DownloadTaskTvShowEpisodeFile.FirstAsync(CancellationToken);
        var episodeFileKey = await dbContext.DownloadTaskTvShowEpisodeFile.ProjectToKey().FirstAsync(CancellationToken);
        var plainFilePath = episodeFileTask.DownloadFilePath.RemoveReapTempSuffix();

        // e.g. /Downloads/TvShows/SomeShow/Season 1  →  ancestors:
        //   showFolder          = /Downloads/TvShows/SomeShow
        //   tvShowsCategoryFolder = /Downloads/TvShows
        var seasonFolder = episodeFileTask.DownloadDirectory;
        var showFolder = Path.GetDirectoryName(seasonFolder.TrimEnd(Path.DirectorySeparatorChar))!;
        var tvShowsCategoryFolder = Path.GetDirectoryName(showFolder.TrimEnd(Path.DirectorySeparatorChar))!;
        var downloadRoot = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;

        SetupFileSystem(fs => fs.AddFile(plainFilePath, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([episodeFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        var directory = Mock.Container.Resolve<IDirectory>();
        file.Exists(plainFilePath).ShouldBeFalse();
        directory.Exists(seasonFolder).ShouldBeFalse(); // season folder removed (was empty)
        directory.Exists(showFolder).ShouldBeFalse(); // show folder removed (was empty)
        directory.Exists(tvShowsCategoryFolder).ShouldBeTrue(); // stopRoot — must survive
        directory.Exists(downloadRoot).ShouldBeTrue(); // download root — must survive
    }

    [Test]
    public async Task ShouldPreserveShowFolder_WhenOnlyOneOfTwoSeasonFoldersBecomesEmpty()
    {
        // Arrange
        // Scenario: a show has two seasons; only the first season's episode is deleted.
        // The first season folder empties out and is removed, but the show folder must
        // survive because it still contains the second season folder (with its file).
        await SetupDatabase(84012, config =>
        {
            config.PlexServerCount = 1;
            config.TvShowCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 2;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var episodeFileTasks = await dbContext.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken);
        episodeFileTasks.Count.ShouldBe(2);
        var episodeFileKeys = await dbContext
            .DownloadTaskTvShowEpisodeFile.ProjectToKey()
            .ToListAsync(CancellationToken);

        var season1Task = episodeFileTasks[0];
        var season2Task = episodeFileTasks[1];
        var season1PlainPath = season1Task.DownloadFilePath.RemoveReapTempSuffix();
        var season2PlainPath = season2Task.DownloadFilePath.RemoveReapTempSuffix();

        var season1Folder = season1Task.DownloadDirectory;
        var season2Folder = season2Task.DownloadDirectory;
        var showFolder = Path.GetDirectoryName(season1Folder.TrimEnd(Path.DirectorySeparatorChar))!;
        var tvShowsCategoryFolder = Path.GetDirectoryName(showFolder.TrimEnd(Path.DirectorySeparatorChar))!;

        // Both season files exist on disk; only season 1's episode is in the delete command.
        SetupFileSystem(fs =>
        {
            fs.AddFile(season1PlainPath, new MockFileData([]));
            fs.AddFile(season2PlainPath, new MockFileData([]));
        });

        // Act — delete only season 1's episode
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([episodeFileKeys[0]]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        var directory = Mock.Container.Resolve<IDirectory>();
        file.Exists(season1PlainPath).ShouldBeFalse(); // season 1 file removed
        file.Exists(season2PlainPath).ShouldBeTrue(); // season 2 file untouched
        directory.Exists(season1Folder).ShouldBeFalse(); // season 1 folder removed (was empty)
        directory.Exists(season2Folder).ShouldBeTrue(); // season 2 folder still has its file
        directory.Exists(showFolder).ShouldBeTrue(); // show folder not empty (season 2 still there)
        directory.Exists(tvShowsCategoryFolder).ShouldBeTrue(); // stopRoot — must survive
    }

    [Test]
    public async Task ShouldCleanUpBothCategorySubfolders_WhenMixedMovieAndEpisodeKeysAreDeleted()
    {
        // Arrange
        // Scenario: a command targets one movie file and one TV episode file simultaneously.
        // Both task folders must be cleaned up, and both Movies/ and TvShows/ category
        // folders (the stop-roots) must survive even though they become childless.
        await SetupDatabase(84013, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.TvShowCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movieFileTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var movieFileKey = await dbContext.DownloadTaskMovieFile.ProjectToKey().FirstAsync(CancellationToken);
        var episodeFileTask = await dbContext.DownloadTaskTvShowEpisodeFile.FirstAsync(CancellationToken);
        var episodeFileKey = await dbContext.DownloadTaskTvShowEpisodeFile.ProjectToKey().FirstAsync(CancellationToken);

        var moviePlainPath = movieFileTask.DownloadFilePath.RemoveReapTempSuffix();
        var episodePlainPath = episodeFileTask.DownloadFilePath.RemoveReapTempSuffix();

        var movieTaskFolder = movieFileTask.DownloadDirectory;
        var moviesCategoryFolder = Path.GetDirectoryName(movieTaskFolder.TrimEnd(Path.DirectorySeparatorChar))!;
        var seasonFolder = episodeFileTask.DownloadDirectory;
        var showFolder = Path.GetDirectoryName(seasonFolder.TrimEnd(Path.DirectorySeparatorChar))!;
        var tvShowsCategoryFolder = Path.GetDirectoryName(showFolder.TrimEnd(Path.DirectorySeparatorChar))!;
        var downloadRoot = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;

        SetupFileSystem(fs =>
        {
            fs.AddFile(moviePlainPath, new MockFileData([]));
            fs.AddFile(episodePlainPath, new MockFileData([]));
        });

        // Act — delete both in one command
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([movieFileKey, episodeFileKey]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        var directory = Mock.Container.Resolve<IDirectory>();
        file.Exists(moviePlainPath).ShouldBeFalse();
        file.Exists(episodePlainPath).ShouldBeFalse();
        directory.Exists(movieTaskFolder).ShouldBeFalse(); // movie task folder removed (was empty)
        directory.Exists(seasonFolder).ShouldBeFalse(); // season folder removed (was empty)
        directory.Exists(showFolder).ShouldBeFalse(); // show folder removed (was empty)
        directory.Exists(moviesCategoryFolder).ShouldBeTrue(); // Movies/ stopRoot — must survive
        directory.Exists(tvShowsCategoryFolder).ShouldBeTrue(); // TvShows/ stopRoot — must survive
        directory.Exists(downloadRoot).ShouldBeTrue(); // download root — must survive
    }

    [Test]
    [Arguments(DownloadTaskType.MusicTrackData, "Music", "empty")]
    [Arguments(DownloadTaskType.PhotoAsset, "Photos", "empty")]
    [Arguments(DownloadTaskType.OtherVideoData, "OtherVideos", "empty")]
    [Arguments(DownloadTaskType.MusicTrackData, "Music", "active")]
    [Arguments(DownloadTaskType.PhotoAsset, "Photos", "active")]
    [Arguments(DownloadTaskType.OtherVideoData, "OtherVideos", "active")]
    [Arguments(DownloadTaskType.MusicTrackData, "Music", "unrelated")]
    [Arguments(DownloadTaskType.PhotoAsset, "Photos", "unrelated")]
    [Arguments(DownloadTaskType.OtherVideoData, "OtherVideos", "unrelated")]
    public async Task ShouldPreserveNewFamilyCategoryRoots_WhenCleaningTaskFiles(
        DownloadTaskType taskType,
        string category,
        string remainingContent
    )
    {
        // Arrange
        await SetupDatabase(84015, config =>
        {
            config.MusicArtistDownloadTasksCount = taskType == DownloadTaskType.MusicTrackData ? 1 : 0;
            config.MusicAlbumDownloadTasksCount = taskType == DownloadTaskType.MusicTrackData ? 1 : 0;
            config.MusicTrackDownloadTasksCount = taskType == DownloadTaskType.MusicTrackData ? 2 : 0;
            config.MusicTrackFileDownloadTasksCount = taskType == DownloadTaskType.MusicTrackData ? 1 : 0;
            config.PhotoFolderDownloadTasksCount = taskType == DownloadTaskType.PhotoAsset ? 1 : 0;
            config.PhotoImageDownloadTasksCount = taskType == DownloadTaskType.PhotoAsset ? 2 : 0;
            config.OtherVideoDownloadTasksCount = taskType == DownloadTaskType.OtherVideoData ? 2 : 0;
            config.OtherVideoFileDownloadTasksCount = taskType == DownloadTaskType.OtherVideoData ? 1 : 0;
        });
        var dbContext = IDbContext;
        List<DownloadTaskFileBase> tasks =
        [
            .. await dbContext.DownloadTaskMusicTrackFiles.ToListAsync(CancellationToken),
            .. await dbContext.DownloadTaskPhotoImageFiles.ToListAsync(CancellationToken),
            .. await dbContext.DownloadTaskOtherVideoFiles.ToListAsync(CancellationToken),
        ];
        var target = tasks[0];
        var control = tasks[1];
        control.DirectoryMeta.OtherVideoFolder = target.DirectoryMeta.OtherVideoFolder;
        control.DownloadStatus = remainingContent == "active" ? DownloadStatus.Downloading : DownloadStatus.Completed;
        dbContext.Entry(control).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        control.DownloadDirectory.ShouldBe(target.DownloadDirectory);

        var plainPath = target.DownloadFilePath.RemoveReapTempSuffix();
        var categoryRoot = Path.Combine(target.DirectoryMeta.DownloadRootPath, category);
        var unrelatedPath = Path.Combine(target.DownloadDirectory, "unrelated.bin");
        byte[] unrelatedBytes = [99, 100];
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(new byte[] { 1, 2, 3 }));
            fs.AddFile(plainPath, new MockFileData(new byte[] { 4, 5, 6 }));
            if (remainingContent == "unrelated")
                fs.AddFile(unrelatedPath, new MockFileData(unrelatedBytes));
        });

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var fileSystem = Mock.Container.Resolve<IFileSystem>();
        fileSystem.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        fileSystem.File.Exists(plainPath).ShouldBeFalse();
        fileSystem.Directory.Exists(categoryRoot).ShouldBeTrue();
        fileSystem.Directory.Exists(target.DirectoryMeta.DownloadRootPath).ShouldBeTrue();
        fileSystem.Directory.Exists(target.DownloadDirectory).ShouldBe(remainingContent != "empty");
        if (remainingContent == "empty" && taskType == DownloadTaskType.MusicTrackData)
            fileSystem.Directory.Exists(Path.GetDirectoryName(target.DownloadDirectory)!).ShouldBeFalse();
        if (remainingContent == "unrelated")
            (await fileSystem.File.ReadAllBytesAsync(unrelatedPath, CancellationToken)).ShouldBe(unrelatedBytes);

        var persistedControl = await IDbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken);
        persistedControl.ShouldNotBeNull();
        persistedControl.DownloadStatus.ShouldBe(control.DownloadStatus);
        persistedControl.FileName.ShouldBe(control.FileName);
        persistedControl.DirectoryMeta.ShouldBe(control.DirectoryMeta);
    }

    [Test]
    [Arguments(DownloadStatus.Completed, "./Trips", true, false)]
    [Arguments(DownloadStatus.Completed, "Trips2", false, false)]
    [Arguments(DownloadStatus.MovePaused, "Trips", true, true)]
    [Arguments(DownloadStatus.Downloading, "Trips", false, true)]
    [Arguments(DownloadStatus.Deleted, "Trips", false, false)]
    public async Task ShouldOnlyProtectMatchingPhotoArtifacts_WhenLibraryIsDisabled(
        DownloadStatus status,
        string otherFolder,
        bool keepPlain,
        bool keepPartial
    )
    {
        await SetupDatabase(88116, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var files = await db.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = files[0];
        var other = files[1];
        target.DirectoryMeta.PhotoFolder = "Trips";
        other.DirectoryMeta.PhotoFolder = otherFolder;
        other.FileName = target.FileName;
        other.DownloadStatus = status;
        db.Entry(target).State = EntityState.Modified;
        db.Entry(other).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        (
            await db
                .PlexLibraries.Where(x => x.Id == other.PlexLibraryId)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        var plain = target.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs =>
        {
            fs.AddFile(plain, new MockFileData(new byte[] { 1, 2 }));
            fs.AddFile(target.DownloadFilePath, new MockFileData(new byte[] { 3 }));
        });

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(plain).ShouldBe(keepPlain);
        file.Exists(target.DownloadFilePath).ShouldBe(keepPartial);
        var persisted = await db.GetDownloadTaskFileAsync(other.ToKey(), CancellationToken);
        persisted.ShouldNotBeNull();
        persisted.DownloadStatus.ShouldBe(status);
        persisted.DirectoryMeta.ShouldBe(other.DirectoryMeta);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldDeleteLegacyPartialOnlyWhenUnshared_WhenPhotoNameIsClamped(bool shared)
    {
        // Arrange
        await SetupDatabase(88118, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = photos[0];
        var owner = photos[1];
        target.FileName = new string('あ', 90) + ".jpg";
        owner.FileName = shared ? target.FileName : "other.jpg";
        target.DownloadStatus = owner.DownloadStatus = DownloadStatus.Paused;
        target.DataReceived = owner.DataReceived = 3;
        await db.SaveChangesAsync(CancellationToken);
        owner.DownloadDirectory.ShouldBe(target.DownloadDirectory);
        var legacy = Path.Combine(target.DownloadDirectory, target.FileName + ".reaptemp");
        legacy.ShouldNotBe(target.DownloadFilePath);
        byte[] bytes = [1, 2, 3];
        SetupFileSystem(fs => fs.AddFile(legacy, new MockFileData(bytes)));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(target.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(shared ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(legacy).ShouldBe(shared);
        if (shared)
            (await file.ReadAllBytesAsync(legacy, CancellationToken)).ShouldBe(bytes);
        var after = await db.DownloadTaskPhotoImageFiles.AsNoTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        (after[target.Id].DownloadStatus, after[target.Id].DataReceived).ShouldBe(
            shared ? (DownloadStatus.Paused, 3L) : (DownloadStatus.Stopped, 0L)
        );
        (after[owner.Id].DownloadStatus, after[owner.Id].DataReceived).ShouldBe((DownloadStatus.Paused, 3L));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldKeepPausedOwnersBytes_WhenDifferentPhotoNamesShareAClampedPath(bool deleteLongName)
    {
        await SetupDatabase(88119, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var original = photos[0];
        var shortened = photos[1];
        original.FileName = new string('あ', 82) + ".jpg";
        shortened.FileName = Path.GetFileName(original.DownloadFilePath.RemoveReapTempSuffix());
        shortened.FileName.ShouldNotBe(original.FileName);
        var target = deleteLongName ? original : shortened;
        var owner = deleteLongName ? shortened : original;
        target.DownloadStatus = owner.DownloadStatus = DownloadStatus.Paused;
        target.DataReceived = 0;
        owner.DataReceived = 3;
        await db.SaveChangesAsync(CancellationToken);
        target.DownloadFilePath.ShouldBe(owner.DownloadFilePath);
        var plain = target.DownloadFilePath.RemoveReapTempSuffix();
        byte[] bytes = [11, 12, 13];
        SetupFileSystem(fs =>
        {
            fs.AddFile(owner.DownloadFilePath, new MockFileData(bytes));
            fs.AddFile(plain, new MockFileData(new byte[] { 31 }));
        });

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(plain).ShouldBeFalse();
        (await file.ReadAllBytesAsync(owner.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        var after = await IDbContext.DownloadTaskPhotoImageFiles.ToDictionaryAsync(x => x.Id, CancellationToken);
        (after[owner.Id].DownloadStatus, after[owner.Id].DataReceived).ShouldBe((DownloadStatus.Paused, 3L));
        (after[target.Id].DownloadStatus, after[target.Id].DataReceived).ShouldBe((DownloadStatus.Paused, 0L));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("Trips/Day1/.", true)]
    [Arguments("Trips/.", false)]
    public async Task ShouldStopPruningAtActivePhotoDirectory_WhenRemovingLastFile(string activeFolder, bool keepDay)
    {
        await SetupDatabase(88120, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var photos = await db.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = photos[0];
        var active = photos[1];
        target.DirectoryMeta.PhotoFolder = "Trips/Day1";
        target.DownloadStatus = DownloadStatus.Queued;
        active.DirectoryMeta.PhotoFolder = activeFolder;
        active.DownloadStatus = DownloadStatus.Downloading;
        active.FileName = "active.jpg";
        db.Entry(target).State = EntityState.Modified;
        db.Entry(active).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var trips = Path.GetDirectoryName(target.DownloadDirectory)!;
        Path.GetFullPath(active.DownloadDirectory)
            .TrimEnd(Path.DirectorySeparatorChar)
            .ShouldBe(keepDay ? target.DownloadDirectory : trips);
        SetupFileSystem(fs => fs.AddFile(target.DownloadFilePath, new MockFileData(new byte[] { 1, 2 })));

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var fs = Mock.Container.Resolve<IFileSystem>();
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        fs.Directory.Exists(target.DownloadDirectory).ShouldBe(keepDay);
        fs.Directory.Exists(trips).ShouldBeTrue();
        (await db.GetDownloadStatusAsync(active.ToKey())).ShouldBe(DownloadStatus.Downloading);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldDiscardMoveOffsets_WhenOnlyAnotherOwnersPartialRemains()
    {
        await SetupDatabase(88117, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var move = photos[0];
        var owner = photos[1];
        move.DownloadStatus = DownloadStatus.MovePaused;
        move.DataReceived = move.DataTotal;
        move.FileDataTransferred = 2;
        move.CurrentFileTransferBytesOffset = 2;
        owner.FileName = move.FileName;
        owner.DownloadStatus = DownloadStatus.Paused;
        owner.DataReceived = 1;
        await db.SaveChangesAsync(CancellationToken);
        owner.DownloadFilePath.ShouldBe(move.DownloadFilePath);
        var plain = move.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs =>
        {
            fs.AddFile(plain, new MockFileData(new byte[] { 1, 2, 3 }));
            fs.AddFile(owner.DownloadFilePath, new MockFileData(new byte[] { 7 }));
        });
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(move.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([move.ToKey()]));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(plain).ShouldBeFalse();
        (await file.ReadAllBytesAsync(owner.DownloadFilePath, CancellationToken)).ShouldBe(new byte[] { 7 });
        var after = await db.DownloadTaskPhotoImageFiles.AsNoTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        var reset = after[move.Id];
        (
            reset.DownloadStatus,
            reset.DataReceived,
            reset.FileDataTransferred,
            reset.CurrentFileTransferBytesOffset
        ).ShouldBe((DownloadStatus.Stopped, 0L, 0L, 0L));
        (after[owner.Id].DownloadStatus, after[owner.Id].DataReceived).ShouldBe((DownloadStatus.Paused, 1L));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldResetPausedPhotoOnlyWhenStagingIsDeleted(bool locked)
    {
        await SetupDatabase(88118, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var photo = await db.DownloadTaskPhotoImageFiles.AsTracking().SingleAsync(CancellationToken);
        photo.DownloadStatus = DownloadStatus.MovePaused;
        photo.DataReceived = photo.DataTotal;
        photo.FileDataTransferred = 2;
        photo.CurrentFileTransferBytesOffset = locked ? 0 : 2;
        await db.SaveChangesAsync(CancellationToken);
        var staging = Path.Combine(
            photo.DestinationDirectory,
            $".{photo.Id:N}{FilePathExtensions.TempDownloadFileSuffix}"
        );
        SetupFileSystem(fs =>
        {
            fs.AddFile(staging, new MockFileData(new byte[] { 1, 2 }));
            fs.AddFile(photo.DestinationFilePath, new MockFileData(new byte[] { 9 }));
            if (locked)
                fs.AddFile(photo.DownloadFilePath, new MockFileData(new byte[] { 1, 2, 3 }));
        });
        var file = Mock.Container.Resolve<IFile>();
        if (locked)
        {
            var failingFile = new Mock<IFile>(MockBehavior.Strict);
            failingFile.Setup(x => x.Exists(It.IsAny<string>())).Returns<string>(path => file.Exists(path));
            failingFile.Setup(x => x.Delete(photo.DownloadFilePath)).Throws(new IOException("Source locked"));
            SetupDependencies(builder => builder.RegisterInstance(failingFile.Object).As<IFile>());
        }
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(photo.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(locked ? Times.Never() : Times.Once());

        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([photo.ToKey()]));

        result.IsSuccess.ShouldBe(!locked);
        result.Errors.Count.ShouldBe(locked ? 2 : 0);
        if (locked)
        {
            result.HasException<IOException>().ShouldBeTrue();
            (await file.ReadAllBytesAsync(staging, CancellationToken)).ShouldBe(new byte[] { 1, 2 });
        }
        else
            file.Exists(staging).ShouldBeFalse();
        file.Exists(photo.DownloadFilePath).ShouldBe(locked);
        (await file.ReadAllBytesAsync(photo.DestinationFilePath, CancellationToken)).ShouldBe(new byte[] { 9 });
        var after = await db.DownloadTaskPhotoImageFiles.AsNoTracking().SingleAsync(CancellationToken);
        (
            after.DownloadStatus,
            after.DataReceived,
            after.FileDataTransferred,
            after.CurrentFileTransferBytesOffset
        ).ShouldBe(
            locked ? (DownloadStatus.MovePaused, photo.DataTotal, 2L, 0L) : (DownloadStatus.Stopped, 0L, 0L, 0L)
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldDeletePhotoFilesFromFolder()
    {
        // Arrange
        await SetupDatabase(88115, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var fileTask = await IDbContext.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        var reapTempPath = fileTask.DownloadFilePath;
        var plainPath = reapTempPath.RemoveReapTempSuffix();
        SetupFileSystem(fs =>
        {
            fs.AddFile(reapTempPath, new MockFileData([]));
            fs.AddFile(plainPath, new MockFileData([]));
        });

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([fileTask.ToKey()]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(reapTempPath).ShouldBeFalse();
        file.Exists(plainPath).ShouldBeFalse();
        (await IDbContext.DownloadTaskPhotoFolders.SingleAsync(CancellationToken)).ParentId.ShouldBeNull();
    }
}
