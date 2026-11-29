using System.IO.Abstractions;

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
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Exactly(2));
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Exactly(2));
        directory.Setup(x => x.GetDirectoryRoot(It.IsAny<string>())).Verifiable(Times.Never());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPath>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folderPaths }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.ShouldBeSameAs(folderPaths);
        result.Value.Select(x => (x.AvailableFreeSpace, x.TotalSize)).ShouldBe([(50L, 200L), (50L, 200L)]);
        folderPaths.Select(x => (x.FolderType, x.DisplayName, x.DirectoryPath)).ShouldBe(expectedConfiguration);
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
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object);
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Once());
        directory.Setup(x => x.GetDirectoryRoot(folderPath.DirectoryPath)).Returns("D:\\").Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPath>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] }
        );

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.ShouldBe([folderPath]);
        (folderPath.AvailableFreeSpace, folderPath.TotalSize).ShouldBe((75L, 300L));
        driveInfoFactory.Verify();
        driveInfo.Verify();
        directory.Verify();
    }

    [Test]
    public async Task ShouldReturnFailureWithoutEnrichingLaterPaths_WhenDriveCapacityLookupThrows()
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        var folderPaths = new List<FolderPath>
        {
            new(FolderType.MovieFolder, "Movies", "/mnt/media/movies"),
            new(FolderType.TvShowFolder, "Shows", "/mnt/media/shows"),
        };
        var driveInfo = new Mock<IDriveInfo>(MockBehavior.Strict);
        driveInfo
            .SetupGet(x => x.AvailableFreeSpace)
            .Throws(new IOException("Drive unavailable"))
            .Verifiable(Times.Once());
        driveInfo.SetupGet(x => x.TotalSize).Verifiable(Times.Never());
        var driveInfoFactory = new Mock<IDriveInfoFactory>(MockBehavior.Strict);
        driveInfoFactory
            .Setup(x => x.New(folderPaths[0].DirectoryPath))
            .Returns(driveInfo.Object)
            .Verifiable(Times.Once());
        driveInfoFactory.Setup(x => x.New(folderPaths[1].DirectoryPath)).Verifiable(Times.Never());
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.SetupGet(x => x.DriveInfo).Returns(driveInfoFactory.Object).Verifiable(Times.Once());
        var directory = new Mock<IDirectory>(MockBehavior.Strict);
        directory.SetupGet(x => x.FileSystem).Returns(fileSystem.Object).Verifiable(Times.Once());
        directory.Setup(x => x.GetDirectoryRoot(It.IsAny<string>())).Verifiable(Times.Never());
        SetupDependencies(builder => builder.RegisterInstance(directory.Object).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync<List<FolderPath>>(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = folderPaths }
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (folderPaths[0].AvailableFreeSpace, folderPaths[0].TotalSize).ShouldBe((0L, 0L));
        (folderPaths[1].AvailableFreeSpace, folderPaths[1].TotalSize).ShouldBe((0L, 0L));
        driveInfoFactory.Verify();
        driveInfo.Verify();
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
