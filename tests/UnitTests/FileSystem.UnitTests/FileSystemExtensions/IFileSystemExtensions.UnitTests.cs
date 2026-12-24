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
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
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
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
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
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(DefaultAvailableSpace);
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
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
    }

}

// ReSharper disable once InconsistentNaming
public class IPathExtensionsCapacityRootUnitTests
{
    [Test]
    [Arguments(@"\\server\share\Movies", @"\\server\share\")]
    [Arguments(@"\\server\share", @"\\server\share\")]
    [Arguments(@"\\server\share\Movies\Sub", @"\\server\share\")]
    [Arguments(@"C:\Movies", @"C:\")]
    [Arguments(@"C:\Movies\Sub", @"C:\")]
    [Arguments("//server/share/Movies", @"\\server\share\")]
    [Arguments(@"Z:\Movies", @"Z:\")]
    public void ShouldResolveCapacityRoot(string directory, string expectedRoot)
    {
        IPathExtensions.GetWindowsCapacityRoot(directory).ShouldBe(expectedRoot);
    }

    [Test]
    [Arguments(@"\\")]
    [Arguments(@"\\server")]
    [Arguments(@"\\server\")]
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
