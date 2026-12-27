using System.Security.AccessControl;
using System.Security.Principal;
using Reaparr.FileSystem;
using Reaparr.FileSystem.Contracts;

namespace Reaparr.IntegrationTests;

public class DiskProviderIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldRecognizeReadableEmptyAndPopulatedDirectories()
    {
        using var container = await CreateContainer(new Seed(44831));
        var directory = Directory.CreateDirectory(Path.Combine(container.TestFileSystemRootPath, "read-probe"));
        directory.CanRead().ShouldBeTrue();
        await File.WriteAllTextAsync(Path.Combine(directory.FullName, "item"), "data", CancellationToken);
        directory.CanRead().ShouldBeTrue();
        new DriveInfo(directory.Root.FullName).CanRead().ShouldBeTrue();
        new DirectoryInfo(Path.Combine(directory.FullName, "missing")).CanRead().ShouldBeFalse();
    }

    [Test]
    public async Task ShouldReportUnreadableDirectory_WhenEnumerationIsDenied()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("Requires Unix directory permissions");
            return;
        }

        using var container = await CreateContainer(new Seed(44832));
        var directory = Directory.CreateDirectory(Path.Combine(container.TestFileSystemRootPath, "denied"));
        var previous = File.GetUnixFileMode(directory.FullName);
        try
        {
            File.SetUnixFileMode(directory.FullName, UnixFileMode.None);
            try
            {
                Directory.GetFileSystemEntries(directory.FullName);
                Skip.Test("This process can bypass directory permissions");
            }
            catch (UnauthorizedAccessException)
            {
                directory.CanRead().ShouldBeFalse();
            }
        }
        finally
        {
            File.SetUnixFileMode(directory.FullName, previous);
        }
    }

    [Test]
    public async Task ShouldListAccessibleDirectory_WhenAncestorEnumerationIsDenied()
    {
        // Arrange
        using var container = await CreateContainer(new Seed(44834));
        using var client = container.GetApiClient();
        await client.SignIn();
        var parent = Directory.CreateDirectory(Path.Combine(container.TestFileSystemRootPath, "private-parent"));
        var readable = parent.CreateSubdirectory("Shared Movies");
        var child = readable.CreateSubdirectory("Visible");
        var file = Path.Combine(readable.FullName, "notes.txt");
        await File.WriteAllTextAsync(file, "preserve", CancellationToken);
        DirectorySecurity? permissions = null;
        FileSystemAccessRule? denyListing = null;
        UnixFileMode mode = default;
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            permissions = parent.GetAccessControl(AccessControlSections.Access);
            denyListing = new FileSystemAccessRule(
                identity.User!,
                FileSystemRights.ListDirectory,
                AccessControlType.Deny
            );
            permissions.AddAccessRule(denyListing);
            parent.SetAccessControl(permissions);
        }
        else
        {
            mode = File.GetUnixFileMode(parent.FullName);
            File.SetUnixFileMode(parent.FullName, UnixFileMode.UserExecute);
        }

        try
        {
            if (!OperatingSystem.IsWindows() && parent.CanRead())
            {
                Skip.Test("This process can bypass directory permissions");
                return;
            }
            Should.Throw<UnauthorizedAccessException>(() => parent.GetDirectories());
            Directory.GetDirectories(readable.FullName).ShouldBe([child.FullName]);

            // Act
            var response = await client.GETAsync<
                GetFolderPathDirectoryEndpoint,
                GetFolderPathDirectoryRequest,
                ResultDTO<FileSystemDTO>
            >(new GetFolderPathDirectoryRequest(readable.FullName));

            // Assert
            response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.Result.IsSuccess.ShouldBeTrue();
            response.Result.Errors.ShouldBeEmpty();
            var listing = response.Result.Value.ShouldNotBeNull();
            listing.Parent.ShouldBe(parent.FullName + Path.DirectorySeparatorChar);
            var current = listing.Current.ShouldNotBeNull();
            (current.Name, current.Path, current.HasReadPermission, current.HasWritePermission).ShouldBe(
                (readable.Name, readable.FullName + Path.DirectorySeparatorChar, true, true)
            );
            var visible = listing.Directories.ShouldHaveSingleItem();
            (visible.Name, visible.Path, visible.HasReadPermission, visible.HasWritePermission).ShouldBe(
                (child.Name, child.FullName + Path.DirectorySeparatorChar, true, true)
            );
            listing.Files.ShouldBeEmpty();
            (await File.ReadAllTextAsync(file, CancellationToken)).ShouldBe("preserve");
        }
        finally
        {
            if (OperatingSystem.IsWindows())
            {
                permissions!.RemoveAccessRuleSpecific(denyListing!);
                parent.SetAccessControl(permissions);
            }
            else
                File.SetUnixFileMode(parent.FullName, mode);
        }
    }

    [Test]
    public async Task ShouldListOnlyVisibleChildren_WhenBrowsingAnEncodedDirectoryPath()
    {
        // Arrange
        using var container = await CreateContainer(new Seed(44833));
        using var client = container.GetApiClient();
        await client.SignIn();
        var root = Directory.CreateDirectory(Path.Combine(container.TestFileSystemRootPath, "Movies + TV & 音楽"));
        var child = root.CreateSubdirectory("Season 1");
        var hidden = root.CreateSubdirectory("@eaDir");
        var file = Path.Combine(root.FullName, "notes.txt");
        await File.WriteAllTextAsync(file, "keep", CancellationToken);
        var stamp = new DateTime(2023, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(hidden.FullName, stamp);
        Directory.SetLastWriteTimeUtc(child.FullName, stamp);
        Directory.SetLastWriteTimeUtc(root.FullName, stamp);
        Directory.GetLastWriteTimeUtc(hidden.FullName).ShouldBe(stamp);

        // Act
        var response = await client.GETAsync<
            GetFolderPathDirectoryEndpoint,
            GetFolderPathDirectoryRequest,
            ResultDTO<FileSystemDTO>
        >(new GetFolderPathDirectoryRequest(root.FullName));

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.Count.ShouldBe(0);
        var listing = response.Result.Value.ShouldNotBeNull();
        listing.Parent.ShouldBe(root.Parent!.FullName + Path.DirectorySeparatorChar);
        listing.Files.ShouldBeEmpty();
        var current = listing.Current.ShouldNotBeNull();
        current.ShouldBe(
            new FileSystemModelDTO
            {
                Name = root.Name,
                Path = root.FullName + Path.DirectorySeparatorChar,
                Type = FileSystemEntityType.Folder,
                Extension = string.Empty,
                LastModified = stamp,
                Size = 0,
                HasReadPermission = true,
                HasWritePermission = true,
            }
        );
        listing.Directories.ShouldBe([
            current with
            {
                Name = child.Name,
                Path = child.FullName + Path.DirectorySeparatorChar,
            },
        ]);
        Directory.GetLastWriteTimeUtc(hidden.FullName).ShouldBe(stamp);
        Directory
            .GetFileSystemEntries(root.FullName)
            .Order(StringComparer.Ordinal)
            .ShouldBe(new[] { child.FullName, hidden.FullName, file }.Order(StringComparer.Ordinal));
        Directory.GetFileSystemEntries(child.FullName).ShouldBeEmpty();
        (await File.ReadAllTextAsync(file, CancellationToken)).ShouldBe("keep");
    }

    [Test]
    public async Task ShouldLeaveExcludedDirectoriesUntouched_WhenListingVisibleDirectories()
    {
        // Arrange
        using var container = await CreateContainer(new Seed(44830));
        var rootPath = Path.Combine(container.TestFileSystemRootPath, "directory-listing");
        Directory.CreateDirectory(rootPath);
        var excludedPath = Directory.CreateDirectory(Path.Combine(rootPath, "CaChE")).FullName;
        var zebraPath = Directory.CreateDirectory(Path.Combine(rootPath, "Zebra")).FullName;
        var cacheMediaPath = Directory.CreateDirectory(Path.Combine(rootPath, "CacheMedia")).FullName;
        var retainedFile = Path.Combine(excludedPath, "keep.txt");
        await File.WriteAllTextAsync(retainedFile, "preserved", CancellationToken);
        var modifiedUtc = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(excludedPath, modifiedUtc);
        Directory.SetLastWriteTimeUtc(zebraPath, modifiedUtc);
        Directory.SetLastWriteTimeUtc(cacheMediaPath, modifiedUtc);
        Directory.GetLastWriteTimeUtc(excludedPath).ShouldBe(modifiedUtc);
        var provider = new DiskProvider();

        // Act
        var result = provider.GetDirectories(rootPath);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe([
            new FileSystemModel
            {
                Name = "CacheMedia",
                Path = cacheMediaPath + Path.DirectorySeparatorChar,
                Type = FileSystemEntityType.Folder,
                Extension = string.Empty,
                Size = 0,
                LastModified = modifiedUtc,
                HasReadPermission = true,
                HasWritePermission = true,
            },
            new FileSystemModel
            {
                Name = "Zebra",
                Path = zebraPath + Path.DirectorySeparatorChar,
                Type = FileSystemEntityType.Folder,
                Extension = string.Empty,
                Size = 0,
                LastModified = modifiedUtc,
                HasReadPermission = true,
                HasWritePermission = true,
            },
        ]);
        Directory.GetLastWriteTimeUtc(excludedPath).ShouldBe(modifiedUtc);
        Directory.GetFileSystemEntries(excludedPath).ShouldBe([retainedFile]);
        (await File.ReadAllTextAsync(retainedFile, CancellationToken)).ShouldBe("preserved");
        Directory
            .GetDirectories(rootPath)
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ShouldBe(["CaChE", "CacheMedia", "Zebra"]);
    }
}
