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
            new(FolderType.MovieFolder, "Movies", "/mnt/media/movies"),
            new(FolderType.TvShowFolder, "Shows", "/mnt/media/shows"),
        };
        var expectedConfiguration = folderPaths.Select(x => (x.FolderType, x.DisplayName, x.DirectoryPath)).ToList();
        var driveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        driveInfo.SetupGet(x => x.AvailableFreeSpace).Returns(50).Verifiable(Times.Exactly(2));
        driveInfo.SetupGet(x => x.TotalSize).Returns(200).Verifiable(Times.Exactly(2));
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory
            .Setup(x => x.New(folderPaths[0].DirectoryPath))
            .Returns(driveInfo.Object)
            .Verifiable(Times.Once());
        driveInfoFactory
            .Setup(x => x.New(folderPaths[1].DirectoryPath))
            .Returns(driveInfo.Object)
            .Verifiable(Times.Once());
        var attributes = new Mock<IFile>(MockBehavior.Strict);
        attributes.Setup(x => x.GetAttributes(folderPaths[0].DirectoryPath)).Returns(FileAttributes.Directory).Verifiable(Times.Once());
        attributes.Setup(x => x.GetAttributes(folderPaths[1].DirectoryPath)).Returns(FileAttributes.Directory).Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(attributes.Object).Verifiable(Times.Exactly(2));
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Exactly(2));
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(4));
        directory.Setup(x => x.GetDirectoryRoot(It.IsAny<string>())).Verifiable(Times.Never());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folderPaths }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.Select(x => x.FolderPath).ShouldBe(folderPaths);
        result
            .Value.Select(x =>
                (x.FolderPath.AvailableFreeSpace, x.FolderPath.TotalSize, x.DirectoryState, x.FreeBytes, x.TotalBytes)
            )
            .ShouldBe([
                (50L, 200L, FolderPathDirectoryState.Exists, 50L, 200L),
                (50L, 200L, FolderPathDirectoryState.Exists, 50L, 200L),
            ]);
        folderPaths.Select(x => (x.FolderType, x.DisplayName, x.DirectoryPath)).ShouldBe(expectedConfiguration);
        attributes.Verify();
        driveInfoFactory.Verify();
        driveInfo.Verify();
        directory.Verify();
    }

    [Test]
    public async Task ShouldUseDirectoryRootBeforeReadingDriveCapacity_OnWindows()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Windows);
        var folderPath = new FolderPath(FolderType.MovieFolder, "Movies", @"D:\Media\Movies");
        var driveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        driveInfo.SetupGet(x => x.AvailableFreeSpace).Returns(75).Verifiable(Times.Once());
        driveInfo.SetupGet(x => x.TotalSize).Returns(300).Verifiable(Times.Once());
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory.Setup(x => x.New(@"D:\")).Returns(driveInfo.Object).Verifiable(Times.Once());
        var attributes = new Mock<IFile>(MockBehavior.Strict);
        attributes.Setup(x => x.GetAttributes(folderPath.DirectoryPath)).Returns(FileAttributes.Directory).Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(attributes.Object).Verifiable(Times.Once());
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object);
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(2));
        directory.Setup(x => x.GetDirectoryRoot(folderPath.DirectoryPath)).Returns("D:\\").Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.Select(x => x.FolderPath).ShouldBe([folderPath]);
        (folderPath.AvailableFreeSpace, folderPath.TotalSize, result.Value[0].DirectoryState).ShouldBe(
            (75L, 300L, FolderPathDirectoryState.Exists)
        );
        attributes.Verify();
        driveInfoFactory.Verify();
        driveInfo.Verify();
        directory.Verify();
    }

    [Test]
    public async Task ShouldKeepFolderPathsAndEnrichRemainingPaths_WhenDriveCapacityLookupThrows()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        var folderPaths = new List<FolderPath>
        {
            new(FolderType.MovieFolder, "Movies", "/Games"),
            new(FolderType.TvShowFolder, "Shows", "/mnt/media/shows"),
        };
        var failedDriveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        failedDriveInfo
            .SetupGet(x => x.AvailableFreeSpace)
            .Throws(new IOException("Drive unavailable"))
            .Verifiable(Times.Once());
        failedDriveInfo.SetupGet(x => x.TotalSize).Verifiable(Times.Never());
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
        var attributes = new Mock<IFile>(MockBehavior.Strict);
        attributes.Setup(x => x.GetAttributes(folderPaths[0].DirectoryPath)).Returns(FileAttributes.Directory).Verifiable(Times.Once());
        attributes.Setup(x => x.GetAttributes(folderPaths[1].DirectoryPath)).Returns(FileAttributes.Directory).Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(attributes.Object).Verifiable(Times.Exactly(2));
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Exactly(2));
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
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
                (x.FolderPath.AvailableFreeSpace, x.FolderPath.TotalSize, x.DirectoryState, x.FreeBytes, x.TotalBytes)
            )
            .ShouldBe([
                (0L, 0L, FolderPathDirectoryState.Exists, null, null),
                (50L, 200L, FolderPathDirectoryState.Exists, 50L, 200L),
            ]);
        result.Value.Select(x => x.FolderPath.DirectoryPath).ShouldBe(["/Games", "/mnt/media/shows"]);
        var diagnostic = TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Single(x => x.MessageTemplate.Text == "Unable to read capacity for folder {DirectoryPath}");
        diagnostic.Properties["DirectoryPath"].ShouldBeOfType<Serilog.Events.ScalarValue>().Value.ShouldBe("/Games");
        diagnostic.Exception.ShouldBeOfType<IOException>().Message.ShouldBe("Drive unavailable");
        attributes.Verify();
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
        var attributes = new Mock<IFile>(MockBehavior.Strict);
        attributes
            .Setup(x => x.GetAttributes(folderPath.DirectoryPath))
            .Throws(new FileNotFoundException("Not found"))
            .Verifiable(Times.Once());
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory.Setup(x => x.New(It.IsAny<string>())).Verifiable(Times.Never());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(attributes.Object).Verifiable(Times.Once());
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Never());
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result
            .Value.Select(x => (x.FolderPath, x.DirectoryState, x.FreeBytes, x.TotalBytes))
            .ShouldBe([(folderPath, FolderPathDirectoryState.Missing, null, null)]);
        attributes.Verify();
        directory.Verify();
        fileSystem.Verify();
        driveInfoFactory.Verify();
    }

    [Test]
    public async Task ShouldReportUnknownDirectoryWithoutReadingCapacity_WhenAttributeProbeIsUnauthorized()
    {
        // Arrange
        var folderPath = new FolderPath(FolderType.MovieFolder, "Movies", "/protected/movies");
        var attributes = new Mock<IFile>(MockBehavior.Strict);
        attributes
            .Setup(x => x.GetAttributes(folderPath.DirectoryPath))
            .Throws(new UnauthorizedAccessException("Access denied"))
            .Verifiable(Times.Once());
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory.Setup(x => x.New(It.IsAny<string>())).Verifiable(Times.Never());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(attributes.Object).Verifiable(Times.Once());
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Never());
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());
        using var logContext = TestCorrelator.CreateContext();

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result
            .Value.Select(x => (x.FolderPath, x.DirectoryState, x.FreeBytes, x.TotalBytes))
            .ShouldBe([(folderPath, FolderPathDirectoryState.Unknown, null, null)]);
        TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Single(x => x.MessageTemplate.Text == "Unable to determine whether folder exists at {DirectoryPath}")
            .Exception.ShouldBeOfType<UnauthorizedAccessException>();
        attributes.Verify();
        directory.Verify();
        fileSystem.Verify();
        driveInfoFactory.Verify();
    }

    [Test]
    public async Task ShouldReportUnknown_WhenPathAttributesAreNotForADirectory()
    {
        // Arrange
        var folderPath = new FolderPath(FolderType.MovieFolder, "Movies", "/files/movies");
        var attributes = new Mock<IFile>(MockBehavior.Strict);
        attributes
            .Setup(x => x.GetAttributes(folderPath.DirectoryPath))
            .Returns(FileAttributes.Normal)
            .Verifiable(Times.Once());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.File).Returns(attributes.Object).Verifiable(Times.Once());
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPathStorageObservation>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result
            .Value.Select(x => (x.FolderPath, x.DirectoryState, x.FreeBytes, x.TotalBytes))
            .ShouldBe([(folderPath, FolderPathDirectoryState.Unknown, null, null)]);
        attributes.Verify();
        directory.Verify();
        fileSystem.Verify();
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
