namespace Reaparr.Application.Contracts;

public static class FolderPathMapper
{
    #region ToDTO

    public static FolderPathDTO ToDTO(this FolderPath folderPath) => folderPath.ToDTO(folderPath.IsValid);

    public static FolderPathDTO ToDTO(
        this FolderPath folderPath,
        bool directoryExists,
        FolderPathHealth? health = null,
        string? healthReason = null
    ) =>
        new()
        {
            Id = folderPath.Id,
            FolderType = folderPath.FolderType,
            MediaType = folderPath.MediaType,
            DisplayName = folderPath.DisplayName,
            Directory = folderPath.DirectoryPath,
            IsValid = directoryExists,
            Health = health,
            HealthReason = healthReason,
            IsDefault = folderPath.Id <= 10,
            AvailableFreeSpace = folderPath.AvailableFreeSpace,
            TotalSize = folderPath.TotalSize,
        };

    public static List<FolderPathDTO> ToDTO(this List<FolderPath> folderPaths) => folderPaths.ConvertAll(ToDTO);

    #endregion

    #region ToModel

    public static FolderPath ToModel(this FolderPathDTO folderPaths) =>
        new()
        {
            Id = folderPaths.Id,
            FolderType = folderPaths.FolderType,
            MediaType = folderPaths.MediaType,
            DisplayName = folderPaths.DisplayName,
            DirectoryPath = folderPaths.Directory,
        };

    public static List<FolderPath> ToModel(this List<FolderPathDTO> folderPaths) =>
        folderPaths.Select(ToModel).ToList();

    #endregion
}
