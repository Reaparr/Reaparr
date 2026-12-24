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
    }

    [Test]
    public async Task ShouldCreateDirectoryAndSucceed_WhenFileSizeIsZero()
    {
        // Arrange
        const string directory = "/downloads/reaparr/Movies/ZeroByteTest";
        var command = new EnsureDownloadDirectoryCommand(directory, 0);
        SetupFileSystem(fs =>
        {
            fs.AddDrive(
                "/",
                new MockDriveData
                {
                    IsReady = true,
                    DriveType = DriveType.Fixed,
                    AvailableFreeSpace = 0,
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

        SetupFileSystem(fs => fs.AddFile(directory, new MockFileData([])));

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    [Arguments("C:relative")]
    [Arguments(@"\\server")]
    public async Task ShouldRejectInvalidDirectoryWithoutRetrying(string directory)
    {
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Throws(new ArgumentException("Invalid root", nameof(directory)));
        var result = await TestHandlerExecuteAsync(new EnsureDownloadDirectoryCommand(directory, 0));
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryInvalidPathError>();
    }

    [Test]
    public async Task ShouldExplainHowToResume_WhenDirectoryAccessIsDenied()
    {
        // Arrange
        const string directory = "/downloads/denied";
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Throws(new UnauthorizedAccessException());

        // Act
        var result = await TestHandlerExecuteAsync(new EnsureDownloadDirectoryCommand(directory, 100));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryAccessDeniedError>();
        error.Message.ShouldContain(directory);
        error.Message.ShouldContain("resume");
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenDiskSpaceCheckFails()
    {
        // Arrange — use a Windows-style path that MockFileSystem on Linux cannot resolve to a drive,
        // causing DriveInfo.New() to throw and GetAvailableSpaceByDirectory to return a failed Result.
        const string directory = @"C:\no-such-drive\Movies";
        var command = new EnsureDownloadDirectoryCommand(directory, 1_000_000);

        SetupFileSystem(fs =>
        {
            fs.AddDrive(
                @"D:\",
                new MockDriveData
                {
                    IsReady = true,
                    DriveType = DriveType.Fixed,
                    AvailableFreeSpace = DefaultAvailableSpace,
                }
            );
        });

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenAvailableSpaceIsLessThanFileSize()
    {
        // Arrange — configure the drive with less free space than the requested file size
        const string directory = "/downloads/reaparr/Movies/Test Movie (2024)";
        const long fileSize = ByteSize.BytesInMegaByte * 500; // 500 MB
        const long availableSpace = ByteSize.BytesInMegaByte * 100; // 100 MB — not enough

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
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadDirectoryStorageError>();
        result.Errors.ShouldContain(e => e.Message.Contains("not enough space") && e.Message.Contains(directory));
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
        Mock.Container.Resolve<IFileSystem>().Directory.Exists(directory).ShouldBeTrue();
    }
}
