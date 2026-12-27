namespace Reaparr.FileSystem.Contracts;

public interface IDiskProvider
{
    string GetParent(string path);

    Result<List<FileSystemModel>> GetFiles(string path);

    Result<List<FileSystemModel>> GetDirectories(string path);

    Result<List<DirectoryInfo>> GetDirectoryInfos(string path);

    (long AvailableFreeSpace, long TotalSize) GetWindowsDirectoryCapacity(string path);

    List<DriveInfo> GetAllMounts();

    string GetVolumeName(DriveInfo mountInfo);
}
