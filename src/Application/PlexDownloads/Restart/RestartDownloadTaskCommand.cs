namespace Reaparr.Application;

/// <summary>
/// Restart the <see cref="DownloadTaskGeneric"/> by deleting the PlexDownloadClient and starting a new one.
/// </summary>
/// <param name="DownloadTaskGuid">The id of the <see cref="DownloadTaskGeneric"/> to restart.</param>
/// <returns>Is successful.</returns>
public record RestartDownloadTaskCommand(Guid DownloadTaskGuid) : ICommand<Result>;

public class RestartDownloadTaskCommandValidator : AbstractValidator<RestartDownloadTaskCommand>
{
    public RestartDownloadTaskCommandValidator()
    {
        RuleFor(x => x.DownloadTaskGuid).NotEmpty();
    }
}

public class RestartDownloadTaskCommandHandler : ICommandHandler<RestartDownloadTaskCommand, Result>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IEventPublisher _eventPublisher;
    private readonly INotificationHubService _notificationHubService;

    public RestartDownloadTaskCommandHandler(
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        INotificationHubService notificationHubService
    )
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _eventPublisher = eventPublisher;
        _notificationHubService = notificationHubService;
    }

    public async Task<Result> ExecuteAsync(RestartDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        var downloadTaskKey = await _dbContext.GetDownloadTaskKeyAsync(command.DownloadTaskGuid, cancellationToken);
        if (downloadTaskKey is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogWarning();

        var childKeys = await _dbContext.GetDownloadableChildTaskKeys(downloadTaskKey, cancellationToken);

        // Stop needs the original file status to protect completed outputs and reconcile partial cleanup.
        if (!downloadTaskKey.Type.IsDownloadable())
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                DownloadStatus.Restarting,
                cancellationToken
            );
            await _dbContext.CreateDownloadClientLog(
                downloadTaskKey,
                NotificationLevel.Information,
                DownloadStatus.Restarting,
                $"Restart requested for download task group {downloadTaskKey.Id}. {childKeys.Count} child task(s) will be processed."
            );
        }

        var refreshSnapshot = false;
        try
        {
            return await RestartChildrenAsync(
                downloadTaskKey,
                childKeys,
                () => refreshSnapshot = true,
                cancellationToken
            );
        }
        finally
        {
            // Progress patches omit filenames, even when a later child or queue publication fails.
            if (refreshSnapshot)
                await _notificationHubService.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks);
        }
    }

    private async Task<Result> RestartChildrenAsync(
        DownloadTaskKey downloadTaskKey,
        List<DownloadTaskKey> childKeys,
        Action requestSnapshotRefresh,
        CancellationToken cancellationToken
    )
    {
        foreach (var childKey in childKeys)
        {
            var downloadTask = await _dbContext.GetDownloadTaskAsync(childKey, cancellationToken);
            if (downloadTask is null)
            {
                ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), childKey.Id).LogError();
                continue;
            }

            var stopResult = await _commandExecutor.Send(new StopDownloadTaskCommand(childKey), cancellationToken);

            if (stopResult.IsCancelledOrFailed)
                return stopResult.LogIfFailed();

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                childKey,
                DownloadStatus.Restarting,
                cancellationToken
            );

            await _dbContext.CreateDownloadClientLog(
                childKey,
                NotificationLevel.Information,
                DownloadStatus.Restarting,
                $"Restart workflow: stop completed for child task {childKey.Id} ({downloadTask.FileName}), preparing to queue."
            );

            var refresh = downloadTask.DownloadTaskType switch
            {
                DownloadTaskType.MovieData => await RefreshMovieDownloadTask(childKey, cancellationToken),
                DownloadTaskType.EpisodeData => await RefreshEpisodeMovieDownloadTask(childKey, cancellationToken),
                DownloadTaskType.PhotoAsset => await RefreshPhotoDownloadTask(childKey, cancellationToken),
                DownloadTaskType.MusicTrackData => await RefreshMusicDownloadTask(
                    childKey,
                    requestSnapshotRefresh,
                    cancellationToken
                ),
                DownloadTaskType.OtherVideoData => await RefreshOtherVideoDownloadTask(childKey, cancellationToken),
                _ => throw new ArgumentOutOfRangeException($"The {downloadTask.DownloadTaskType} is unsupported"),
            };
            if (refresh.IsCancelled)
                return refresh.ToResult().LogWarning();
            if (refresh.IsFailed)
            {
                refresh.LogError();
                continue;
            }

            if (downloadTask.Title != refresh.Value)
                requestSnapshotRefresh();

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                childKey,
                DownloadStatus.Queued,
                cancellationToken
            );
            await _dbContext.CreateDownloadClientLog(
                childKey,
                NotificationLevel.Information,
                DownloadStatus.Queued,
                $"Restart workflow: child task {childKey.Id} ({refresh.Value}) queued again."
            );
        }

        await _eventPublisher.PublishAsync(
            new CheckDownloadQueueEvent(downloadTaskKey.PlexServerId),
            cancellationToken
        );

        return Result.Ok();
    }

    private async Task<Result<string>> RefreshMovieDownloadTask(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        var downloadTask = await _dbContext.DownloadTaskMovieFile.FirstOrDefaultAsync(
            x => x.Id == downloadTaskKey.Id,
            cancellationToken
        );
        if (downloadTask is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogError();

        var newDownloadTask = await _dbContext
            .PlexMovieData.Include(x => x.PlexMovie)
            .Where(x =>
                x.PlexApiMediaId == downloadTask.PlexApiMediaId
                && x.PlexApiPartId == downloadTask.PlexApiPartId
                && x.PlexMovie!.PlexServerId == downloadTask.PlexServerId
                && x.PlexMovie.PlexLibraryId == downloadTask.PlexLibraryId
                && x.PlexMovie.PlexApiRatingKey == downloadTask.PlexApiRatingKey
            )
            .Select(x => new DownloadTaskMovieFile
            {
                Id = downloadTask.Id,
                Parent = downloadTask.Parent,
                ParentId = downloadTask.ParentId,
                Title = x.GetFileName,
                DownloadStatus = DownloadStatus.Restarting,
                CreatedAt = DateTime.UtcNow,
                FullTitle = $"{x.PlexMovie!.FullTitle}/{x.GetFileName}",
                DataTotal = x.Size,
                PlexServerId = downloadTask.PlexServerId,
                PlexLibraryId = downloadTask.PlexLibraryId,
                PlexApiRatingKey = downloadTask.PlexApiRatingKey,
                PlexApiMediaId = downloadTask.PlexApiMediaId,
                PlexApiPartId = downloadTask.PlexApiPartId,
                FileName = x.GetFileName,
                FileLocationUrl = x.Key,
                HashId = downloadTask.HashId,
                VideoQuality = x.VideoQuality,
                DirectoryMeta = new DownloadTaskDirectory
                {
                    DownloadRootPath = downloadTask.DirectoryMeta.DownloadRootPath,
                    DestinationRootPath = downloadTask.DirectoryMeta.DestinationRootPath,
                    MovieFolder = x.PlexMovie.Title.SanitizeFolderName(),
                    TvShowFolder = string.Empty,
                    SeasonFolder = string.Empty,
                    MusicArtistFolder = string.Empty,
                    MusicAlbumFolder = string.Empty,
                    PhotoFolder = string.Empty,
                    OtherVideoFolder = string.Empty,
                    KeepCompletedInDownloadFolder = downloadTask.DirectoryMeta.KeepCompletedInDownloadFolder,
                },
                DataReceived = 0,
                DownloadSpeed = 0,
                DirectDownloadSnapshot = null,
                DownloadClientType = downloadTask.DownloadClientType,
                FileTransferSpeed = 0,
                FileDataTransferred = 0,
                TimeRemaining = 0,
                DestinationFolderPathId = downloadTask.DestinationFolderPathId,
                SonarrIntegrationId = downloadTask.SonarrIntegrationId,
                RadarrIntegrationId = downloadTask.RadarrIntegrationId,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (newDownloadTask is null)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTask.ToKey(),
                DownloadStatus.SourceUnavailable,
                cancellationToken
            );

            await _dbContext.CreateDownloadClientLog(
                downloadTask.ToKey(),
                NotificationLevel.Information,
                DownloadStatus.SourceUnavailable,
                $"Could not find the original source media for download task \"{downloadTaskKey}\" with title \"{downloadTask.FullTitle}\""
            );

            return Result.Fail(
                "Could not find the original source media for download task \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                downloadTaskKey,
                downloadTask.FullTitle
            );
        }

        return await Result.Try(async Task<string> () =>
        {
            _dbContext.DownloadTaskMovieFile.Update(newDownloadTask);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return newDownloadTask.FileName;
        });
    }

    private async Task<Result<string>> RefreshEpisodeMovieDownloadTask(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        var downloadTask = await _dbContext.DownloadTaskTvShowEpisodeFile.FirstOrDefaultAsync(
            x => x.Id == downloadTaskKey.Id,
            cancellationToken
        );
        if (downloadTask is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogError();

        var episode = await _dbContext
            .PlexTvShowEpisodes.Include(x => x.MediaDataList)
            .Include(x => x.TvShow)
            .Include(x => x.TvShowSeason)
            .FirstOrDefaultAsync(
                x =>
                    x.PlexServerId == downloadTask.PlexServerId
                    && x.PlexLibraryId == downloadTask.PlexLibraryId
                    && x.PlexApiRatingKey == downloadTask.PlexApiRatingKey,
                CancellationToken.None
            );
        var x = episode?.MediaDataList.FirstOrDefault(x =>
            x.PlexApiMediaId == downloadTask.PlexApiMediaId && x.PlexApiPartId == downloadTask.PlexApiPartId
        );
        var fileName = x?.GetEpisodeDownloadFileName(episode!.MediaDataList);
        var newDownloadTask = x is null
            ? null
            : new DownloadTaskTvShowEpisodeFile
            {
                Id = downloadTask.Id,
                Parent = downloadTask.Parent,
                ParentId = downloadTask.ParentId,
                Title = fileName!,
                DownloadStatus = DownloadStatus.Restarting,
                CreatedAt = DateTime.UtcNow,
                FullTitle = $"{episode!.FullTitle}/{fileName}",
                DataTotal = x.Size,
                PlexServerId = downloadTask.PlexServerId,
                PlexLibraryId = downloadTask.PlexLibraryId,
                PlexApiRatingKey = downloadTask.PlexApiRatingKey,
                PlexApiMediaId = downloadTask.PlexApiMediaId,
                PlexApiPartId = downloadTask.PlexApiPartId,
                FileName = fileName!,
                FileLocationUrl = x.Key,
                HashId = downloadTask.HashId,
                VideoQuality = x.VideoQuality,
                DirectoryMeta = new DownloadTaskDirectory
                {
                    DownloadRootPath = downloadTask.DirectoryMeta.DownloadRootPath,
                    DestinationRootPath = downloadTask.DirectoryMeta.DestinationRootPath,
                    MovieFolder = string.Empty,
                    TvShowFolder = episode.TvShow!.Title.SanitizeFolderName(),
                    SeasonFolder = episode.TvShowSeason!.Title.SanitizeFolderName(),
                    MusicArtistFolder = string.Empty,
                    MusicAlbumFolder = string.Empty,
                    PhotoFolder = string.Empty,
                    OtherVideoFolder = string.Empty,
                    KeepCompletedInDownloadFolder = downloadTask.DirectoryMeta.KeepCompletedInDownloadFolder,
                },
                DataReceived = 0,
                DownloadSpeed = 0,
                DirectDownloadSnapshot = null,
                DownloadClientType = downloadTask.DownloadClientType,
                FileTransferSpeed = 0,
                FileDataTransferred = 0,
                TimeRemaining = 0,
                DestinationFolderPathId = downloadTask.DestinationFolderPathId,
                SonarrIntegrationId = downloadTask.SonarrIntegrationId,
                RadarrIntegrationId = downloadTask.RadarrIntegrationId,
            };

        if (newDownloadTask is null)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTask.ToKey(),
                DownloadStatus.SourceUnavailable,
                CancellationToken.None
            );

            await _dbContext.CreateDownloadClientLog(
                downloadTask.ToKey(),
                NotificationLevel.Information,
                DownloadStatus.SourceUnavailable,
                $"Could not find the original source media for download task \"{downloadTaskKey}\" with title \"{downloadTask.FullTitle}\""
            );

            return Result.Fail(
                "Could not find the original source media for download task \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                downloadTaskKey,
                downloadTask.FullTitle
            );
        }

        return await Result.Try(async Task<string> () =>
        {
            _dbContext.DownloadTaskTvShowEpisodeFile.Update(newDownloadTask);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return newDownloadTask.FileName;
        });
    }

    private async Task<Result<string>> RefreshPhotoDownloadTask(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        var downloadTask = await _dbContext.DownloadTaskPhotoImageFiles.FirstOrDefaultAsync(
            x => x.Id == downloadTaskKey.Id,
            cancellationToken
        );
        if (downloadTask is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskPhotoImageFile), downloadTaskKey.Id).LogError();

        var source = await _dbContext
            .PlexPhotoMediaData.Where(x =>
                x.PlexApiMediaId == downloadTask.PlexApiMediaId
                && x.PlexApiPartId == downloadTask.PlexApiPartId
                && x.PlexServerId == downloadTask.PlexServerId
                && x.PlexLibraryId == downloadTask.PlexLibraryId
                && x.PlexApiRatingKey == downloadTask.PlexApiRatingKey
            )
            .Select(x => new
            {
                FileName = x.OriginalFilename.GetFileName(),
                FullTitle = x.Title,
                x.Key,
                x.Size,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                DownloadStatus.SourceUnavailable,
                cancellationToken
            );
            await _dbContext.CreateDownloadClientLog(
                downloadTaskKey,
                NotificationLevel.Information,
                DownloadStatus.SourceUnavailable,
                $"Could not find the original source media for download task \"{downloadTaskKey}\" with title \"{downloadTask.FullTitle}\""
            );
            return Result.Fail("Could not find the original source media").LogError();
        }

        var result = await Result.Try(async Task () =>
        {
            var entry = _dbContext.Entry(downloadTask);
            entry.State = EntityState.Modified;
            entry.CurrentValues.SetValues(
                new
                {
                    Title = source.FileName,
                    FullTitle = $"{source.FullTitle}/{source.FileName}",
                    DownloadStatus = DownloadStatus.Restarting,
                    CreatedAt = DateTime.UtcNow,
                    DataTotal = source.Size,
                    source.FileName,
                    FileLocationUrl = source.Key,
                    DataReceived = 0L,
                    DownloadSpeed = 0L,
                    DownloadClientType = PlexDownloadClientType.Direct,
                    FileTransferSpeed = 0L,
                    FileDataTransferred = 0L,
                    CurrentFileTransferBytesOffset = 0L,
                    Percentage = 0m,
                    TimeRemaining = 0,
                }
            );
            downloadTask.DirectDownloadSnapshot = null;
            await _dbContext.SaveChangesAsync(cancellationToken);
        });
        if (result.IsCancelledOrFailed)
            return result.LogIfFailed();
        return Result.Ok(source.FileName);
    }

    private async Task<Result<string>> RefreshMusicDownloadTask(
        DownloadTaskKey downloadTaskKey,
        Action onMusicSourceReplaced,
        CancellationToken cancellationToken
    )
    {
        var downloadTask = await _dbContext.DownloadTaskMusicTrackFiles.FirstOrDefaultAsync(
            x => x.Id == downloadTaskKey.Id,
            cancellationToken
        );
        if (downloadTask is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskMusicTrackFile), downloadTaskKey.Id).LogError();

        var sources = _dbContext
            .PlexMusicTrackData.Where(x =>
                x.PlexLibraryId == downloadTask.PlexLibraryId
                && x.PlexServerId == downloadTask.PlexServerId
                && x.PlexTrack!.PlexServerId == downloadTask.PlexServerId
            )
            .Select(x => new
            {
                x.PlexTrack!.PlexApiRatingKey,
                x.PlexApiMediaId,
                x.PlexApiPartId,
                x.OriginalFilename,
                x.Key,
                x.Size,
                x.AudioQuality,
                Track = x.PlexTrack.Title,
                Album = x.PlexTrack.PlexAlbum!.Title,
                Artist = x.PlexTrack.PlexAlbum.PlexArtist!.Title,
                AlbumKey = x.PlexTrack.PlexAlbum.PlexApiRatingKey,
                ArtistKey = x.PlexTrack.PlexAlbum.PlexArtist.PlexApiRatingKey,
            });
        var source = await sources.FirstOrDefaultAsync(
            x =>
                x.PlexApiRatingKey == downloadTask.PlexApiRatingKey
                && x.PlexApiMediaId == downloadTask.PlexApiMediaId
                && x.PlexApiPartId == downloadTask.PlexApiPartId,
            cancellationToken
        );
        var replacing = source is null;
        if (source is null)
        {
            // A saved part cannot be mapped safely if the original track had multiple files.
            var track = await _dbContext
                .DownloadTaskMusicTracks.AsTracking()
                .Include(x => x.Parent)
                    .ThenInclude(x => x!.Parent)
                .SingleOrDefaultAsync(x => x.Id == downloadTask.ParentId && x.Children.Count == 1, cancellationToken);
            if (track is null)
                return await HandleUnavailableMusicSourceAsync(downloadTaskKey, downloadTask, cancellationToken);

            var album = track.Parent!;
            var artist = album.Parent!;
            var candidates = sources.Where(x => x.AudioQuality == downloadTask.AudioQuality);
            var originalTrackExists = await _dbContext.PlexMusicTracks.AnyAsync(
                x =>
                    x.PlexLibraryId == downloadTask.PlexLibraryId
                    && x.PlexServerId == downloadTask.PlexServerId
                    && x.PlexApiRatingKey == downloadTask.PlexApiRatingKey,
                cancellationToken
            );
            candidates = originalTrackExists
                ? candidates.Where(x => x.PlexApiRatingKey == downloadTask.PlexApiRatingKey)
                : candidates.Where(x =>
                    x.AlbumKey == album.PlexApiRatingKey
                    && x.ArtistKey == artist.PlexApiRatingKey
                    && x.Track == track.Title
                    && x.Album == album.Title
                    && x.Artist == artist.Title
                );
            var matches = await candidates.Take(2).ToListAsync(cancellationToken);
            if (matches.Count != 1)
                return await HandleUnavailableMusicSourceAsync(downloadTaskKey, downloadTask, cancellationToken);

            source = matches[0];
            if (source.PlexApiRatingKey != downloadTask.PlexApiRatingKey)
            {
                if (
                    await _dbContext.DownloadTaskMusicTracks.AnyAsync(
                        x =>
                            x.ParentId == album.Id && x.Id != track.Id && x.PlexApiRatingKey == source.PlexApiRatingKey,
                        cancellationToken
                    )
                )
                    return await HandleUnavailableMusicSourceAsync(downloadTaskKey, downloadTask, cancellationToken);
                _dbContext.Entry(track).CurrentValues.SetValues(new { source.PlexApiRatingKey });
            }
        }

        var fileName = source.OriginalFilename.GetFileName();
        var oldPartId = downloadTask.PlexApiPartId;

        var result = await Result.Try(async Task () =>
        {
            var entry = _dbContext.Entry(downloadTask);
            entry.State = EntityState.Modified;
            entry.CurrentValues.SetValues(
                new
                {
                    source.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    Title = fileName,
                    FullTitle = $"{source.Artist}/{source.Album}/{source.Track}/{fileName}",
                    DownloadStatus = DownloadStatus.Restarting,
                    CreatedAt = DateTime.UtcNow,
                    DataTotal = source.Size,
                    FileName = fileName,
                    FileLocationUrl = source.Key,
                    source.AudioQuality,
                    DataReceived = 0L,
                    DownloadSpeed = 0L,
                    DownloadClientType = PlexDownloadClientType.Direct,
                    FileTransferSpeed = 0L,
                    FileDataTransferred = 0L,
                    CurrentFileTransferBytesOffset = 0L,
                    Percentage = 0m,
                    TimeRemaining = 0,
                }
            );
            downloadTask.DirectDownloadSnapshot = null;
            downloadTask.DirectoryMeta.PhotoFolder = string.Empty;
            downloadTask.DirectoryMeta.MovieFolder = string.Empty;
            downloadTask.DirectoryMeta.TvShowFolder = string.Empty;
            downloadTask.DirectoryMeta.SeasonFolder = string.Empty;
            downloadTask.DirectoryMeta.MusicArtistFolder = source.Artist.SanitizeFolderName();
            downloadTask.DirectoryMeta.MusicAlbumFolder = source.Album.SanitizeFolderName();
            downloadTask.DirectoryMeta.OtherVideoFolder = string.Empty;
            await _dbContext.SaveChangesAsync(cancellationToken);
        });
        if (result.IsCancelledOrFailed)
            return result.LogIfFailed();
        if (replacing)
        {
            onMusicSourceReplaced();
            await _dbContext.CreateDownloadClientLog(
                downloadTaskKey,
                NotificationLevel.Information,
                DownloadStatus.Queued,
                $"Replaced unavailable Plex part {oldPartId} with {source.PlexApiPartId} ({fileName})."
            );
        }
        return Result.Ok(fileName);
    }

    private async Task<Result> HandleUnavailableMusicSourceAsync(
        DownloadTaskKey downloadTaskKey,
        DownloadTaskMusicTrackFile downloadTask,
        CancellationToken cancellationToken
    )
    {
        await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
            downloadTaskKey,
            DownloadStatus.SourceUnavailable,
            cancellationToken
        );
        await _dbContext.CreateDownloadClientLog(
            downloadTaskKey,
            NotificationLevel.Information,
            DownloadStatus.SourceUnavailable,
            $"Could not find the original source media for download task \"{downloadTaskKey}\" with title \"{downloadTask.FullTitle}\""
        );
        return Result.Fail("Could not find a unique compatible source for the music download").LogError();
    }

    private async Task<Result<string>> RefreshOtherVideoDownloadTask(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        var downloadTask = await _dbContext.DownloadTaskOtherVideoFiles.FirstOrDefaultAsync(
            x => x.Id == downloadTaskKey.Id,
            cancellationToken
        );
        if (downloadTask is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskOtherVideoFile), downloadTaskKey.Id).LogError();

        var source = await _dbContext
            .PlexOtherVideoData.Where(x =>
                x.PlexApiMediaId == downloadTask.PlexApiMediaId
                && x.PlexApiPartId == downloadTask.PlexApiPartId
                && x.PlexOtherVideo!.PlexServerId == downloadTask.PlexServerId
                && x.PlexOtherVideo.PlexLibraryId == downloadTask.PlexLibraryId
                && x.PlexOtherVideo.PlexApiRatingKey == downloadTask.PlexApiRatingKey
            )
            .Select(x => new
            {
                FileName = x.OriginalFilename.GetFileName(),
                FullTitle = x.PlexOtherVideo!.Title,
                x.Key,
                x.Size,
                x.VideoQuality,
                OtherVideoFolder = x.PlexOtherVideo.Title.SanitizeFolderName(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                downloadTaskKey,
                DownloadStatus.SourceUnavailable,
                cancellationToken
            );
            await _dbContext.CreateDownloadClientLog(
                downloadTaskKey,
                NotificationLevel.Information,
                DownloadStatus.SourceUnavailable,
                $"Could not find the original source media for download task \"{downloadTaskKey}\" with title \"{downloadTask.FullTitle}\""
            );
            return Result.Fail("Could not find the original source media").LogError();
        }

        var result = await Result.Try(async Task () =>
        {
            var entry = _dbContext.Entry(downloadTask);
            entry.State = EntityState.Modified;
            entry.CurrentValues.SetValues(
                new
                {
                    Title = source.FileName,
                    FullTitle = $"{source.FullTitle}/{source.FileName}",
                    DownloadStatus = DownloadStatus.Restarting,
                    CreatedAt = DateTime.UtcNow,
                    DataTotal = source.Size,
                    source.FileName,
                    FileLocationUrl = source.Key,
                    source.VideoQuality,
                    DataReceived = 0L,
                    DownloadSpeed = 0L,
                    FileTransferSpeed = 0L,
                    FileDataTransferred = 0L,
                    CurrentFileTransferBytesOffset = 0L,
                    Percentage = 0m,
                    TimeRemaining = 0,
                }
            );
            downloadTask.DirectDownloadSnapshot = null;
            downloadTask.DirectoryMeta.PhotoFolder = string.Empty;
            downloadTask.DirectoryMeta.MovieFolder = string.Empty;
            downloadTask.DirectoryMeta.TvShowFolder = string.Empty;
            downloadTask.DirectoryMeta.SeasonFolder = string.Empty;
            downloadTask.DirectoryMeta.MusicArtistFolder = string.Empty;
            downloadTask.DirectoryMeta.MusicAlbumFolder = string.Empty;
            downloadTask.DirectoryMeta.OtherVideoFolder = source.OtherVideoFolder;
            await _dbContext.SaveChangesAsync(cancellationToken);
        });
        if (result.IsCancelledOrFailed)
            return result.LogIfFailed();
        return Result.Ok(source.FileName);
    }
}
