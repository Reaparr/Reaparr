namespace Reaparr.Application.UnitTests;

public class DeleteDownloadTaskFilesCommandUnitTests : BaseCommandUnitTest<DeleteDownloadTaskFilesCommand>
{
    private static DirectDownloadSnapshot CreateSnapshot(string plainPath) =>
        new Downloader.DownloadPackage
        {
            Status = Downloader.DownloadStatus.Stopped,
            Urls = ["http://plex/partial"],
            FileName = plainPath,
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            TotalFileSize = 4,
            SaveProgress = 50,
            IsSupportDownloadInRange = true,
            Chunks = [new Downloader.Chunk(0, 3) { Id = "first", Position = 2 }],
        }.ToSnapshot();

    [Test]
    [Arguments(2, false, true)]
    [Arguments(0, true, true)]
    [Arguments(0, false, false)]
    public async Task ShouldOnlyRemoveOwnedPartial_WhenTransferAlreadyStopped(
        long received,
        bool hasSnapshot,
        bool removePartial
    )
    {
        // Arrange
        await SetupDatabase(84034, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var plain = task.DownloadFilePath.RemoveReapTempSuffix();
        task.DownloadStatus = DownloadStatus.Stopped;
        task.DataTotal = 4;
        task.DataReceived = received;
        task.DirectDownloadSnapshot = hasSnapshot ? CreateSnapshot(plain) : null;
        await db.SaveChangesAsync(CancellationToken);
        byte[] retained = [11, 12, 13, 14];
        byte[] partial = [21, 22];
        SetupFileSystem(fs =>
        {
            fs.AddFile(plain, new MockFileData(retained));
            fs.AddFile(task.DownloadFilePath, new MockFileData(partial));
        });

        // Act
        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand([task.ToKey()]) { PartialsOnly = true }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(retained);
        if (removePartial)
            file.Exists(task.DownloadFilePath).ShouldBeFalse();
        else
            (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(partial);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRemoveSharedSnapshotPartial_OnlyWhenBothPhotosAreSelected(bool selectBoth)
    {
        // Arrange
        await SetupDatabase(88124, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 2;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        photos.Length.ShouldBe(2);
        foreach (var photo in photos)
        {
            photo.DirectoryMeta.PhotoFolder = "Trips";
            photo.FileName = "lake.jpg";
            photo.DownloadStatus = DownloadStatus.Paused;
            photo.DataTotal = 4;
            photo.DataReceived = 2;
            photo.DirectDownloadSnapshot = CreateSnapshot(photo.DownloadFilePath.RemoveReapTempSuffix());
            db.Entry(photo).State = EntityState.Modified;
        }
        await db.SaveChangesAsync(CancellationToken);
        var partial = photos[0].DownloadFilePath;
        var plain = partial.RemoveReapTempSuffix();
        photos[1].DownloadFilePath.ShouldBe(partial);
        photos[1].DestinationFilePath.ShouldNotBe(photos[0].DestinationFilePath);
        var keys = photos.Select(x => x.ToKey()).ToList();
        byte[] retained = [11, 12, 13, 14];
        byte[] bytes = [21, 22];
        SetupFileSystem(fs =>
        {
            fs.AddFile(plain, new MockFileData(retained));
            fs.AddFile(partial, new MockFileData(bytes));
        });
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        foreach (var key in keys)
            dispatcher
                .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
                .Returns(Task.CompletedTask)
                .Verifiable(selectBoth ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand(selectBoth ? keys : [keys[0]]) { PartialsOnly = true }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(retained);
        if (selectBoth)
            file.Exists(partial).ShouldBeFalse();
        else
            (await file.ReadAllBytesAsync(partial, CancellationToken)).ShouldBe(bytes);
        using var after = IDbContext;
        var saved = await after.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        saved.Select(x => (x.ToKey(), x.ParentId)).ShouldBe(photos.Select(x => (x.ToKey(), x.ParentId)));
        foreach (var photo in saved)
        {
            (photo.DownloadStatus, photo.DataReceived).ShouldBe(
                selectBoth ? (DownloadStatus.Stopped, 0L) : (DownloadStatus.Paused, 2L)
            );
            if (selectBoth)
                photo.DirectDownloadSnapshot.ShouldBeNull();
            else
                photo.DirectDownloadSnapshot.ShouldNotBeNull().FileName.ShouldBe(plain);
        }
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldOnlyDiscardOwnedBytes_WhenRemovingMovieFromQueue(bool started, bool shared)
    {
        await SetupDatabase(84033, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var movies = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = movies[0];
        var other = movies[1];
        target.DownloadStatus = started ? DownloadStatus.Paused : DownloadStatus.Queued;
        target.DataReceived = started ? 2 : 0;
        other.DownloadStatus = DownloadStatus.Paused;
        other.DataReceived = 2;
        other.DirectoryMeta.DownloadRootPath = target.DirectoryMeta.DownloadRootPath;
        other.DirectoryMeta.MovieFolder = target.DirectoryMeta.MovieFolder;
        other.FileName = shared ? target.FileName : "other.mkv";
        db.Entry(other).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        (other.DownloadFilePath == target.DownloadFilePath).ShouldBe(shared);
        var plain = target.DownloadFilePath.RemoveReapTempSuffix();
        byte[] retained = [11, 12, 13];
        byte[] bytes = [23, 24];
        SetupFileSystem(fs =>
        {
            fs.AddFile(plain, new MockFileData(retained));
            fs.AddFile(target.DownloadFilePath, new MockFileData(bytes));
            if (!shared)
                fs.AddFile(other.DownloadFilePath, new MockFileData(bytes));
        });
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(target.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(started && !shared ? Times.Once() : Times.Never());

        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand([target.ToKey()]) { PartialsOnly = true }
        );

        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(retained);
        (await file.ReadAllBytesAsync(other.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        if (started && !shared)
            file.Exists(target.DownloadFilePath).ShouldBeFalse();
        else
            (await file.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        var owner = (await db.GetDownloadTaskFileAsync(other.ToKey(), CancellationToken)).ShouldNotBeNull();
        (owner.DownloadStatus, owner.DataReceived).ShouldBe((DownloadStatus.Paused, 2L));
        var saved = await db
            .DownloadTaskMovieFile.AsNoTracking()
            .SingleAsync(x => x.Id == target.Id, CancellationToken);
        (saved.DownloadStatus, saved.DataReceived).ShouldBe(
            started && !shared ? (DownloadStatus.Stopped, 0L) : (target.DownloadStatus, target.DataReceived)
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotUseAnotherSelectedPhotosProgressToDeleteAnUnstartedPartial()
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
        var started = photos[0];
        var unstarted = photos[1];
        started.DownloadDirectory.ShouldBe(unstarted.DownloadDirectory);
        started.FileName = "Trip.jpg";
        unstarted.FileName = OperatingSystem.IsWindows() ? "Other.jpg" : "trip.jpg";
        started.DownloadStatus = unstarted.DownloadStatus = DownloadStatus.Paused;
        started.DataReceived = 2;
        unstarted.DataReceived = 0;
        await db.SaveChangesAsync(CancellationToken);
        byte[] retained = [8, 9];
        SetupFileSystem(fs =>
        {
            fs.AddFile(started.DownloadFilePath, new MockFileData(new byte[] { 1, 2 }));
            fs.AddFile(unstarted.DownloadFilePath, new MockFileData(retained));
        });
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(started.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand([started.ToKey(), unstarted.ToKey()]) { PartialsOnly = true }
        );

        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(started.DownloadFilePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(unstarted.DownloadFilePath, CancellationToken)).ShouldBe(retained);
        (await db.GetDownloadStatusAsync(started.ToKey())).ShouldBe(DownloadStatus.Stopped);
        (await db.GetDownloadStatusAsync(unstarted.ToKey())).ShouldBe(DownloadStatus.Paused);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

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
    [Arguments(false, DownloadStatus.AutoMovePaused)]
    [Arguments(true, DownloadStatus.AutoMovePaused)]
    [Arguments(false, DownloadStatus.Downloading)]
    [Arguments(true, DownloadStatus.Downloading)]
    [Arguments(false, DownloadStatus.Queued)]
    [Arguments(false, DownloadStatus.Moving)]
    [Arguments(false, DownloadStatus.ServerUnreachable)]
    [Arguments(true, DownloadStatus.ServerUnreachable)]
    [Arguments(false, DownloadStatus.StorageError, true)]
    [Arguments(true, DownloadStatus.StorageError, true)]
    [Arguments(false, DownloadStatus.Queued, true)]
    public async Task ShouldOnlyDiscardResumeDataAfterSourceDeletion_WhenCleanupFails(
        bool sourceLocked,
        DownloadStatus status,
        bool snapshotOnly = false
    )
    {
        // Arrange
        await SetupDatabase(84021, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = status;
        task.DataTotal = 4;
        task.DataReceived = snapshotOnly ? 0 : 4;
        task.DirectDownloadSnapshot = snapshotOnly
            ? CreateSnapshot(task.DownloadFilePath.RemoveReapTempSuffix())
            : null;
        task.FileDataTransferred = task.CurrentFileTransferBytesOffset = snapshotOnly ? 0 : 2;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var source = task.DownloadFilePath;
        var stage = Path.Combine(task.DestinationDirectory, $".{task.Id:N}.reaptemp");
        var locked = sourceLocked ? source : stage;
        var firstCopy = Path.Combine(task.DestinationDirectory, $".{task.Id:N}.new.reaptemp");
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(firstCopy)).Returns(false).Verifiable(Times.Once());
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

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([key]));

        // Assert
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
            sourceLocked
                ? (key, status, task.DataReceived, task.FileDataTransferred, task.CurrentFileTransferBytesOffset)
                : (key, DownloadStatus.Stopped, 0L, 0L, 0L)
        );
        if (sourceLocked && snapshotOnly)
        {
            var snapshot = saved.DirectDownloadSnapshot.ShouldNotBeNull();
            (snapshot.FileName + snapshot.DownloadingFileExtension, snapshot.Chunks.Single().Position).ShouldBe(
                (source, 2L)
            );
        }
        else
            saved.DirectDownloadSnapshot.ShouldBeNull();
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
    [Arguments(DownloadTaskType.MovieData, DownloadStatus.Completed)]
    [Arguments(DownloadTaskType.MovieData, DownloadStatus.Paused)]
    [Arguments(DownloadTaskType.EpisodeData, DownloadStatus.AutoPaused)]
    [Arguments(DownloadTaskType.MusicTrackData, DownloadStatus.Completed)]
    [Arguments(DownloadTaskType.OtherVideoData, DownloadStatus.Paused)]
    public async Task ShouldRemoveOnlyUnsharedBytes_WhenAnInactiveTaskOwnsTheSamePath(
        DownloadTaskType type,
        DownloadStatus status
    )
    {
        // Arrange
        await SetupDatabase(84023, config =>
        {
            config.MovieDownloadTasksCount = type == DownloadTaskType.MovieData ? 2 : 0;
            config.TvShowDownloadTasksCount = type == DownloadTaskType.EpisodeData ? 1 : 0;
            config.TvShowSeasonDownloadTasksCount = type == DownloadTaskType.EpisodeData ? 1 : 0;
            config.TvShowEpisodeDownloadTasksCount = type == DownloadTaskType.EpisodeData ? 2 : 0;
            config.MusicArtistDownloadTasksCount = type == DownloadTaskType.MusicTrackData ? 1 : 0;
            config.MusicAlbumDownloadTasksCount = type == DownloadTaskType.MusicTrackData ? 1 : 0;
            config.MusicTrackDownloadTasksCount = type == DownloadTaskType.MusicTrackData ? 2 : 0;
            config.MusicTrackFileDownloadTasksCount = type == DownloadTaskType.MusicTrackData ? 1 : 0;
            config.OtherVideoDownloadTasksCount = type == DownloadTaskType.OtherVideoData ? 2 : 0;
            config.OtherVideoFileDownloadTasksCount = type == DownloadTaskType.OtherVideoData ? 1 : 0;
        });
        var db = IDbContext;
        List<DownloadTaskFileBase> files =
        [
            .. await db.DownloadTaskMovieFile.ToListAsync(CancellationToken),
            .. await db.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken),
            .. await db.DownloadTaskMusicTrackFiles.ToListAsync(CancellationToken),
            .. await db.DownloadTaskOtherVideoFiles.ToListAsync(CancellationToken),
        ];
        files.Count.ShouldBe(2);
        var target = files[0];
        var owner = files[1];
        var completed = status == DownloadStatus.Completed;
        target.DownloadStatus = DownloadStatus.Queued;
        target.DataReceived = 0;
        owner.DownloadStatus = status;
        owner.DataTotal = 4;
        owner.DataReceived = completed ? 4 : 2;
        owner.DirectoryMeta.KeepCompletedInDownloadFolder = completed;
        owner.DirectoryMeta.MovieFolder = target.DirectoryMeta.MovieFolder;
        owner.DirectoryMeta.OtherVideoFolder = target.DirectoryMeta.OtherVideoFolder;
        owner.FileName = target.FileName;
        db.Entry(target).State = EntityState.Modified;
        db.Entry(owner).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        owner.Id.ShouldNotBe(target.Id);
        owner.DownloadFilePath.ShouldBe(target.DownloadFilePath);
        var partial = target.DownloadFilePath;
        var plain = partial.RemoveReapTempSuffix();
        byte[] retained = completed ? [1, 2, 3, 4] : [5, 6];
        SetupFileSystem(fs =>
        {
            fs.AddFile(completed ? plain : partial, new MockFileData(retained));
            fs.AddFile(completed ? partial : plain, new MockFileData(new byte[] { 9 }));
        });

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(completed ? plain : partial, CancellationToken)).ShouldBe(retained);
        file.Exists(completed ? partial : plain).ShouldBeFalse();
        var after = (
            await IDbContext.GetDownloadTaskFilesAsync([target.ToKey(), owner.ToKey()], CancellationToken)
        ).ToDictionary(x => x.ToKey());
        var selected = after[target.ToKey()];
        (selected.DownloadStatus, selected.DataReceived).ShouldBe((DownloadStatus.Queued, 0L));
        var saved = after[owner.ToKey()];
        (saved.DownloadStatus, saved.DataReceived, saved.DownloadFilePath).ShouldBe(
            (status, retained.LongLength, partial)
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldKeepCompletedVideoDestination_WhenItOverlapsAMovieDownload()
    {
        // Arrange
        await SetupDatabase(84024, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.OtherVideoDownloadTasksCount = 1;
            config.OtherVideoFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var target = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var owner = await db.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
        target.DownloadStatus = DownloadStatus.Queued;
        owner.DownloadStatus = DownloadStatus.Completed;
        owner.FileName = target.FileName;
        owner.DirectoryMeta.DestinationRootPath = Path.GetDirectoryName(target.DownloadDirectory)!;
        owner.DirectoryMeta.OtherVideoFolder = Path.GetFileName(target.DownloadDirectory);
        db.Entry(target).State = EntityState.Modified;
        db.Entry(owner).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        owner.DestinationFilePath.ShouldBe(target.DownloadFilePath.RemoveReapTempSuffix());
        byte[] bytes = [14, 28, 42];
        SetupFileSystem(fs =>
        {
            fs.AddFile(owner.DestinationFilePath, new MockFileData(bytes));
            fs.AddFile(target.DownloadFilePath, new MockFileData(new byte[] { 5 }));
        });

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(target.DownloadFilePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(owner.DestinationFilePath, CancellationToken)).ShouldBe(bytes);
        var saved = await IDbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DestinationFilePath).ShouldBe(
            (owner.ToKey(), DownloadStatus.Completed, owner.DestinationFilePath)
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Completed, "./Trips", true, false)]
    [Arguments(DownloadStatus.SourceUnavailable, "./Trips", true, true)]
    [Arguments(DownloadStatus.Restarting, "./Trips", true, true)]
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
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldResetOnlyTheRemovedSnapshot_WhenCurrentAndLegacyPartialsCoexist(bool savedLegacy)
    {
        // Arrange
        await SetupDatabase(84036, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.FileName = new string('あ', 90) + ".mkv";
        task.DownloadStatus = DownloadStatus.StorageError;
        task.DataTotal = 4;
        task.DataReceived = 2;
        var current = task.DownloadFilePath;
        var legacy = task.GetLegacyPartialPath();
        current.ShouldNotBe(legacy);
        task.DirectDownloadSnapshot = CreateSnapshot((savedLegacy ? legacy : current).RemoveReapTempSuffix());
        await db.SaveChangesAsync(CancellationToken);
        byte[] retained = [7, 9];
        SetupFileSystem(fs =>
        {
            fs.AddFile(current, new MockFileData(new byte[] { 1, 2 }));
            fs.AddFile(legacy, new MockFileData(retained));
        });
        var file = Mock.Container.Resolve<IFile>();
        var locked = new Mock<IFile>(MockBehavior.Strict);
        locked.Setup(x => x.Exists(It.IsAny<string>())).Returns<string>(path => file.Exists(path));
        locked.Setup(x => x.Delete(current)).Callback(() => file.Delete(current)).Verifiable(Times.Once());
        locked.Setup(x => x.Delete(legacy)).Throws(new IOException("Source locked")).Verifiable(Times.Once());
        SetupDependencies(b => b.RegisterInstance(locked.Object).As<IFile>());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(task.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(savedLegacy ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([task.ToKey()]));

        // Assert
        (result.IsFailed, result.IsCancelled, result.Errors.Count).ShouldBe((true, false, 2));
        result.HasException<IOException>().ShouldBeTrue();
        result.Errors[1].Message.ShouldContain(legacy);
        file.Exists(current).ShouldBeFalse();
        (await file.ReadAllBytesAsync(legacy, CancellationToken)).ShouldBe(retained);
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe(
            savedLegacy ? (task.ToKey(), DownloadStatus.StorageError, 2L) : (task.ToKey(), DownloadStatus.Stopped, 0L)
        );
        if (savedLegacy)
        {
            var snapshot = saved.DirectDownloadSnapshot.ShouldNotBeNull();
            (snapshot.FileName + snapshot.DownloadingFileExtension, snapshot.Chunks.Single().Position).ShouldBe(
                (legacy, 2L)
            );
        }
        else
            saved.DirectDownloadSnapshot.ShouldBeNull();
        locked.Verify();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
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
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRemoveOnlyOwnStage_WhenAnotherTransferOwnsTheSource(bool partialsOnly)
    {
        // Arrange
        await SetupDatabase(84034, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var movies = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = movies[0];
        var other = movies[1];
        target.DownloadStatus = DownloadStatus.MovePaused;
        target.DataReceived = target.DataTotal;
        other.DownloadStatus = DownloadStatus.Moving;
        other.DirectoryMeta.DownloadRootPath = target.DirectoryMeta.DownloadRootPath;
        other.DirectoryMeta.MovieFolder = target.DirectoryMeta.MovieFolder;
        other.FileName = target.FileName;
        db.Entry(other).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        other.DownloadFilePath.ShouldBe(target.DownloadFilePath);
        var stage = Path.Combine(target.DestinationDirectory, $".{target.Id:N}.new.reaptemp");
        var otherStage = Path.Combine(other.DestinationDirectory, $".{other.Id:N}.new.reaptemp");
        byte[] source = [1, 2, 3, 4];
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(source));
            fs.AddFile(stage, new MockFileData(source[..2]));
            fs.AddFile(otherStage, new MockFileData(source[..3]));
        });
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(target.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand([target.ToKey()]) { PartialsOnly = partialsOnly }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(stage).ShouldBeFalse();
        (await file.ReadAllBytesAsync(otherStage, CancellationToken)).ShouldBe(source[..3]);
        (await file.ReadAllBytesAsync(other.DownloadFilePath, CancellationToken)).ShouldBe(source);
        (await db.GetDownloadStatusAsync(other.ToKey())).ShouldBe(DownloadStatus.Moving);
        (await db.GetDownloadStatusAsync(target.ToKey())).ShouldBe(DownloadStatus.Stopped);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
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
    public async Task ShouldProtectCompletedSibling_WhenBatchOnlyDeletesPartials(bool completedFirst)
    {
        await SetupDatabase(88124, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var completed = photos[completedFirst ? 0 : 1];
        var paused = photos[completedFirst ? 1 : 0];
        completed.DownloadStatus = DownloadStatus.Completed;
        completed.DirectoryMeta.KeepCompletedInDownloadFolder = true;
        completed.DataReceived = completed.DataTotal = 4;
        paused.FileName = completed.FileName;
        paused.DownloadStatus = DownloadStatus.Paused;
        paused.DataReceived = 2;
        db.Entry(completed).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        paused.DownloadFilePath.ShouldBe(completed.DownloadFilePath);
        var plain = completed.DownloadFilePath.RemoveReapTempSuffix();
        byte[] retained = [8, 6, 4, 2];
        SetupFileSystem(fs =>
        {
            fs.AddFile(plain, new MockFileData(retained));
            fs.AddFile(paused.DownloadFilePath, new MockFileData(new byte[] { 1, 3 }));
        });
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(paused.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand(photos.Select(x => x.ToKey()).ToList()) { SkipCompletedFiles = true }
        );

        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(retained);
        file.Exists(paused.DownloadFilePath).ShouldBeFalse();
        var saved = await IDbContext.DownloadTaskPhotoImageFiles.ToDictionaryAsync(x => x.Id, CancellationToken);
        saved.Count.ShouldBe(2);
        (saved[completed.Id].DownloadStatus, saved[completed.Id].DataReceived).ShouldBe((DownloadStatus.Completed, 4L));
        (saved[paused.Id].DownloadStatus, saved[paused.Id].DataReceived).ShouldBe((DownloadStatus.Stopped, 0L));
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldKeepCompletedOutput_WhenCleanupAndWritersUseLinkedDirectories()
    {
        if (OperatingSystem.IsWindows())
            Skip.Test("Creating symbolic links on Windows requires elevated privileges or developer mode");

        var root = Directory.CreateTempSubdirectory();
        try
        {
            await SetupDatabase(84025, config => config.MovieDownloadTasksCount = 2);
            using var db = IDbContext;
            var movies = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
            var owner = movies[0];
            var contender = movies[1];
            contender.DirectoryMeta.DownloadRootPath = root.FullName;
            contender.DirectoryMeta.MovieFolder = "shared";
            contender.DownloadStatus = DownloadStatus.Queued;
            owner.DirectoryMeta.DestinationRootPath = Path.Combine(root.FullName, "linked");
            owner.DirectoryMeta.MovieFolder = contender.DirectoryMeta.MovieFolder;
            owner.FileName = contender.FileName;
            owner.DownloadStatus = DownloadStatus.Completed;
            db.Entry(owner).State = db.Entry(contender).State = EntityState.Modified;
            await db.SaveChangesAsync(CancellationToken);
            Directory.CreateDirectory(contender.DownloadDirectory);
            Directory.CreateSymbolicLink(
                owner.DirectoryMeta.DestinationRootPath,
                Path.Combine(root.FullName, "Movies")
            );
            var plain = contender.DownloadFilePath.RemoveReapTempSuffix();
            owner.DestinationFilePath.ShouldNotBe(plain);
            byte[] retained = [19, 23, 29];
            await File.WriteAllBytesAsync(owner.DestinationFilePath, retained, CancellationToken);
            await File.WriteAllBytesAsync(contender.DownloadFilePath, [1, 2], CancellationToken);
            (await File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(retained);
            var fs = new System.IO.Abstractions.FileSystem();
            SetupDependencies(b =>
            {
                b.RegisterInstance(fs.File).As<IFile>();
                b.RegisterInstance(fs.Path).As<IPath>();
                b.RegisterInstance(fs.Directory).As<IDirectory>();
                b.RegisterInstance(fs.DirectoryInfo).As<IDirectoryInfoFactory>();
            });
            var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
            using (var held = outputs.TryReservePartial(owner.DestinationFilePath))
            {
                held.ShouldNotBeNull();
                outputs.TryReservePartial(plain).ShouldBeNull();
            }
            (await outputs.TryReserveAsync(db, contender, CancellationToken)).ShouldBeNull();

            var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([contender.ToKey()]));

            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.ShouldBeEmpty();
            File.Exists(contender.DownloadFilePath).ShouldBeFalse();
            (await File.ReadAllBytesAsync(owner.DestinationFilePath, CancellationToken)).ShouldBe(retained);
            (await db.GetDownloadStatusAsync(owner.ToKey())).ShouldBe(DownloadStatus.Completed);
            Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
            using var released = outputs.TryReservePartial(plain);
            released.ShouldNotBeNull();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task ShouldExcludeResumedMovesUntilSharedSourcesAndBothStagingOffsetsAreRetired()
    {
        // Arrange
        await SetupDatabase(88121, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var first = photos[0];
        var second = photos[1];
        second.FileName = first.FileName;
        foreach (var photo in photos)
        {
            photo.DownloadStatus = DownloadStatus.MovePaused;
            photo.DataTotal = photo.DataReceived = 4;
            photo.CurrentFileTransferBytesOffset = photo.FileDataTransferred = 2;
            photo.DownloadSpeed = photo.FileTransferSpeed = 5;
        }
        await db.SaveChangesAsync(CancellationToken);
        second.DownloadFilePath.ShouldBe(first.DownloadFilePath);
        var stages = photos.Select(x => Path.Combine(x.DestinationDirectory, $".{x.Id:N}.reaptemp")).ToArray();
        byte[] previous = [9, 8, 7, 6];
        SetupFileSystem(fs =>
        {
            fs.AddFile(first.DownloadFilePath, new MockFileData(new byte[] { 1, 2, 3, 4 }));
            fs.AddFile(first.DestinationFilePath, new MockFileData(previous));
            foreach (var stage in stages)
                fs.AddFile(stage, new MockFileData(new byte[] { 1, 2 }));
        });
        var file = Mock.Container.Resolve<IFile>();
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        var keys = photos.Select(x => x.ToKey()).ToList();
        foreach (var key in keys)
            dispatcher
                .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
                .Returns(async () =>
                {
                    file.Exists(first.DownloadFilePath).ShouldBeFalse();
                    stages.Any(file.Exists).ShouldBeFalse();
                    outputs.TryReservePartial(first.DownloadFilePath).ShouldBeNull();
                    foreach (var stage in stages)
                        outputs.TryReservePartial(stage).ShouldBeNull();
                    using var competingDb = IDbContext;
                    using var competing = await outputs.TryReserveMoveAsync(
                        competingDb,
                        first,
                        stages[0],
                        CancellationToken
                    );
                    competing.ShouldBeNull();
                })
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand(keys) { SkipCompletedFiles = true }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        (await file.ReadAllBytesAsync(first.DestinationFilePath, CancellationToken)).ShouldBe(previous);
        using var after = IDbContext;
        var saved = await after.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        saved.Select(x => x.ToKey()).ShouldBe(keys);
        foreach (var photo in saved)
        {
            (
                photo.DownloadStatus,
                photo.DataReceived,
                photo.FileDataTransferred,
                photo.CurrentFileTransferBytesOffset
            ).ShouldBe((DownloadStatus.Stopped, 0L, 0L, 0L));
            (photo.DownloadSpeed, photo.FileTransferSpeed).ShouldBe((0L, 0L));
        }
        using var released = outputs.TryReservePartial(first.DownloadFilePath);
        released.ShouldNotBeNull();
        foreach (var stage in stages)
        {
            using var releasedStage = outputs.TryReservePartial(stage);
            releasedStage.ShouldNotBeNull();
        }
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldSkipOnlyUnselectedWriters_WhenCleaningSharedFiles(bool selectWriter, bool stageBusy)
    {
        // Arrange
        await SetupDatabase(88123, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        var writer = photos[0];
        var rejected = photos[1];
        rejected.FileName = writer.FileName;
        writer.DownloadStatus = DownloadStatus.Downloading;
        writer.DataReceived = 3;
        rejected.DownloadStatus = DownloadStatus.StorageError;
        rejected.DataReceived = 0;
        await db.SaveChangesAsync(CancellationToken);
        rejected.DownloadFilePath.ShouldBe(writer.DownloadFilePath);
        var target = selectWriter ? writer : rejected;
        var stage = Path.Combine(target.DestinationDirectory, $".{target.Id:N}.reaptemp");
        byte[] source = [7, 8, 9];
        SetupFileSystem(fs =>
        {
            fs.AddFile(writer.DownloadFilePath, new MockFileData(source));
            if (stageBusy)
                fs.AddFile(stage, new MockFileData(source[..2]));
        });
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        using var active = await outputs.TryReserveAsync(db, writer, CancellationToken);
        active.ShouldNotBeNull();
        using var staging = stageBusy ? outputs.TryReservePartial(stage) : null;
        if (stageBusy)
            staging.ShouldNotBeNull();

        // Act
        var result = await TestHandlerExecuteAsync(new DeleteDownloadTaskFilesCommand([target.ToKey()]));

        // Assert
        result.IsCancelled.ShouldBeFalse();
        if (selectWriter || stageBusy)
        {
            result.IsFailed.ShouldBeTrue();
            result.Errors.ShouldHaveSingleItem().Message.ShouldContain(target.Id.ToString());
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
        }
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(writer.DownloadFilePath, CancellationToken)).ShouldBe(source);
        outputs.TryReservePartial(writer.DownloadFilePath).ShouldBeNull();
        outputs.TryReservePartial(writer.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeNull();
        if (stageBusy)
        {
            (await file.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(source[..2]);
            outputs.TryReservePartial(stage).ShouldBeNull();
        }
        using var after = IDbContext;
        var saved = await after.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        saved
            .Select(x => (x.ToKey(), x.DownloadStatus, x.DataReceived))
            .ShouldBe([
                (writer.ToKey(), DownloadStatus.Downloading, 3L),
                (rejected.ToKey(), DownloadStatus.StorageError, 0L),
            ]);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreserveSourceAndOffsets_WhenOnlyTheStagingPathIsBusy(bool partialOnly)
    {
        // Arrange
        await SetupDatabase(88122, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var movie = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        movie.DownloadStatus = DownloadStatus.MovePaused;
        movie.DataTotal = movie.DataReceived = 4;
        movie.FileDataTransferred = movie.CurrentFileTransferBytesOffset = 2;
        await db.SaveChangesAsync(CancellationToken);
        var key = movie.ToKey();
        var stage = Path.Combine(movie.DestinationDirectory, $".{movie.Id:N}.reaptemp");
        byte[] source = [1, 2, 3, 4];
        SetupFileSystem(fs =>
        {
            fs.AddFile(movie.DownloadFilePath, new MockFileData(source));
            fs.AddFile(stage, new MockFileData(source[..2]));
        });
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        using var owner = outputs.TryReservePartial(stage);
        owner.ShouldNotBeNull();

        // Act
        var result = await TestHandlerExecuteAsync(
            new DeleteDownloadTaskFilesCommand([key]) { SkipCompletedFiles = partialOnly }
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(key.Id.ToString());
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(movie.DownloadFilePath, CancellationToken)).ShouldBe(source);
        (await file.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(source[..2]);
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, DownloadStatus.MovePaused, 4L, 2L, 2L));
        outputs.TryReservePartial(stage).ShouldBeNull();
        using var freeSource = outputs.TryReservePartial(movie.DownloadFilePath);
        freeSource.ShouldNotBeNull();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRetryRemovingPhotoSource_WhenFirstCopyStageWasAlreadyDeleted(bool renamed)
    {
        // Arrange
        await SetupDatabase(88120, config =>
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
        await db.SaveChangesAsync(CancellationToken);
        var stage = Path.Combine(photo.DestinationDirectory, $".{photo.Id:N}.new.reaptemp");
        var sourcePath = renamed ? photo.DownloadFilePath.RemoveReapTempSuffix() : photo.DownloadFilePath;
        byte[] source = [1, 2, 3, 4];
        SetupFileSystem(fs =>
        {
            fs.AddFile(stage, new MockFileData(source[..2]));
            fs.AddFile(sourcePath, new MockFileData(source));
        });
        var file = Mock.Container.Resolve<IFile>();
        var sourceDeleteAttempts = 0;
        var failingFile = new Mock<IFile>(MockBehavior.Strict);
        failingFile.Setup(x => x.Exists(It.IsAny<string>())).Returns<string>(path => file.Exists(path));
        failingFile.Setup(x => x.Delete(stage)).Callback(() => file.Delete(stage)).Verifiable(Times.Once());
        failingFile
            .Setup(x => x.Delete(sourcePath))
            .Callback(() =>
            {
                if (++sourceDeleteAttempts == 1)
                    throw new IOException("Source locked");
                file.Delete(sourcePath);
            })
            .Verifiable(Times.Exactly(2));
        SetupDependencies(builder => builder.RegisterInstance(failingFile.Object).As<IFile>());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(photo.ToKey(), DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var command = new DeleteDownloadTaskFilesCommand([photo.ToKey()]) { PartialsOnly = !renamed };

        // Act
        var failed = await TestHandlerExecuteAsync(command);

        // Assert
        (failed.IsFailed, failed.Errors.Count).ShouldBe((true, 2));
        file.Exists(stage).ShouldBeFalse();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(source);
        var retained = await db.DownloadTaskPhotoImageFiles.AsNoTracking().SingleAsync(CancellationToken);
        (retained.ToKey(), retained.DownloadStatus, retained.DataReceived, retained.FileDataTransferred).ShouldBe(
            (photo.ToKey(), DownloadStatus.MovePaused, photo.DataTotal, 2L)
        );
        var retry = await TestHandlerExecuteAsync(command);
        (retry.IsSuccess, retry.Errors.Count).ShouldBe((true, 0));
        file.Exists(sourcePath).ShouldBeFalse();
        (await db.GetDownloadStatusAsync(photo.ToKey())).ShouldBe(DownloadStatus.Stopped);
        failingFile.Verify();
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
