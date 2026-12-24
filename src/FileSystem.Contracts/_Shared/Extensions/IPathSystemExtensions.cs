using System.ComponentModel;
using System.IO.Abstractions;
using System.Runtime.InteropServices;

namespace Reaparr.FileSystem.Contracts;

// ReSharper disable once InconsistentNaming
public static class IPathExtensions
{
    public static string? GetWindowsCapacityRoot(string directory)
    {
        var length = FilePathExtensions.GetWindowsRootLength(directory);
        return length == 0 ? null : directory[..length].Replace('/', '\\') + @"\";
    }

    public static Result<long> GetAvailableSpaceByDirectory(this IPath path, string directory)
    {
        var root = OperatingSystem.IsWindows() ? GetWindowsCapacityRoot(directory) : directory;
        if (root is null)
            return Result.Fail<long>(new InvalidCapacityPathError(directory)).LogError();

        return Result
            .Try(() =>
                OperatingSystem.IsWindows() && root.StartsWith(@"\\", StringComparison.Ordinal)
                    ? GetNetworkCapacity(directory).AvailableFreeSpace
                    : path.FileSystem.DriveInfo.New(root).AvailableFreeSpace
            )
            .LogIfFailed();
    }

    public static (long AvailableFreeSpace, long TotalSize) GetNetworkCapacity(string directory)
    {
        // Use the accessible subdirectory, not the share root, which may deny listing.
        var path = directory.Replace('/', '\\');
        if (!path.EndsWith('\\'))
            path += @"\";
        if (!GetDiskFreeSpaceEx(path, out var available, out var total, out _))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            if (error.NativeErrorCode == 5)
                throw new UnauthorizedAccessException(error.Message, error);
            throw new IOException(error.Message, error);
        }

        return ((long)available, (long)total);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(
        string lpDirectoryName,
        out ulong lpFreeBytesAvailableToCaller,
        out ulong lpTotalNumberOfBytes,
        out ulong lpTotalNumberOfFreeBytes
    );
}

/// <summary>
/// The directory cannot be mapped to a valid drive/volume root, so its free space can never be
/// determined. This is a permanent configuration error that automatic retries cannot fix.
/// </summary>
public sealed class InvalidCapacityPathError : Error
{
    public InvalidCapacityPathError(string directory)
        : base($"The path '{directory}' does not resolve to a valid drive root.") { }
}
