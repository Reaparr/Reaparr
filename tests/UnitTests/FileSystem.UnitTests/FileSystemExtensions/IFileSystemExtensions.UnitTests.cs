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
        var result = sut.GetAvailableSpaceByDirectory(path);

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
        var result = sut.GetAvailableSpaceByDirectory(path);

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
        var result = sut.GetAvailableSpaceByDirectory(path);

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
        var result = sut.GetAvailableSpaceByDirectory(path);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(0L);
    }

    [Test]
    public void ShouldReturnFailedResult_WhenUsingAFolderThatDoesNotExist()
    {
        // Arrange
        var path = @"C:\FolderDoesNotExist";

        SetupFileSystem();

        // Act
        var sut = Mock.Container.Resolve<IPath>();
        var result = sut.GetAvailableSpaceByDirectory(path);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>();
    }
}

// ReSharper disable once InconsistentNaming
public class IPathExtensionsCapacityRootUnitTests
{
    [Test]
    [Arguments(@"\\server\share\Movies", @"\\server\share\")]
    [Arguments(@"\\server\share", @"\\server\share\")]
    [Arguments(@"\\server\share\", @"\\server\share\")]
    [Arguments(@"\\server\share\Movies\Sub", @"\\server\share\")]
    [Arguments(@"\\server/share/Movies", @"\\server\share\")]
    [Arguments(@"\\s\share", @"\\s\share\")]
    [Arguments(@"C:\Movies", @"C:\")]
    [Arguments(@"C:\Movies\Sub", @"C:\")]
    [Arguments(@"C:\", @"C:\")]
    [Arguments(@"C:/Movies", @"C:\")]
    [Arguments("//server/share/Movies", @"\\server\share\")]
    [Arguments(@"Z:\Movies", @"Z:\")]
    public void ShouldResolveCapacityRoot(string directory, string expectedRoot)
    {
        IPathExtensions.GetWindowsCapacityRoot(directory).ShouldBe(expectedRoot);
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
    [Arguments("relative/path")]
    [Arguments("/downloads/Movies")]
    public void ShouldReturnNullCapacityRoot_WhenPathHasNoValidRoot(string directory)
    {
        IPathExtensions.GetWindowsCapacityRoot(directory).ShouldBeNull();
    }
}
