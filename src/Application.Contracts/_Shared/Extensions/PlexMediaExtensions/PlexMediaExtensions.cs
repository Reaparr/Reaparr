namespace Reaparr.Application.Contracts;

public static partial class PlexMediaExtensions
{
    private static DownloadDestinationSource GetDestinationSource(CreateDownloadTasksRequest request) =>
        !string.IsNullOrWhiteSpace(request.CustomDestinationFolderPath) ? DownloadDestinationSource.Custom
        : request.DestinationFolderPathId is > 0 ? DownloadDestinationSource.SavedFolder
        : DownloadDestinationSource.Library;

    public static DownloadTaskMovie MapToDownloadTask(
        this PlexMovie plexMovie,
        IntegrationIdentity? integrationIdentity
    ) =>
        new()
        {
            Id = default,
            PlexApiRatingKey = plexMovie.PlexApiRatingKey,
            DataTotal = 0,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            PlexServer = null,
            PlexServerId = plexMovie.PlexServerId,
            PlexLibrary = null,
            PlexLibraryId = plexMovie.PlexLibraryId,
            Title = plexMovie.Title,
            Year = plexMovie.Year,
            FullTitle = plexMovie.FullTitle,
            DataReceived = 0,
            DownloadSpeed = 0,
            FileDataTransferred = 0,
            FileTransferSpeed = 0,
            Children = [],
            SonarrIntegrationId = integrationIdentity?.Type == IntegrationType.Sonarr ? integrationIdentity.Id : null,
            RadarrIntegrationId = integrationIdentity?.Type == IntegrationType.Radarr ? integrationIdentity.Id : null,
        };

    public static DownloadTaskTvShow MapToDownloadTask(
        this PlexTvShow plexTvShow,
        IntegrationIdentity? integrationIdentity
    ) =>
        new()
        {
            Id = default,
            PlexApiRatingKey = plexTvShow.PlexApiRatingKey,
            DataTotal = 0,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            PlexServer = null,
            PlexServerId = plexTvShow.PlexServerId,
            PlexLibrary = null,
            PlexLibraryId = plexTvShow.PlexLibraryId,
            Title = plexTvShow.Title,
            Year = plexTvShow.Year,
            FullTitle = plexTvShow.FullTitle,
            DataReceived = 0,
            DownloadSpeed = 0,
            Children = [],
            FileTransferSpeed = 0,
            FileDataTransferred = 0,
            SonarrIntegrationId = integrationIdentity?.Type == IntegrationType.Sonarr ? integrationIdentity.Id : null,
            RadarrIntegrationId = integrationIdentity?.Type == IntegrationType.Radarr ? integrationIdentity.Id : null,
        };

    public static DownloadTaskTvShowSeason MapToDownloadTask(
        this PlexTvShowSeason plexTvShowSeason,
        IntegrationIdentity? integrationIdentity
    ) =>
        new()
        {
            Id = default,
            PlexApiRatingKey = plexTvShowSeason.PlexApiRatingKey,
            DataTotal = 0,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            PlexServer = null,
            PlexServerId = plexTvShowSeason.PlexServerId,
            PlexLibrary = null,
            PlexLibraryId = plexTvShowSeason.PlexLibraryId,
            Title = plexTvShowSeason.Title,
            Year = plexTvShowSeason.Year,
            FullTitle = plexTvShowSeason.FullTitle,
            DataReceived = 0,
            DownloadSpeed = 0,
            Children = [],
            ParentId = default,
            Parent = null,
            FileTransferSpeed = 0,
            FileDataTransferred = 0,
            SonarrIntegrationId = integrationIdentity?.Type == IntegrationType.Sonarr ? integrationIdentity.Id : null,
            RadarrIntegrationId = integrationIdentity?.Type == IntegrationType.Radarr ? integrationIdentity.Id : null,
        };

    public static DownloadTaskTvShowEpisode MapToDownloadTask(
        this PlexTvShowEpisode plexTvShowEpisode,
        IntegrationIdentity? integrationIdentity
    ) =>
        new()
        {
            Id = default,
            PlexApiRatingKey = plexTvShowEpisode.PlexApiRatingKey,
            DataTotal = 0,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            PlexServer = null,
            PlexServerId = plexTvShowEpisode.PlexServerId,
            PlexLibrary = null,
            PlexLibraryId = plexTvShowEpisode.PlexLibraryId,
            Title = plexTvShowEpisode.Title,
            Year = plexTvShowEpisode.Year,
            FullTitle = plexTvShowEpisode.FullTitle,
            DataReceived = 0,
            DownloadSpeed = 0,
            Children = [],
            ParentId = default,
            Parent = null,
            FileTransferSpeed = 0,
            FileDataTransferred = 0,
            SonarrIntegrationId = integrationIdentity?.Type == IntegrationType.Sonarr ? integrationIdentity.Id : null,
            RadarrIntegrationId = integrationIdentity?.Type == IntegrationType.Radarr ? integrationIdentity.Id : null,
        };

    public static DownloadTaskMovieFile MapToDownloadTask(
        this PlexMovieMediaData plexMediaData,
        DownloadTaskMovie parent,
        string fileName,
        CreateDownloadTasksRequest request,
        string downloadRootPath,
        bool keepCompletedInDownloadFolder
    ) =>
        new()
        {
            Id = Guid.Empty,
            PlexApiRatingKey = plexMediaData.PlexApiRatingKey,
            PlexApiMediaId = plexMediaData.PlexApiMediaId,
            PlexApiPartId = plexMediaData.PlexApiPartId,
            HashId = null,
            DataTotal = plexMediaData.Size,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            PlexServer = null,
            PlexServerId = parent.PlexServerId,
            PlexLibrary = null,
            PlexLibraryId = parent.PlexLibraryId,
            DataReceived = 0,
            DownloadSpeed = 0,
            FileTransferSpeed = 0,
            FileDataTransferred = 0,
            TimeRemaining = 0,
            FileName = fileName,
            FileLocationUrl = plexMediaData.Key,
            VideoQuality = plexMediaData.VideoQuality,
            DirectoryMeta = new DownloadTaskDirectory
            {
                DownloadRootPath = downloadRootPath,
                DestinationRootPath = request.CustomDestinationFolderPath,
                DestinationSource = GetDestinationSource(request),
                RequiresIntegrationFolder = request.Integration is not null,
                MovieFolder = parent.Title.SanitizeFolderName(),
                TvShowFolder = string.Empty,
                SeasonFolder = string.Empty,
                MusicArtistFolder = string.Empty,
                MusicAlbumFolder = string.Empty,
                PhotoFolder = string.Empty,
                OtherVideoFolder = string.Empty,
                KeepCompletedInDownloadFolder = keepCompletedInDownloadFolder,
            },
            Parent = parent,
            ParentId = parent.Id,
            DestinationFolderPathId = request.DestinationFolderPathId,
            FullTitle = $"{parent.FullTitle}/{fileName}",
            Title = fileName,
            DirectDownloadSnapshot = null,
            DownloadClientType = PlexDownloadClientType.Direct,
            SonarrIntegrationId = request.Integration?.Type == IntegrationType.Sonarr ? request.Integration.Id : null,
            RadarrIntegrationId = request.Integration?.Type == IntegrationType.Radarr ? request.Integration.Id : null,
        };

    public static DownloadTaskTvShowEpisodeFile MapToDownloadTask(
        this PlexTvShowEpisodeMediaData plexMediaData,
        PlexTvShowEpisode plexTvShowEpisode,
        string fileName,
        CreateDownloadTasksRequest request,
        string downloadRootPath,
        bool keepCompletedInDownloadFolder
    )
    {
        if (plexTvShowEpisode.TvShow is null || plexTvShowEpisode.TvShowSeason is null)
        {
            throw new InvalidOperationException("PlexTvShowEpisode.TvShow or PlexTvShowEpisode.TvShowSeason is null");
        }

        return new DownloadTaskTvShowEpisodeFile
        {
            Id = Guid.Empty,
            PlexApiRatingKey = plexMediaData.PlexApiRatingKey,
            PlexApiMediaId = plexMediaData.PlexApiMediaId,
            PlexApiPartId = plexMediaData.PlexApiPartId,
            HashId = null,
            DataTotal = plexMediaData.Size,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            PlexServer = null,
            PlexServerId = plexTvShowEpisode.PlexServerId,
            PlexLibrary = null,
            PlexLibraryId = plexTvShowEpisode.PlexLibraryId,
            DataReceived = 0,
            DownloadSpeed = 0,
            FileTransferSpeed = 0,
            FileDataTransferred = 0,
            TimeRemaining = 0,
            FileName = fileName,
            FileLocationUrl = plexMediaData.Key,
            VideoQuality = plexMediaData.VideoQuality,
            DirectoryMeta = new DownloadTaskDirectory
            {
                DownloadRootPath = downloadRootPath,
                DestinationRootPath = request.CustomDestinationFolderPath,
                DestinationSource = GetDestinationSource(request),
                RequiresIntegrationFolder = request.Integration is not null,
                MovieFolder = string.Empty,
                TvShowFolder = plexTvShowEpisode.TvShow.Title.SanitizeFolderName(),
                SeasonFolder = plexTvShowEpisode.TvShowSeason.Title.SanitizeFolderName(),
                MusicArtistFolder = string.Empty,
                MusicAlbumFolder = string.Empty,
                PhotoFolder = string.Empty,
                OtherVideoFolder = string.Empty,
                KeepCompletedInDownloadFolder = keepCompletedInDownloadFolder,
            },
            Parent = null,
            ParentId = Guid.Empty,
            DestinationFolderPathId = request.DestinationFolderPathId,
            FullTitle = $"{plexTvShowEpisode.FullTitle}/{fileName}",
            Title = fileName,
            DirectDownloadSnapshot = null,
            DownloadClientType = PlexDownloadClientType.Direct,
            SonarrIntegrationId = request.Integration?.Type == IntegrationType.Sonarr ? request.Integration.Id : null,
            RadarrIntegrationId = request.Integration?.Type == IntegrationType.Radarr ? request.Integration.Id : null,
        };
    }

    public static string GetDownloadFileName(
        this BasePlexMediaData part,
        IEnumerable<BasePlexMediaData> parts,
        IEnumerable<string> reservedNames
    ) =>
        GetDownloadFileName(
            part.GetFileName,
            part.PlexApiPartId,
            parts
                .Where(x => x.PlexApiMediaId == part.PlexApiMediaId && x.PlexApiPartId != part.PlexApiPartId)
                .Select(x => x.GetFileName)
                .Concat(reservedNames)
        );

    public static string GetDownloadFileName(string sourceName, long partId, IEnumerable<string> siblingNames)
    {
        var fileName = sourceName.GetFileName();
        // Reserve natural names too: another part may already be named Movie.part123.mkv.
        HashSet<string>? reserved = null;
        foreach (var name in siblingNames)
            (reserved ??= new(StringComparer.OrdinalIgnoreCase)).Add(name.GetFileName());
        while (reserved?.Contains(fileName) == true)
            fileName = $"{Path.GetFileNameWithoutExtension(fileName)}.part{partId}{Path.GetExtension(fileName)}";
        return fileName;
    }
}
