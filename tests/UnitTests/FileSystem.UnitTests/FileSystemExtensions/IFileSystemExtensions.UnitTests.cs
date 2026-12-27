using System.IO.Abstractions;
using Autofac;
using Reaparr.Environment;
using Reaparr.FileSystem.Contracts;

namespace Reaparr.FileSystem.UnitTests;

// ReSharper disable once InconsistentNaming
public class IFileSystemExtensionsUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldReturnCorrectAvailableSpace_WhenUsingTheRootPath()
    {
        // Arrange
        var path = "/";

        SetupFileSystem();

        // Act
        var sut = Mock.Container.Resolve<IPath>();
        var result = sut.GetAvailableSpaceByDirectory(
            path,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Mock<IDiskProvider>().Object
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(DefaultAvailableSpace);
    }

    [Test]
    public void ShouldReturnCorrectAvailableSpace_WhenUsingTheMoviesPath()
    {
        // Arrange
        var path = Mock.Create<IPathProvider>().DefaultMovieDestinationFolder;

        SetupFileSystem(system =>
        {
            system.AddDirectory(path);
        });

        // Act
        var sut = Mock.Container.Resolve<IPath>();
        var result = sut.GetAvailableSpaceByDirectory(
            path,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Mock<IDiskProvider>().Object
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(DefaultAvailableSpace);
    }

    [Test]
    public void ShouldReturnCorrectAvailableSpace_WhenUsingACustomFolder()
    {
        // Arrange
        var path = "/SomeCustomFolder";

        SetupFileSystem(system =>
        {
            system.AddDirectory(path);
        });

        // Act
        var sut = Mock.Container.Resolve<IPath>();
        var result = sut.GetAvailableSpaceByDirectory(
            path,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Mock<IDiskProvider>().Object
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(DefaultAvailableSpace);
    }

    [Test]
    public void ShouldReportZeroAvailableBytes_WhenDriveIsFull()
    {
        // Arrange
        DefaultAvailableSpace = 0;
        SetupFileSystem();
        var sut = Mock.Container.Resolve<IPath>();
        var path = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;

        // Act
        var result = sut.GetAvailableSpaceByDirectory(
            path,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Mock<IDiskProvider>().Object
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(0L);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ShouldPreserveCapacityFailure_WhenWindowsShareCannotBeRead(bool denied)
    {
        // Arrange
        SetAppBuildInfo(build => build.CurrentOS = OperatingSystemPlatform.Windows);
        var path = Mock.Mock<IPath>();
        var disk = Mock.Mock<IDiskProvider>();
        const string directory = @"//nas/share/Movies\Film (2024)/";
        const string normalized = @"\\nas\share\Movies\Film (2024)\";
        Exception failure = denied ? new UnauthorizedAccessException("Access denied") : new IOException("NAS offline");
        disk.Setup(x => x.GetWindowsDirectoryCapacity(normalized)).Throws(failure);

        // Act
        var result = path.Object.GetAvailableSpaceByDirectory(
            directory,
            Mock.Container.Resolve<IAppBuildInfo>(),
            disk.Object
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        disk.Verify(x => x.GetWindowsDirectoryCapacity(normalized), Times.Once());
        disk.VerifyNoOtherCalls();
        path.VerifyGet(x => x.FileSystem, Times.Never());
    }

    [Test]
    public void ShouldReturnFailedResult_WhenUsingAFolderThatDoesNotExist()
    {
        // Arrange
        var path = @"C:\FolderDoesNotExist";

        SetupFileSystem();

        // Act
        var sut = Mock.Container.Resolve<IPath>();
        var result = sut.GetAvailableSpaceByDirectory(
            path,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Mock<IDiskProvider>().Object
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>();
    }
}

// ReSharper disable once InconsistentNaming
public class IPathExtensionsCapacityPathUnitTests
{
    [Test]
    [Arguments(@"\\server\share\Movies", @"\\server\share\Movies\")]
    [Arguments(@"\\server\share", @"\\server\share\")]
    [Arguments(@"\\server\share\", @"\\server\share\")]
    [Arguments(@"\\server\share\Movies\Sub", @"\\server\share\Movies\Sub\")]
    [Arguments(@"\\server/share/Movies", @"\\server\share\Movies\")]
    [Arguments(@"\\s\share", @"\\s\share\")]
    [Arguments(@"C:\Movies", @"C:\Movies\")]
    [Arguments(@"C:\Movies\Sub", @"C:\Movies\Sub\")]
    [Arguments(@"C:\Movies\Sub\", @"C:\Movies\Sub\")]
    [Arguments(@"C:\", @"C:\")]
    [Arguments(@"C:/Movies", @"C:\Movies\")]
    [Arguments("//server/share/Movies", @"\\server\share\Movies\")]
    [Arguments(@"Z:\Movies", @"Z:\Movies\")]
    public void ShouldKeepTheFullDirectoryForWindowsCapacityQueries(string directory, string expectedPath)
    {
        IPathExtensions.GetWindowsCapacityPath(directory).ShouldBe(expectedPath);
    }

    [Test]
    [Arguments(@"\\")]
    [Arguments(@"\\\server\share")]
    [Arguments(@"\\server")]
    [Arguments(@"\\server\")]
    [Arguments(@"\\server\.")]
    [Arguments(@"\\server\..")]
    [Arguments(@"\\server\ ")]
    [Arguments(@"\\server\.\Movies")]
    [Arguments(@"\\server\..\Movies")]
    [Arguments(@"\\server\ \Movies")]
    [Arguments(@"1:\Movies")]
    [Arguments("C:")]
    [Arguments("C:relative")]
    [Arguments("C:\\bad\0path")]
    [Arguments("relative/path")]
    [Arguments("/downloads/Movies")]
    public void ShouldReturnNullCapacityPath_WhenPathHasNoValidRoot(string directory)
    {
        IPathExtensions.GetWindowsCapacityPath(directory).ShouldBeNull();
    }
}
