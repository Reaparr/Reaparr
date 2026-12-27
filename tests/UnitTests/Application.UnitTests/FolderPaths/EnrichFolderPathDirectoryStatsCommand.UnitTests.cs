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
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(3));
        directory.Setup(x => x.Exists(folderPaths[0].DirectoryPath)).Returns(true).Verifiable(Times.Exactly(2));
        directory.Setup(x => x.Exists(folderPaths[1].DirectoryPath)).Returns(true).Verifiable(Times.Once());
        directory.Setup(x => x.GetDirectoryRoot(It.IsAny<string>())).Verifiable(Times.Never());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folderPaths }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.Select(x => x.FolderPath.Id).ShouldBe([11, 12, 13]);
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
        directory.Setup(x => x.Exists(downloads.DirectoryPath)).Returns(true).Verifiable(Times.Once());
        directory.Setup(x => x.Exists(movies.DirectoryPath)).Returns(true).Verifiable(Times.Once());
        directory.Setup(x => x.Exists(shows.DirectoryPath)).Returns(true).Verifiable(Times.Once());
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
        foreach (var folder in folders)
            directory
                .Setup(x => x.Exists(folder.DirectoryPath))
                .Returns(folder.DirectoryPath != missing.DirectoryPath)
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
                (0L, 0L, true, null, null),
                (0L, 0L, true, null, null),
                (80L, 100L, true, 80L, 100L),
            ]);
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
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(2));
        directory.Setup(x => x.Exists(folderPaths[0].DirectoryPath)).Returns(true).Verifiable(Times.Once());
        directory.Setup(x => x.Exists(folderPaths[1].DirectoryPath)).Returns(true).Verifiable(Times.Once());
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
        directory.Setup(x => x.Exists(folderPath.DirectoryPath)).Returns(false).Verifiable(Times.Once());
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
        directory.Verify();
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
