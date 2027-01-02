using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class EnrichFolderPathDirectoryStatsCommandUnitTests : BaseCommandUnitTest<EnrichFolderPathDirectoryStatsCommand>
{
    [Test]
    public async Task ShouldPopulateDirectoryCapacityWithoutChangingFolderConfiguration_WhenPathsAreValid()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        var folderPaths = new List<FolderPath>
        {
            new(FolderType.MovieFolder, "Movies", "/mnt/media/movies") { Id = 11 },
            new(FolderType.TvShowFolder, "Shows", "/mnt/archive/shows") { Id = 12 },
            new(FolderType.MovieFolder, "Movies", "/mnt/media/movies") { Id = 13 },
        };
        var expectedConfiguration = folderPaths.Select(x => (x.FolderType, x.DisplayName, x.DirectoryPath)).ToList();
        var driveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        driveInfo.SetupGet(x => x.AvailableFreeSpace).Returns(50).Verifiable(Times.Exactly(2));
        driveInfo.SetupGet(x => x.TotalSize).Returns(200).Verifiable(Times.Exactly(2));
        var archive = new Mock<IDriveInfo>(MockBehavior.Strict);
        archive.SetupGet(x => x.AvailableFreeSpace).Returns(7).Verifiable(Times.Once());
        archive.SetupGet(x => x.TotalSize).Returns(900).Verifiable(Times.Once());
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory
            .Setup(x => x.New(folderPaths[0].DirectoryPath))
            .Returns(driveInfo.Object)
            .Verifiable(Times.Exactly(2));
        driveInfoFactory
            .Setup(x => x.New(folderPaths[1].DirectoryPath))
            .Returns(archive.Object)
            .Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Exactly(3));
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        var storage = new MockFileSystem();
        storage.AddDirectory(folderPaths[0].DirectoryPath);
        storage.AddDirectory(folderPaths[1].DirectoryPath);
        fileSystem.SetupGet(x => x.File).Returns(storage.File).Verifiable(Times.Exactly(3));
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(6));
        directory.Setup(x => x.GetDirectoryRoot(It.IsAny<string>())).Verifiable(Times.Never());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folderPaths }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.Select(x => x.FolderPath.Id).ShouldBe([11, 12, 13]);
        result
            .Value.Select(x => x.Health)
            .ShouldBe([FolderPathHealth.Writable, FolderPathHealth.Writable, FolderPathHealth.Writable]);
        for (var i = 0; i < folderPaths.Count; i++)
            result.Value[i].FolderPath.ShouldBeSameAs(folderPaths[i]);
        result
            .Value.Select(x =>
                (x.FolderPath.AvailableFreeSpace, x.FolderPath.TotalSize, x.DirectoryExists, x.FreeBytes, x.TotalBytes)
            )
            .ShouldBe([(50L, 200L, true, 50L, 200L), (7L, 900L, true, 7L, 900L), (50L, 200L, true, 50L, 200L)]);
        archive.Verify();
        fileSystem.Verify();
        folderPaths.Select(x => (x.FolderType, x.DisplayName, x.DirectoryPath)).ShouldBe(expectedConfiguration);
        driveInfoFactory.Verify();
        driveInfo.Verify();
        directory.Verify();
    }

    [Test]
    public async Task ShouldReportCapacityOfEachMountedDirectory_OnWindows()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Windows);
        var downloads = new FolderPath(FolderType.DownloadFolder, "Downloads", @"C:\Downloads");
        var movies = new FolderPath(FolderType.MovieFolder, "Movies", @"C:\Media\Movies");
        var shows = new FolderPath(FolderType.TvShowFolder, "Shows", @"\\nas\share\Shows");
        var directory = Mock.Mock<IDirectory>();
        SetupWritablePaths(directory, downloads, movies, shows);
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"C:\Downloads\")).Returns((80L, 100L)).Verifiable(Times.Once());
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"C:\Media\Movies\"))
            .Returns((2L, 200L))
            .Verifiable(Times.Once());
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"\\nas\share\Shows\"))
            .Returns((50L, 300L))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [downloads, movies, shows] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.Select(x => x.FolderPath).ShouldBe([downloads, movies, shows]);
        result
            .Value.Select(x => x.Health)
            .ShouldBe([FolderPathHealth.Writable, FolderPathHealth.Writable, FolderPathHealth.Writable]);
        result
            .Value.Select(x =>
                (x.FolderPath.AvailableFreeSpace, x.FolderPath.TotalSize, x.DirectoryExists, x.FreeBytes, x.TotalBytes)
            )
            .ShouldBe([(80L, 100L, true, 80L, 100L), (2L, 200L, true, 2L, 200L), (50L, 300L, true, 50L, 300L)]);
        disk.Verify();
        directory.Verify();
        directory.Verify(x => x.GetDirectoryRoot(It.IsAny<string>()), Times.Never());
    }

    [Test]
    public async Task ShouldKeepUnavailableWindowsCapacityUnknownWithoutSkippingLaterVolumes()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Windows);
        var full = new FolderPath(FolderType.TvShowFolder, "Shows", @"\\nas\share\Shows");
        var offline = new FolderPath(FolderType.MovieFolder, "Offline", @"\\nas\offline\Movies");
        var missing = new FolderPath(FolderType.MovieFolder, "Missing", @"E:\Movies");
        var relative = new FolderPath(FolderType.DownloadFolder, "Downloads", @"C:Downloads");
        var denied = new FolderPath(FolderType.MovieFolder, "Movies", @"C:\Media\Movies");
        var readable = new FolderPath(FolderType.DownloadFolder, "Healthy", @"D:\Downloads");
        List<FolderPath> folders = [full, offline, missing, relative, denied, readable];
        var directory = Mock.Mock<IDirectory>();
        SetupWritablePaths(directory, full, offline, denied, readable);
        directory
            .Setup(x => x.FileSystem.File.GetAttributes(missing.DirectoryPath))
            .Throws<DirectoryNotFoundException>()
            .Verifiable(Times.Once());
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"\\nas\share\Shows\")).Returns((0L, 300L));
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"\\nas\offline\Movies\")).Throws<IOException>();
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"C:\Media\Movies\")).Throws<UnauthorizedAccessException>();
        disk.Setup(x => x.GetWindowsDirectoryCapacity(@"D:\Downloads\")).Returns((80L, 100L));

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folders }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.Select(x => x.FolderPath).ShouldBe(folders);
        result
            .Value.Select(x =>
                (x.FolderPath.AvailableFreeSpace, x.FolderPath.TotalSize, x.DirectoryExists, x.FreeBytes, x.TotalBytes)
            )
            .ShouldBe([
                (0L, 300L, true, 0L, 300L),
                (0L, 0L, true, null, null),
                (0L, 0L, false, null, null),
                (0L, 0L, false, null, null),
                (0L, 0L, true, null, null),
                (80L, 100L, true, 80L, 100L),
            ]);
        result
            .Value.Select(x => x.Health)
            .ShouldBe([
                FolderPathHealth.Writable,
                FolderPathHealth.Writable,
                FolderPathHealth.Missing,
                FolderPathHealth.Invalid,
                FolderPathHealth.Writable,
                FolderPathHealth.Writable,
            ]);
        directory.Verify(x => x.FileSystem.File.GetAttributes(relative.DirectoryPath), Times.Never());
        directory.Verify();
        disk.Verify(x => x.GetWindowsDirectoryCapacity(@"C:\Media\Movies\"), Times.Once());
        disk.Verify(x => x.GetWindowsDirectoryCapacity(@"\\nas\share\Shows\"), Times.Once());
        disk.Verify(x => x.GetWindowsDirectoryCapacity(@"\\nas\offline\Movies\"), Times.Once());
        disk.Verify(x => x.GetWindowsDirectoryCapacity(@"D:\Downloads\"), Times.Once());
        disk.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepFolderPathsAndEnrichRemainingPaths_WhenDriveCapacityLookupThrows(bool failOnTotalSize)
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        var folderPaths = new List<FolderPath>
        {
            new(FolderType.MovieFolder, "Movies", "/Games"),
            new(FolderType.TvShowFolder, "Shows", "/mnt/media/shows"),
        };
        var failedDriveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        var error = new IOException("Drive unavailable");
        if (failOnTotalSize)
        {
            failedDriveInfo.SetupGet(x => x.AvailableFreeSpace).Returns(123).Verifiable(Times.Once());
            failedDriveInfo.SetupGet(x => x.TotalSize).Throws(error).Verifiable(Times.Once());
        }
        else
        {
            failedDriveInfo.SetupGet(x => x.AvailableFreeSpace).Throws(error).Verifiable(Times.Once());
            failedDriveInfo.SetupGet(x => x.TotalSize).Verifiable(Times.Never());
        }
        var validDriveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        validDriveInfo.SetupGet(x => x.AvailableFreeSpace).Returns(50).Verifiable(Times.Once());
        validDriveInfo.SetupGet(x => x.TotalSize).Returns(200).Verifiable(Times.Once());
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory
            .Setup(x => x.New(folderPaths[0].DirectoryPath))
            .Returns(failedDriveInfo.Object)
            .Verifiable(Times.Once());
        driveInfoFactory
            .Setup(x => x.New(folderPaths[1].DirectoryPath))
            .Returns(validDriveInfo.Object)
            .Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Exactly(2));
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        var storage = new MockFileSystem();
        storage.AddDirectory(folderPaths[0].DirectoryPath);
        storage.AddDirectory(folderPaths[1].DirectoryPath);
        fileSystem.SetupGet(x => x.File).Returns(storage.File).Verifiable(Times.Exactly(2));
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(4));
        directory.Setup(x => x.GetDirectoryRoot(It.IsAny<string>())).Verifiable(Times.Never());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());
        using var logContext = TestCorrelator.CreateContext();

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folderPaths }
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.FolderPath).ShouldBe(folderPaths);
        result
            .Value.Select(x =>
                (x.FolderPath.AvailableFreeSpace, x.FolderPath.TotalSize, x.DirectoryExists, x.FreeBytes, x.TotalBytes)
            )
            .ShouldBe([(0L, 0L, true, null, null), (50L, 200L, true, 50L, 200L)]);
        result.Value.Select(x => x.FolderPath.DirectoryPath).ShouldBe(["/Games", "/mnt/media/shows"]);
        var diagnostic = TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Single(x => x.MessageTemplate.Text == "Unable to read capacity for folder {DirectoryPath}");
        diagnostic.Properties["DirectoryPath"].ShouldBeOfType<Serilog.Events.ScalarValue>().Value.ShouldBe("/Games");
        diagnostic.Exception.ShouldBeSameAs(error);
        fileSystem.Verify();
        driveInfoFactory.Verify();
        failedDriveInfo.Verify();
        validDriveInfo.Verify();
        directory.Verify();
    }

    [Test]
    public async Task ShouldReportMissingDirectoryWithoutReadingCapacity()
    {
        // Arrange
        var folderPath = new FolderPath(FolderType.MovieFolder, "Movies", "/missing/movies");
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        directory
            .Setup(x => x.FileSystem.File.GetAttributes(folderPath.DirectoryPath))
            .Throws<DirectoryNotFoundException>()
            .Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result
            .Value.Select(x => (x.FolderPath, x.DirectoryExists, x.FreeBytes, x.TotalBytes))
            .ShouldBe([(folderPath, false, null, null)]);
        result.Value.Single().Health.ShouldBe(FolderPathHealth.Missing);
        directory.Verify(x => x.FileSystem.File.Open(It.IsAny<string>(), It.IsAny<FileStreamOptions>()), Times.Never());
        directory.VerifyGet(x => x.FileSystem.DriveInfo, Times.Never());
        directory.Verify();
    }

    [Test]
    public async Task ShouldKeepMixedFolderPathHealthObservations_WhenPathsAreMissingNotDirectoriesOrUnavailable()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        var blank = new FolderPath(FolderType.DownloadFolder, "Blank", "");
        var relative = new FolderPath(FolderType.MovieFolder, "Relative", "movies");
        var denied = new FolderPath(FolderType.MovieFolder, "Denied", "/denied");
        var missing = new FolderPath(FolderType.MovieFolder, "Missing", "/missing/movies");
        var notDirectory = new FolderPath(FolderType.MovieFolder, "File", "/media/file");
        var unavailable = new FolderPath(FolderType.TvShowFolder, "Offline", "/offline/shows");
        var file = new Mock<IFile>(MockBehavior.Strict);
        file.Setup(x => x.GetAttributes(missing.DirectoryPath))
            .Throws(new FileNotFoundException())
            .Verifiable(Times.Once());
        file.Setup(x => x.GetAttributes(notDirectory.DirectoryPath))
            .Returns(FileAttributes.Normal)
            .Verifiable(Times.Once());
        file.Setup(x => x.GetAttributes(unavailable.DirectoryPath)).Throws(new IOException()).Verifiable(Times.Once());
        file.Setup(x => x.GetAttributes(denied.DirectoryPath))
            .Throws<UnauthorizedAccessException>()
            .Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(file.Object).Verifiable(Times.Exactly(4));
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(4));
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand
            {
                FolderPaths = [blank, relative, missing, notDirectory, unavailable, denied],
            }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result
            .Value.Select(x => (x.FolderPath, x.DirectoryExists, x.Health))
            .ShouldBe([
                (blank, false, FolderPathHealth.Invalid),
                (relative, false, FolderPathHealth.Invalid),
                (missing, false, FolderPathHealth.Missing),
                (notDirectory, false, FolderPathHealth.NotDirectory),
                (unavailable, false, FolderPathHealth.Unavailable),
                (denied, false, FolderPathHealth.Unavailable),
            ]);
        result
            .Value.Select(x => x.HealthReason)
            .ShouldBe([
                "The configured path is invalid.",
                "The configured path is invalid.",
                "The configured directory does not exist.",
                "The configured path exists but is not a directory.",
                "The configured directory's health could not be determined.",
                "The configured directory's health could not be determined.",
            ]);
        file.Verify(x => x.Open(It.IsAny<string>(), It.IsAny<FileStreamOptions>()), Times.Never());
        file.Verify();
        fileSystem.Verify();
        directory.Verify();
    }

    [Test]
    [Arguments(false, 0, FolderPathHealth.NotWritable)]
    [Arguments(false, 30, FolderPathHealth.NotWritable)]
    [Arguments(true, unchecked((int)0x80070013), FolderPathHealth.NotWritable)]
    [Arguments(false, 19, FolderPathHealth.Unavailable)]
    [Arguments(true, unchecked((int)0x8007001E), FolderPathHealth.Unavailable)]
    public async Task ShouldPreserveCapacity_WhenWriteProbeFails(bool windows, int errorCode, FolderPathHealth expected)
    {
        // Arrange
        SetAppBuildInfo(build =>
            build.CurrentOS = windows ? OperatingSystemPlatform.Windows : OperatingSystemPlatform.Linux
        );
        var path = windows ? @"\\nas\share\Movies" : "/readonly/movies";
        var folder = new FolderPath(FolderType.MovieFolder, "Movies", path);
        Exception failure =
            errorCode == 0 ? new UnauthorizedAccessException() : new IOException("Storage failure", errorCode);
        var directory = Mock.Mock<IDirectory>();
        directory
            .Setup(x => x.FileSystem.File.GetAttributes(path))
            .Returns(FileAttributes.Directory)
            .Verifiable(Times.Once());
        directory
            .Setup(x =>
                x.FileSystem.File.Open(
                    It.Is<string>(name => Path.GetDirectoryName(name) == path),
                    It.Is<FileStreamOptions>(options =>
                        options.Mode == FileMode.CreateNew
                        && options.Access == FileAccess.Write
                        && options.Options == FileOptions.DeleteOnClose
                    )
                )
            )
            .Throws(failure)
            .Verifiable(Times.Once());
        var disk = Mock.Mock<IDiskProvider>();
        if (windows)
            disk.Setup(x => x.GetWindowsDirectoryCapacity(path + @"\")).Returns((10L, 100L)).Verifiable(Times.Once());
        else
        {
            directory
                .Setup(x => x.FileSystem.DriveInfo.New(path).AvailableFreeSpace)
                .Returns(10L)
                .Verifiable(Times.Once());
            directory.Setup(x => x.FileSystem.DriveInfo.New(path).TotalSize).Returns(100L).Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folder] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var observation = result.Value.ShouldHaveSingleItem();
        (observation.DirectoryExists, observation.Health, observation.FreeBytes, observation.TotalBytes).ShouldBe(
            (true, expected, 10L, 100L)
        );
        observation.HealthReason.ShouldBe(
            expected == FolderPathHealth.NotWritable
                ? "The Reaparr process does not have write access to the configured directory."
                : "The configured directory's health could not be determined."
        );
        directory.Verify();
        disk.Verify();
    }

    [Test]
    public async Task ShouldLeaveMediaIntactAndNoProbeFiles_WhenCheckingSavedPaths()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = new AppBuildInfo().CurrentOS);
        var storage = new System.IO.Abstractions.FileSystem();
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var media = Path.Combine(root.FullName, "existing.mkv");
            await File.WriteAllTextAsync(media, "original", CancellationToken);
            var missing = new FolderPath(FolderType.MovieFolder, "Missing", Path.Combine(root.FullName, "missing"));
            var file = new FolderPath(FolderType.MovieFolder, "File", media);
            var movies = new FolderPath(FolderType.MovieFolder, "Movies", root.FullName);
            SetupDependencies(builder => builder.RegisterInstance(storage.Directory).As<IDirectory>());

            // Act
            var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
                new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [missing, file, movies] }
            );

            // Assert
            (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
            result
                .Value.Select(x => x.Health)
                .ShouldBe([FolderPathHealth.Missing, FolderPathHealth.NotDirectory, FolderPathHealth.Writable]);
            Directory.GetFileSystemEntries(root.FullName).ShouldBe([media]);
            (await File.ReadAllTextAsync(media, CancellationToken)).ShouldBe("original");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void SetupWritablePaths(Mock<IDirectory> directory, params FolderPath[] folders)
    {
        var storage = new MockFileSystem();
        foreach (var folder in folders)
        {
            directory
                .Setup(x => x.FileSystem.File.GetAttributes(folder.DirectoryPath))
                .Returns(FileAttributes.Directory)
                .Verifiable(Times.Once());
            directory
                .Setup(x =>
                    x.FileSystem.File.Open(
                        It.Is<string>(path => Path.GetDirectoryName(path) == folder.DirectoryPath),
                        It.Is<FileStreamOptions>(options =>
                            options.Mode == FileMode.CreateNew
                            && options.Access == FileAccess.Write
                            && options.Options == FileOptions.DeleteOnClose
                        )
                    )
                )
                .Returns(() => storage.File.Create("/probe"))
                .Verifiable(Times.Once());
        }
    }

    [Test]
    public async Task ShouldKeepDirectoryCapacityPropertiesOutOfTheEfModel()
    {
        // Arrange
        await SetupDatabase(61003);
        var folderPathEntity = ((DbContext)IDbContext).Model.FindEntityType(typeof(FolderPath)).ShouldNotBeNull();

        // Act
        var availableFreeSpaceProperty = folderPathEntity.FindProperty(nameof(FolderPath.AvailableFreeSpace));
        var totalSizeProperty = folderPathEntity.FindProperty(nameof(FolderPath.TotalSize));

        // Assert
        availableFreeSpaceProperty.ShouldBeNull();
        totalSizeProperty.ShouldBeNull();
    }
}
