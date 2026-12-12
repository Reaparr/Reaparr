namespace Reaparr.FileSystem.Contracts;

public static class DirectoryInfoMappers
{
    public static FileSystemModel ToModel(this DirectoryInfo source) =>
        new()
        {
            Name = source.Name,
            Path = GetDirectoryPath(source.FullName.GetActualCasing()),
            LastModified = source.LastWriteTimeUtc,
            Type = FileSystemEntityType.Folder,
            Extension = source.Extension,
            Size = 0, // Folder sizes are unknown because directory listings skip recursive scans.
            HasReadPermission = source.CanRead(),
            HasWritePermission = source.CanWrite(),
        };

    public static string GetDirectoryPath(string path)
    {
        if (path.Last() != Path.DirectorySeparatorChar)
            path += Path.DirectorySeparatorChar;

        return path;
    }
}
