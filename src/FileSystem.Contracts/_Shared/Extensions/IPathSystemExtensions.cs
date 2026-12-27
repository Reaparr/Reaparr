using System.IO.Abstractions;
using Reaparr.Environment;

namespace Reaparr.FileSystem.Contracts;

// ReSharper disable once InconsistentNaming
public static class IPathExtensions
{
    public static string? GetWindowsCapacityPath(string directory)
    {
        if (FilePathExtensions.GetWindowsRootLength(directory) == 0 || directory.Contains('\0'))
            return null;

        // A volume may be mounted below the drive root. UNC paths also require a trailing separator.
        var path = directory.Replace('/', '\\');
        return path.EndsWith('\\') ? path : path + @"\";
    }

    public static Result<long> GetAvailableSpaceByDirectory(
        this IPath path,
        string directory,
        IAppBuildInfo appBuildInfo,
        IDiskProvider diskProvider
    )
    {
        if (!appBuildInfo.IsWindows)
            return Result.Try(() => path.FileSystem.DriveInfo.New(directory).AvailableFreeSpace).LogIfFailed();

        var capacityPath = GetWindowsCapacityPath(directory);
        if (capacityPath is null)
            return Result.Fail<long>(new InvalidCapacityPathError(directory)).LogError();

        return Result
            .Try(() => diskProvider.GetWindowsDirectoryCapacity(capacityPath).AvailableFreeSpace)
            .LogIfFailed();
    }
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
