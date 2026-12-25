using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class GetFolderPathDirectoryEndpointUnitTests
    : BaseEndpointUnitTest<GetFolderPathDirectoryEndpoint, GetFolderPathDirectoryRequest, FileSystemDTO>
{
    [Test]
    public async Task ShouldReturnRequestedDirectoryWithoutProbingMounts_WhenPathExists()
    {
        // Arrange
        // Current-directory mapping uses native DirectoryInfo, so isolate that boundary in a real temporary directory.
        var directory = Directory.CreateTempSubdirectory(nameof(GetFolderPathDirectoryEndpointUnitTests));
        var path = directory.FullName;
        var childPath = Path.Combine(path, "child") + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(childPath);
        var modified = Directory.GetLastWriteTimeUtc(path);
        var childModified = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var parent = Directory.GetParent(path)!.FullName;
        SetupFileSystem(system => system.AddDirectory(path));
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([]).Verifiable(Times.Never());
        disk.Setup(x => x.GetVolumeName(It.IsAny<DriveInfo>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetParent(path)).Returns(parent).Verifiable(Times.Once());
        disk.Setup(x => x.GetDirectories(path))
            .Returns(
                Result.Ok(
                    new List<FileSystemModel>
                    {
                        new()
                        {
                            Type = FileSystemEntityType.Folder,
                            Name = "child",
                            Path = childPath,
                            LastModified = childModified,
                            Extension = "",
                            Size = 0,
                            HasReadPermission = true,
                            HasWritePermission = false,
                        },
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderDirectoryListed(
                    path,
                    It.Is<Result<FileSystemResult>>(result =>
                        result.IsSuccess
                        && result.Errors.Count == 0
                        && result.Value.Parent == parent
                        && result.Value.Current != null
                        && result.Value.Directories.Count == 1
                        && result.Value.Files.Count == 0
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new GetFolderPathDirectoryRequest(path), RegisterDirectoryServices);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<FileSystemDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        value.Parent.ShouldBe(parent);
        value.Files.ShouldBeEmpty();
        var current = value.Current.ShouldNotBeNull();
        (
            current.Type,
            current.Name,
            current.Path,
            current.LastModified,
            current.Extension,
            current.Size,
            current.HasReadPermission,
            current.HasWritePermission
        ).ShouldBe(
            (
                FileSystemEntityType.Folder,
                directory.Name,
                path + Path.DirectorySeparatorChar,
                (DateTime?)modified,
                "",
                0L,
                true,
                true
            )
        );
        value
            .Directories.Select(x =>
                (x.Type, x.Name, x.Path, x.LastModified, x.Extension, x.Size, x.HasReadPermission, x.HasWritePermission)
            )
            .ShouldBe([
                (FileSystemEntityType.Folder, "child", childPath, (DateTime?)childModified, "", 0L, true, false),
            ]);
        disk.Verify();

        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("missing")]
    [Arguments("file.txt")]
    public async Task ShouldReturnRootListingOnce_WhenPathIsNotADirectory(string path)
    {
        // Arrange
        SetupFileSystem(system => system.AddFile("file.txt", new MockFileData("content")));
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([]).Verifiable(Times.Once());
        disk.Setup(x => x.GetVolumeName(It.IsAny<DriveInfo>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetDirectories(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetParent(It.IsAny<string>())).Verifiable(Times.Never());

        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderDirectoryListed(
                    path,
                    It.Is<Result<FileSystemResult>>(result =>
                        result.IsSuccess
                        && result.Errors.Count == 0
                        && result.Value.Parent == ""
                        && result.Value.Current == null
                        && result.Value.Directories.Count == 0
                        && result.Value.Files.Count == 0
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new GetFolderPathDirectoryRequest(path), RegisterDirectoryServices);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<FileSystemDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        value.Parent.ShouldBe("");
        value.Current.ShouldBeNull();
        value.Directories.ShouldBeEmpty();
        value.Files.ShouldBeEmpty();
        disk.Verify();

        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPropagateDirectoryFailureWithoutProbingMounts_WhenListingFails(bool throws)
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        SetupFileSystem(system => system.AddDirectory(path));
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([]).Verifiable(Times.Never());
        disk.Setup(x => x.GetVolumeName(It.IsAny<DriveInfo>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetParent(It.IsAny<string>())).Verifiable(Times.Never());
        var listingException = new IOException("listing-unavailable");
        var providerError = new Error("listing-unavailable");
        if (throws)
            disk.Setup(x => x.GetDirectories(path)).Throws(listingException).Verifiable(Times.Once());
        else
            disk.Setup(x => x.GetDirectories(path))
                .Returns(Result.Fail<List<FileSystemModel>>(providerError))
                .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderDirectoryListed(
                    path,
                    It.Is<Result<FileSystemResult>>(result =>
                        result.IsFailed
                        && result.Errors.Count == 1
                        && (
                            throws
                                ? result.Errors[0] is ExceptionalError
                                    && ReferenceEquals(((ExceptionalError)result.Errors[0]).Exception, listingException)
                                : ReferenceEquals(result.Errors[0], providerError)
                        )
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new GetFolderPathDirectoryRequest(path), RegisterDirectoryServices);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<FileSystemDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (result.IsSuccess, result.StatusCode).ShouldBe((false, StatusCodes.Status500InternalServerError));
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("listing-unavailable");
        result.Value.ShouldBeNull();
        disk.Verify();

        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldKeepUnavailableMountWithoutClaimingPermissions_WhenVolumeLookupFails(bool stale)
    {
        // Arrange
        var drive = new DriveInfo(Path.GetPathRoot(Directory.GetCurrentDirectory())!);
        Exception failure = stale ? new IOException("Stale file handle") : new UnauthorizedAccessException();
        SetupFileSystem();
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([drive]).Verifiable(Times.Once());
        disk.Setup(x => x.GetVolumeName(drive)).Throws(failure).Verifiable(Times.Once());
        disk.Setup(x => x.GetDirectories(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetParent(It.IsAny<string>())).Verifiable(Times.Never());

        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderDirectoryListed(
                    "",
                    It.Is<Result<FileSystemResult>>(result =>
                        result.IsSuccess
                        && result.Errors.Count == 0
                        && result.Value.Parent == ""
                        && result.Value.Current == null
                        && result.Value.Directories.Count == 1
                        && result.Value.Files.Count == 0
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new GetFolderPathDirectoryRequest(), RegisterDirectoryServices);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<FileSystemDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        value.Parent.ShouldBe("");
        value.Current.ShouldBeNull();
        value.Files.ShouldBeEmpty();
        var mount = value.Directories.Single();
        (
            mount.Type,
            mount.Name,
            mount.Path,
            mount.Extension,
            mount.Size,
            mount.LastModified,
            mount.HasReadPermission,
            mount.HasWritePermission
        ).ShouldBe((FileSystemEntityType.Drive, drive.Name, drive.Name, "", 0L, (DateTime?)null, false, false));
        disk.Verify();

        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldDegradeEachMountIndependently_WhenListingMixesStaleAndDeniedDrives()
    {
        // Arrange
        var staleDrive = new DriveInfo(OperatingSystem.IsWindows() ? @"X:\" : "/mnt/stale");
        var deniedDrive = new DriveInfo(OperatingSystem.IsWindows() ? @"Y:\" : "/mnt/denied");
        staleDrive.Name.ShouldNotBe(deniedDrive.Name);
        SetupFileSystem();
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([staleDrive, deniedDrive]).Verifiable(Times.Once());
        disk.Setup(x => x.GetVolumeName(staleDrive))
            .Throws(new IOException("Stale file handle"))
            .Verifiable(Times.Once());
        disk.Setup(x => x.GetVolumeName(deniedDrive))
            .Throws(new UnauthorizedAccessException())
            .Verifiable(Times.Once());
        disk.Setup(x => x.GetDirectories(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetParent(It.IsAny<string>())).Verifiable(Times.Never());

        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderDirectoryListed(
                    "",
                    It.Is<Result<FileSystemResult>>(result =>
                        result.IsSuccess
                        && result.Errors.Count == 0
                        && result.Value.Parent == ""
                        && result.Value.Current == null
                        && result.Value.Directories.Count == 2
                        && result.Value.Files.Count == 0
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new GetFolderPathDirectoryRequest(), RegisterDirectoryServices);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<FileSystemDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        value.Parent.ShouldBe("");
        value.Current.ShouldBeNull();
        value.Files.ShouldBeEmpty();
        value
            .Directories.Select(x =>
                (x.Type, x.Name, x.Path, x.Extension, x.Size, x.LastModified, x.HasReadPermission, x.HasWritePermission)
            )
            .ShouldBe([
                (FileSystemEntityType.Drive, staleDrive.Name, staleDrive.Name, "", 0L, null, false, false),
                (FileSystemEntityType.Drive, deniedDrive.Name, deniedDrive.Name, "", 0L, null, false, false),
            ]);
        disk.Verify();

        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldPropagateParentFailure_WhenGetParentThrows()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        SetupFileSystem(system => system.AddDirectory(path));
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([]).Verifiable(Times.Never());
        disk.Setup(x => x.GetVolumeName(It.IsAny<DriveInfo>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetDirectories(path))
            .Returns(Result.Ok(new List<FileSystemModel>()))
            .Verifiable(Times.Once());
        disk.Setup(x => x.GetParent(path)).Throws(new IOException("parent-unavailable")).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderDirectoryListed(
                    path,
                    It.Is<Result<FileSystemResult>>(result => result.IsFailed && result.Errors.Count == 1)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new GetFolderPathDirectoryRequest(path), RegisterDirectoryServices);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<FileSystemDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((false, 1));
        result.Value.ShouldBeNull();
        disk.Verify();

        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldRejectNullPathBeforeDirectoryLookup_WhenValidationFails()
    {
        // Arrange
        SetupFileSystem();
        var disk = Mock.Mock<IDiskProvider>();
        disk.Setup(x => x.GetAllMounts()).Returns([]).Verifiable(Times.Never());
        disk.Setup(x => x.GetDirectories(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetFiles(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetParent(It.IsAny<string>())).Verifiable(Times.Never());
        disk.Setup(x => x.GetVolumeName(It.IsAny<DriveInfo>())).Verifiable(Times.Never());

        // Act
        var outcome = await TestEndpointHandleAsync(
            new GetFolderPathDirectoryRequest(null!),
            RegisterDirectoryServices
        );

        // Assert
        outcome.HasValidator.ShouldBeTrue();
        outcome.IsValid.ShouldBeFalse();
        outcome.ValidationErrors.Select(x => x.PropertyName).ShouldBe([nameof(GetFolderPathDirectoryRequest.Path)]);
        outcome.Endpoint.HttpContext.Response.Body.Length.ShouldBe(0);
        disk.Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.FolderDirectoryListed(It.IsAny<string>(), It.IsAny<Result<FileSystemResult>>()),
                Times.Never()
            );
    }

    private void RegisterDirectoryServices(IServiceCollection services)
    {
        var fileSystem = Mock.Container.Resolve<IFileSystem>();
        services.AddSingleton(fileSystem.Directory);
        services.AddSingleton(Mock.Mock<IDiskProvider>().Object);
    }
}
