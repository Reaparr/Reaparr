namespace Reaparr.Application.Contracts;

public static class DownloadTaskGenericToDTOMapper
{
    #region ToDTO

    public static DownloadTaskDTO ToDTO(
        this DownloadTaskGeneric downloadTask,
        DownloadTaskOriginDTO origin,
        string downloadUrl = ""
    ) =>
        new()
        {
            Id = downloadTask.Id,
            RatingKey = downloadTask.RatingKey,
            Title = downloadTask.Title,
            FullTitle = downloadTask.FullTitle,
            MediaType = downloadTask.MediaType,
            DownloadTaskType = downloadTask.DownloadTaskType,
            Status = downloadTask.DownloadStatus,
            Origin = origin,
            AudioQuality = downloadTask.AudioQuality,
            Percentage = downloadTask.Percentage,
            DataReceived = downloadTask.DataReceived,
            DataTotal = downloadTask.DataTotal,
            CreatedAt = downloadTask.CreatedAt,
            FileName = downloadTask.FileName,
            TimeRemaining = downloadTask.TimeRemaining,
            DownloadDirectory = downloadTask.DownloadDirectory,
            DestinationDirectory = downloadTask.DestinationDirectory,
            FileLocationUrl = downloadTask.FileLocationUrl,
            DownloadSpeed = downloadTask.DownloadSpeed,
            FileTransferSpeed = downloadTask.FileTransferSpeed,
            DownloadUrl = downloadUrl,
            PlexServerId = downloadTask.PlexServerId,
            PlexLibraryId = downloadTask.PlexLibraryId,
            ParentId = downloadTask.ParentId,
            Children = downloadTask.Children.Select(x => x.ToDTO(origin, downloadUrl)).ToList(),
        };

    public static DownloadTaskLogDTO ToDTO(this DownloadTaskLogBase downloadTask) =>
        new()
        {
            Id = downloadTask.Id,
            CreatedAt = downloadTask.CreatedAt,
            Message = downloadTask.Message,
            LogLevel = downloadTask.LogLevel,
            Status = downloadTask.Status,
        };

    public static List<DownloadTaskLogDTO> ToDTO(this List<DownloadTaskLogBase> logs) =>
        logs.Select(x => x.ToDTO()).ToList();

    #endregion

    #region DownloadProgress

    public static List<ServerDownloadProgressDTO> ToServerDownloadProgressDTOList(this List<DownloadTaskGeneric> source)
    {
        var serverDownloads = new List<ServerDownloadProgressDTO>();
        foreach (var serverId in source.Select(x => x.PlexServerId).Distinct())
        {
            var downloadTasks = source.Where(x => x.PlexServerId == serverId).ToList();
            var downloads = downloadTasks.ToDownloadProgressDto();
            serverDownloads.Add(
                new ServerDownloadProgressDTO
                {
                    Id = serverId,
                    DownloadableTasksCount = downloadTasks
                        .Flatten(x => x.Children)
                        .ToList()
                        .FindAll(x => x.IsDownloadable)
                        .Count,
                    Downloads = downloads,
                }
            );
        }

        return serverDownloads;
    }

    public static List<DownloadProgressDTO> ToDownloadProgressDto(this ICollection<DownloadTaskGeneric>? downloadTasks)
    {
        var result = new List<DownloadProgressDTO>();
        if (downloadTasks is null || !downloadTasks.Any())
            return new List<DownloadProgressDTO>();

        foreach (var downloadTask in downloadTasks)
            result.Add(
                new DownloadProgressDTO
                {
                    Id = downloadTask.Id,
                    Title = downloadTask.Title,
                    MediaType = downloadTask.MediaType,
                    Status = downloadTask.DownloadStatus,
                    Percentage = downloadTask.Percentage,
                    DataReceived = downloadTask.DataReceived,
                    DataTotal = downloadTask.DataTotal,
                    TimeRemaining = downloadTask.TimeRemaining,
                    DownloadSpeed = downloadTask.Speed,
                    Children = downloadTask.Children.ToDownloadProgressDto(),
                    MediaId = null,
                    PlexLibraryId = null,
                }
            );

        return result;
    }

    #endregion
}
