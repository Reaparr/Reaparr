using System.IO.Abstractions;

namespace Reaparr.Application;

internal static class FolderPathCapacity
{
    public static FolderPathDTO ToDTO(FolderPath folderPath, IPath path)
    {
        var driveResult = Result.Try(() =>
        {
            var drivePath = OperatingSystem.IsWindows()
                ? Path.GetPathRoot(folderPath.DirectoryPath) ?? folderPath.DirectoryPath
                : folderPath.DirectoryPath;
            var drive = path.FileSystem.DriveInfo.New(drivePath);
            return (AvailableSpace: drive.AvailableFreeSpace, TotalSpace: drive.TotalSize);
        });

        if (driveResult.IsFailed)
        {
            driveResult.LogIfFailed();
            return folderPath.ToDTO(null, null);
        }

        return folderPath.ToDTO(driveResult.Value.AvailableSpace, driveResult.Value.TotalSpace);
    }
}
