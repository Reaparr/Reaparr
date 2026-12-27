using ByteSizeLib;

namespace Reaparr.Application.UnitTests;

public class EnsureDownloadDirectoryCommandUnitTests : BaseCommandUnitTest<EnsureDownloadDirectoryCommand>
{
    // -------------------------------------------------------------------------
    // Validator tests
    // -------------------------------------------------------------------------

    [Test]
    public async Task ShouldReturnFailedResult_WhenDirectoryIsEmpty()
    {
        // Arrange
        var command = new EnsureDownloadDirectoryCommand(string.Empty, 1024);

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.ShouldContain(e => e.Message.Contains("Directory cannot be empty"));
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(It.IsAny<string>()), Times.Never());
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
    }

    [Test]
    public async Task ShouldCreateDirectoryAndSucceed_WhenFileSizeIsZero()
    {
        // Arrange
        const string directory = "/downloads/reaparr/Movies/ZeroByteTest";
        var command = new EnsureDownloadDirectoryCommand(directory, 0);
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.Exists(directory).ShouldBeFalse();
        SetupDependencies(builder => builder.RegisterInstance(fileSystem.Directory).As<IDirectory>());

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        fileSystem.Directory.Exists(directory).ShouldBeTrue();
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenFileSizeIsNegative()
    {
        // Arrange
        var command = new EnsureDownloadDirectoryCommand("/downloads/reaparr/Movies/Test", -1);

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.ShouldContain(e => e.Message.Contains("File size cannot be negative"));
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(It.IsAny<string>()), Times.Never());
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
    }

    // -------------------------------------------------------------------------
    // Handler tests
    // -------------------------------------------------------------------------

    [Test]
    public async Task ShouldReturnFailedResult_WhenCreateDirectoryThrows()
    {
        // Arrange
        const string directory = "/downloads/reaparr/Movies/Test Movie (2024)";
        var command = new EnsureDownloadDirectoryCommand(directory, 1_000_000);

        SetupFileSystem(fs => fs.AddFile(directory, new MockFileData("keep")));
        var fileSystem = Mock.Container.Resolve<IFileSystem>();
        (await fileSystem.File.ReadAllTextAsync(directory, CancellationToken)).ShouldBe("keep");

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryStorageError>();
        error.Message.ShouldContain(directory);
        error
            .Reasons.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeAssignableTo<IOException>();
        fileSystem.Directory.Exists(directory).ShouldBeFalse();
        (await fileSystem.File.ReadAllTextAsync(directory, CancellationToken)).ShouldBe("keep");
    }

    [Test]
    [Arguments("too-long")]
    [Arguments("invalid")]
    [Arguments("unsupported")]
    public async Task ShouldRequirePathCorrectionWithoutCheckingSpace_WhenDirectoryCreationRejectsPath(string reason)
    {
        // Arrange
        var directory = Path.Combine(Path.GetTempPath(), new string('a', 256));
        SetAppBuildInfo(build => build.CurrentOS = new AppBuildInfo().CurrentOS);
        var create = Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory));
        if (reason == "too-long")
            create.Throws<PathTooLongException>();
        else if (reason == "invalid")
            create.Throws<ArgumentException>();
        else
            create.Throws<NotSupportedException>();

        // Act
        var result = await TestHandlerExecuteAsync(new EnsureDownloadDirectoryCommand(directory, 1));

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryInvalidPathError>();
        error.Message.ShouldContain(directory);
        error.Message.ShouldContain("resume");
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
        Mock.Mock<IDiskProvider>().Verify(x => x.GetWindowsDirectoryCapacity(It.IsAny<string>()), Times.Never());
    }

    [Test]
    [Arguments("C:relative")]
    [Arguments(@"\\server")]
    [Arguments("relative/downloads")]
    [Arguments("/downloads/bad\0path")]
    [Arguments(@"\\server\..\Movies")]
    [Arguments(@"C:\Media/Movies/Example", 0L)]
    [Arguments(@"C:\Media/Movies/Example", 1024L)]
    [Arguments(@"\\server\share/Movies/Example", 0L)]
    [Arguments(@"\\server\share/Movies/Example", 1024L)]
    public async Task ShouldRejectInvalidDirectoryWithoutRetrying(string directory, long fileSize = 0)
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Linux);
        var command = new EnsureDownloadDirectoryCommand(directory, fileSize);

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<DownloadDirectoryInvalidPathError>()
            .Message.ShouldContain(directory);
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(It.IsAny<string>()), Times.Never());
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
        Mock.Mock<IDiskProvider>().Verify(x => x.GetWindowsDirectoryCapacity(It.IsAny<string>()), Times.Never());
    }

    [Test]
    [Arguments(0L)]
    [Arguments(100L)]
    public async Task ShouldExplainHowToResume_WhenDirectoryAccessIsDenied(long size)
    {
        // Arrange
        const string directory = "/downloads/denied";
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Throws(new UnauthorizedAccessException());

        // Act
        var result = await TestHandlerExecuteAsync(new EnsureDownloadDirectoryCommand(directory, size));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryAccessDeniedError>();
        error.Message.ShouldContain(directory);
        error.Message.ShouldContain("resume");
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
        Mock.Mock<IDiskProvider>().Verify(x => x.GetWindowsDirectoryCapacity(It.IsAny<string>()), Times.Never());
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenDiskSpaceCheckFails()
    {
        // Arrange
        var directory = Path.Combine(Path.GetTempPath(), "downloads", "Movies");
        var command = new EnsureDownloadDirectoryCommand(directory, 1_000_000);
        var failure = new IOException("Volume unavailable");
        SetAppBuildInfo(build => build.CurrentOS = new AppBuildInfo().CurrentOS);
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Returns(new Mock<IDirectoryInfo>().Object);
        if (OperatingSystem.IsWindows())
            Mock.Mock<IDiskProvider>()
                .Setup(x => x.GetWindowsDirectoryCapacity(directory + @"\"))
                .Throws(failure)
                .Verifiable(Times.Once());
        else
            Mock.Mock<IPath>()
                .Setup(x => x.FileSystem.DriveInfo.New(directory).AvailableFreeSpace)
                .Throws(failure)
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryStorageError>();
        error.Message.ShouldContain(directory);
        error.Reasons.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        Mock.Mock<IDiskProvider>().Verify();
        Mock.Mock<IPath>().Verify();
    }

    [Test]
    public async Task ShouldRequireManualResume_WhenCapacityReadIsDeniedAfterDirectoryCreation()
    {
        // Arrange
        var directory = Path.Combine(Path.GetTempPath(), "downloads", "restricted");
        SetAppBuildInfo(build => build.CurrentOS = new AppBuildInfo().CurrentOS);
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Returns(new Mock<IDirectoryInfo>().Object);
        if (OperatingSystem.IsWindows())
            Mock.Mock<IDiskProvider>()
                .Setup(x => x.GetWindowsDirectoryCapacity(directory + @"\"))
                .Throws<UnauthorizedAccessException>()
                .Verifiable(Times.Once());
        else
            Mock.Mock<IPath>()
                .Setup(x => x.FileSystem.DriveInfo.New(directory).AvailableFreeSpace)
                .Throws<UnauthorizedAccessException>()
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new EnsureDownloadDirectoryCommand(directory, 1));

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryAccessDeniedError>();
        error.Message.ShouldContain(directory);
        error.Message.ShouldContain("resume");
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        Mock.Mock<IDiskProvider>().Verify();
        Mock.Mock<IPath>().Verify();
    }

    [Test]
    [Arguments(@"C:\Media\Movies", 99L)]
    [Arguments(@"C:\Media\Movies", 100L)]
    [Arguments(@"\\server\share\Downloads", 99L)]
    [Arguments(@"\\server\share\Downloads", 100L)]
    public async Task ShouldUseTheSelectedWindowsVolumeForAdmission(string directory, long available)
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Windows);
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Returns(new Mock<IDirectoryInfo>().Object);
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetWindowsDirectoryCapacity(directory + @"\")).Returns((available, 500L));

        // Act
        var result = await TestHandlerExecuteAsync(new EnsureDownloadDirectoryCommand(directory, 100));

        // Assert
        result.IsSuccess.ShouldBe(available == 100);
        if (available == 100)
            result.Errors.ShouldBeEmpty();
        else
            result
                .Errors.ShouldHaveSingleItem()
                .ShouldBeOfType<DownloadDirectoryStorageError>()
                .Reasons.ShouldHaveSingleItem()
                .Message.ShouldBe($"There is not enough space available in root directory {directory}");
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        disk.Verify(x => x.GetWindowsDirectoryCapacity(directory + @"\"), Times.Once());
        Mock.Mock<IPath>().VerifyGet(x => x.FileSystem, Times.Never());
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenAvailableSpaceIsLessThanFileSize()
    {
        // Arrange — configure the drive with less free space than the requested file size
        const string directory = "/downloads/reaparr/Movies/Test Movie (2024)";
        const long fileSize = ByteSize.BytesInMegaByte * 500; // 500 MB
        const long availableSpace = fileSize - 1;

        var command = new EnsureDownloadDirectoryCommand(directory, fileSize);

        SetupFileSystem(fs =>
        {
            fs.AddDrive(
                "/",
                new MockDriveData
                {
                    IsReady = true,
                    DriveType = DriveType.Fixed,
                    AvailableFreeSpace = availableSpace,
                }
            );
        });

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryStorageError>();
        error
            .Reasons.ShouldHaveSingleItem()
            .Message.ShouldBe($"There is not enough space available in root directory {directory}");
        error.Message.ShouldContain("not enough space");
        error.Message.ShouldContain(directory);
        Mock.Container.Resolve<IFileSystem>().Directory.Exists(directory).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnSuccessResult_WhenDirectoryIsCreatedAndSpaceIsSufficient()
    {
        // Arrange
        const string directory = "/downloads/reaparr/Movies/Test Movie (2024)";
        const long fileSize = ByteSize.BytesInMegaByte * 500; // 500 MB

        var command = new EnsureDownloadDirectoryCommand(directory, fileSize);

        SetupFileSystem(); // DefaultAvailableSpace is 1000 GB — well above 500 MB

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Container.Resolve<IFileSystem>().Directory.Exists(directory).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnSuccessResult_WhenAvailableSpaceExactlyEqualsFileSize()
    {
        // Arrange
        const string directory = "/downloads/reaparr/Movies/Test Movie (2024)";
        const long fileSize = ByteSize.BytesInMegaByte * 500; // 500 MB

        var command = new EnsureDownloadDirectoryCommand(directory, fileSize);

        SetupFileSystem(fs =>
        {
            fs.AddDrive(
                "/",
                new MockDriveData
                {
                    IsReady = true,
                    DriveType = DriveType.Fixed,
                    AvailableFreeSpace = fileSize, // exactly equal — should succeed
                }
            );
        });

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Container.Resolve<IFileSystem>().Directory.Exists(directory).ShouldBeTrue();
    }
}
