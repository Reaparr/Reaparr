using PlexMediaExtensions = Reaparr.Application.Contracts.PlexMediaExtensions;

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
    private readonly DownloadAdmission _admission;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;

    public RestartDownloadTaskCommandHandler(
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IEventPublisher eventPublisher,
        INotificationHubService notificationHubService,
        DownloadAdmission admission,
        IMoveDownloadFileQueue moveDownloadFileQueue
    )
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _eventPublisher = eventPublisher;
        _notificationHubService = notificationHubService;
        _admission = admission;
        _moveDownloadFileQueue = moveDownloadFileQueue;
    }

    public async Task<Result> ExecuteAsync(RestartDownloadTaskCommand command, CancellationToken cancellationToken)
    {
        var downloadTaskKey = await _dbContext.GetDownloadTaskKeyAsync(command.DownloadTaskGuid, cancellationToken);
        if (downloadTaskKey is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogWarning();

        var childKeys = await _dbContext.GetDownloadableChildTaskKeys(downloadTaskKey, cancellationToken);
        if (childKeys.Count == 0)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.DownloadTaskGuid).LogWarning();

        using var deferred = _admission.DeferQueue(downloadTaskKey.PlexServerId);
        var continueMoveQueue = false;
        var moveDeferred = _admission.DeferMoveQueue(() => continueMoveQueue = true);
        var refreshSnapshot = false;
        var queueCheckPending = false;
        var completed = false;
        var markedGroupRestarting = false;
        try
        {
            var moveDrained = await _admission.DrainMoveQueueAdmissionAsync(cancellationToken);
            if (moveDrained.IsCancelledOrFailed)
                return moveDrained.LogIfFailed();

            // Stop needs the original file status to protect completed outputs and reconcile partial cleanup.
            if (!downloadTaskKey.Type.IsDownloadable())
            {
                await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                    downloadTaskKey,
                    DownloadStatus.Restarting,
                    cancellationToken
                );
                markedGroupRestarting = true;
                await _dbContext.CreateDownloadClientLog(
                    downloadTaskKey,
                    NotificationLevel.Information,
                    DownloadStatus.Restarting,
                    $"Restart requested for download task group {downloadTaskKey.Id}. {childKeys.Count} child task(s) will be processed."
                );
            }

            var foundChild = false;
            foreach (var childKey in childKeys)
            {
                var file = await _dbContext.GetDownloadTaskFileAsync(childKey, cancellationToken);
                if (file is null)
                {
                    ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), childKey.Id).LogError();
                    continue;
                }

                foundChild = true;
                var stop = await _commandExecutor.Send(
                    new StopDownloadTaskCommand(childKey)
                    {
                        RequireCleanRestart = file.DirectoryMeta.DestinationSource != DownloadDestinationSource.Legacy,
                    },
                    cancellationToken
                );
                if (stop.IsCancelledOrFailed)
                    return stop.LogIfFailed();

                var restart = await RestartFileAsync(childKey, file);
                if (restart.IsCancelledOrFailed)
                    return restart.LogIfFailed();
            }

            if (!foundChild)
                return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogWarning();

            completed = true;
            await _eventPublisher.PublishAsync(
                new CheckDownloadQueueEvent(downloadTaskKey.PlexServerId),
                CancellationToken.None
            );
            return Result.Ok();
        }
        finally
        {
            using (moveDeferred)
            {
                // Restore the parent rollup if a group restart aborted before any child transition updated it.
                if (!completed && markedGroupRestarting)
                {
                    var rollup = await Result.Try(() =>
                        _dbContext.DetermineDownloadStatus(downloadTaskKey, CancellationToken.None)
                    );
                    if (rollup.IsSuccess && rollup.Value.Count > 0)
                        _downloadTaskUpdateDispatcher.NotifyFileTransferProgress(downloadTaskKey);
                    else
                        rollup.LogIfFailed();
                }
            }
            if (continueMoveQueue)
            {
                var moveQueueResult = await Result.Try(() =>
                    _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(CancellationToken.None)
                );
                moveQueueResult.LogIfFailed();
            }
            // A later child can fail or be cancelled after an earlier file was durably queued.
            if (!completed && queueCheckPending)
            {
                var wake = await Result.Try(() =>
                    _eventPublisher.PublishAsync(
                        new CheckDownloadQueueEvent(downloadTaskKey.PlexServerId),
                        CancellationToken.None
                    )
                );
                wake.LogIfFailed();
            }
            // Progress patches omit filenames, even when a later child or queue publication fails.
            if (refreshSnapshot)
            {
                var refresh = await Result.Try(() =>
                    _notificationHubService.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks)
                );
                refresh.LogIfFailed();
            }
        }

        async Task<Result> RestartFileAsync(DownloadTaskKey key, DownloadTaskFileBase before)
        {
            var revision = _downloadTaskUpdateDispatcher.GetLifecycleRevision(key.Id);
            var (claimed, claim) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                key,
                DownloadStatus.Stopped,
                revision,
                DownloadStatus.Restarting,
                cancellationToken
            );
            if (!claimed)
                return claim.IsCancelledOrFailed
                    ? claim
                    : ResultExtensions.TaskIsCancelled(nameof(RestartDownloadTaskCommand));

            revision++;
            var settled = false;
            try
            {
                if (claim.IsCancelledOrFailed)
                    return claim;

                await _dbContext.CreateDownloadClientLog(
                    key,
                    NotificationLevel.Information,
                    DownloadStatus.Restarting,
                    $"Restart workflow: stop completed for child task {key.Id} ({before.FileName}), preparing to queue."
                );

                var refresh = key.Type switch
                {
                    DownloadTaskType.MovieData => await RefreshMovieDownloadTask(key, cancellationToken),
                    DownloadTaskType.EpisodeData => await RefreshEpisodeMovieDownloadTask(key, cancellationToken),
                    DownloadTaskType.PhotoAsset => await RefreshPhotoDownloadTask(key, cancellationToken),
                    DownloadTaskType.MusicTrackData => await RefreshMusicDownloadTask(key, cancellationToken),
                    DownloadTaskType.OtherVideoData => await RefreshOtherVideoDownloadTask(key, cancellationToken),
                    _ => throw new ArgumentOutOfRangeException($"The {key.Type} is unsupported"),
                };
                if (refresh.IsCancelled)
                    return refresh.ToResult();

                var replaced = false;
                if (refresh.IsSuccess)
                {
                    refresh.Value.DirectoryMeta.RestartCleanupRequired = false;
                    var save = await SaveRefreshAsync(key, revision, cancellationToken);
                    if (save.IsCancelledOrFailed)
                        return save;

                    var file = refresh.Value;
                    replaced =
                        key.Type == DownloadTaskType.MusicTrackData
                        && (
                            before.PlexApiRatingKey != file.PlexApiRatingKey
                            || before.PlexApiMediaId != file.PlexApiMediaId
                            || before.PlexApiPartId != file.PlexApiPartId
                        );
                    refreshSnapshot |=
                        replaced
                        || before.Title != file.FileName
                        || key.Type == DownloadTaskType.PhotoAsset
                            && (before.FullTitle != file.FullTitle || before.FileLocationUrl != file.FileLocationUrl);
                }

                var status = refresh.IsSuccess ? DownloadStatus.Queued : DownloadStatus.SourceUnavailable;
                var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Restarting,
                    revision,
                    status,
                    cancellationToken
                );
                settled = committed || outcome.IsSuccess;
                queueCheckPending |= committed && status == DownloadStatus.Queued;
                if (outcome.IsCancelledOrFailed)
                    return outcome;
                if (!committed)
                    return ResultExtensions.TaskIsCancelled(nameof(RestartDownloadTaskCommand));

                if (refresh.IsFailed)
                    refresh.LogError();
                if (replaced)
                    await _dbContext.CreateDownloadClientLog(
                        key,
                        NotificationLevel.Information,
                        status,
                        $"Replaced unavailable Plex part {before.PlexApiPartId} with {refresh.Value.PlexApiPartId} ({refresh.Value.FileName})."
                    );
                await _dbContext.CreateDownloadClientLog(
                    key,
                    NotificationLevel.Information,
                    status,
                    refresh.IsFailed
                        ? refresh.Errors[0].Message
                        : $"Restart workflow: child task {key.Id} ({refresh.Value.FileName}) queued again."
                );
                return Result.Ok();
            }
            finally
            {
                if (!settled)
                {
                    // An interrupted refresh is unsafe to resume. Never undo a newer restart or control action.
                    var (_, restore) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                        key,
                        DownloadStatus.Restarting,
                        revision,
                        DownloadStatus.Stopped,
                        CancellationToken.None
                    );
                    restore.LogIfFailed();
                }
            }
        }
    }

    private async Task<Result> SaveRefreshAsync(DownloadTaskKey key, long revision, CancellationToken cancellationToken)
    {
        // Stop can reset the row outside the dispatcher's gate. Check ownership under the same writer as the save.
        var saved = false;
        var result = await _dbContext.ExecuteTransactionOnceAsync(
            async (db, token) =>
            {
                if (
                    await db.GetDownloadStatusAsync(key) != DownloadStatus.Restarting
                    || _downloadTaskUpdateDispatcher.GetLifecycleRevision(key.Id) != revision
                )
                    return;

                await db.SaveChangesAsync(token);
                saved = true;
            },
            cancellationToken
        );
        if (result.IsCancelledOrFailed)
            return result;
        return saved ? result : ResultExtensions.TaskIsCancelled(nameof(RestartDownloadTaskCommand));
    }

    private async Task<Result<DownloadTaskFileBase>> RefreshMovieDownloadTask(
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

        var source = await _dbContext
            .PlexMovieData.Where(x =>
                x.PlexApiMediaId == downloadTask.PlexApiMediaId
                && x.PlexApiPartId == downloadTask.PlexApiPartId
                && x.PlexMovie!.PlexServerId == downloadTask.PlexServerId
                && x.PlexMovie.PlexLibraryId == downloadTask.PlexLibraryId
                && x.PlexMovie.PlexApiRatingKey == downloadTask.PlexApiRatingKey
            )
            .Select(x => new
            {
                x.PlexMovie!.Title,
                x.PlexMovie.FullTitle,
                x.Size,
                x.Key,
                x.VideoQuality,
                FileName = x.GetFileName,
                Siblings = x
                    .PlexMovie.MediaDataList.Where(p =>
                        p.PlexApiMediaId == x.PlexApiMediaId && p.PlexApiPartId != x.PlexApiPartId
                    )
                    .Select(p => p.GetFileName)
                    .ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return Result.Fail(
                "Could not find the original source media for download task \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                downloadTaskKey,
                downloadTask.FullTitle
            );
        }

        var reserved = await _dbContext
            .DownloadTaskMovieFile.Where(x => x.ParentId == downloadTask.ParentId && x.Id != downloadTask.Id)
            .Select(x => x.FileName)
            .ToListAsync(cancellationToken);
        var fileName = PlexMediaExtensions.GetDownloadFileName(
            source.FileName,
            downloadTask.PlexApiPartId,
            source.Siblings.Concat(reserved)
        );
        var newDownloadTask = new DownloadTaskMovieFile
        {
            Id = downloadTask.Id,
            Parent = downloadTask.Parent,
            ParentId = downloadTask.ParentId,
            Title = fileName,
            DownloadStatus = DownloadStatus.Restarting,
            CreatedAt = DateTime.UtcNow,
            FullTitle = $"{source.FullTitle}/{fileName}",
            DataTotal = source.Size,
            PlexServerId = downloadTask.PlexServerId,
            PlexLibraryId = downloadTask.PlexLibraryId,
            PlexApiRatingKey = downloadTask.PlexApiRatingKey,
            PlexApiMediaId = downloadTask.PlexApiMediaId,
            PlexApiPartId = downloadTask.PlexApiPartId,
            FileName = fileName,
            FileLocationUrl = source.Key,
            HashId = downloadTask.HashId,
            VideoQuality = source.VideoQuality,
            DirectoryMeta = new DownloadTaskDirectory
            {
                DownloadRootPath = downloadTask.DirectoryMeta.DownloadRootPath,
                DestinationRootPath = downloadTask.DirectoryMeta.DestinationRootPath,
                DestinationSource = downloadTask.DirectoryMeta.DestinationSource,
                RequiresIntegrationFolder = downloadTask.DirectoryMeta.RequiresIntegrationFolder,
                MovieFolder = source.Title.SanitizeFolderName(),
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
        };

        _dbContext.DownloadTaskMovieFile.Update(newDownloadTask);
        return Result.Ok<DownloadTaskFileBase>(newDownloadTask);
    }

    private async Task<Result<DownloadTaskFileBase>> RefreshEpisodeMovieDownloadTask(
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
        var fileName = x?.GetDownloadFileName(
            episode!.MediaDataList,
            await _dbContext
                .DownloadTaskTvShowEpisodeFile.Where(file =>
                    file.ParentId == downloadTask.ParentId && file.Id != downloadTask.Id
                )
                .Select(file => file.FileName)
                .ToListAsync(cancellationToken)
        );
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
                    DestinationSource = downloadTask.DirectoryMeta.DestinationSource,
                    RequiresIntegrationFolder = downloadTask.DirectoryMeta.RequiresIntegrationFolder,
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
            return Result.Fail(
                "Could not find the original source media for download task \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                downloadTaskKey,
                downloadTask.FullTitle
            );
        }

        _dbContext.DownloadTaskTvShowEpisodeFile.Update(newDownloadTask);
        return Result.Ok<DownloadTaskFileBase>(newDownloadTask);
    }

    private async Task<Result<DownloadTaskFileBase>> RefreshPhotoDownloadTask(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        var queued = await _dbContext
            .DownloadTaskPhotoImageFiles.Where(x => x.Id == downloadTaskKey.Id)
            .Select(x => new { File = x, FolderTitle = x.Parent!.FullTitle })
            .FirstOrDefaultAsync(cancellationToken);
        if (queued is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskPhotoImageFile), downloadTaskKey.Id).LogError();
        var downloadTask = queued.File;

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
                x.Key,
                x.Size,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return Result.Fail(
                "Could not find the original source media for download task \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                downloadTaskKey,
                downloadTask.FullTitle
            );
        }

        if (
            !await PhotoDownloadSelector.CanRefreshDestinationAsync(
                _dbContext,
                downloadTask,
                source.FileName,
                cancellationToken
            )
        )
        {
            return Result.Fail("The refreshed photo destination is invalid or belongs to another photo.");
        }

        var fullTitle = $"{queued.FolderTitle}/{source.FileName}";
        var entry = _dbContext.Entry(downloadTask);
        entry.State = EntityState.Modified;
        entry.CurrentValues.SetValues(
            new
            {
                Title = source.FileName,
                FullTitle = fullTitle,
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
        return Result.Ok<DownloadTaskFileBase>(downloadTask);
    }

    private async Task<Result<DownloadTaskFileBase>> RefreshMusicDownloadTask(
        DownloadTaskKey downloadTaskKey,
        CancellationToken cancellationToken
    )
    {
        var queued = await _dbContext
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == downloadTaskKey.Id)
            .Select(x => new { File = x, AlbumId = x.Parent!.ParentId })
            .FirstOrDefaultAsync(cancellationToken);
        if (queued is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskMusicTrackFile), downloadTaskKey.Id).LogError();
        var downloadTask = queued.File;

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
                Siblings = x
                    .PlexTrack.MediaDataList.Where(p => p.PlexApiMediaId == x.PlexApiMediaId && p.Id != x.Id)
                    .Select(p => p.OriginalFilename)
                    .ToList(),
            });
        var source = await sources.FirstOrDefaultAsync(
            x =>
                x.PlexApiRatingKey == downloadTask.PlexApiRatingKey
                && x.PlexApiMediaId == downloadTask.PlexApiMediaId
                && x.PlexApiPartId == downloadTask.PlexApiPartId,
            cancellationToken
        );
        if (source is null)
        {
            // A saved part cannot be mapped safely if the original track had multiple files.
            var track = await _dbContext
                .DownloadTaskMusicTracks.AsTracking()
                .Include(x => x.Parent)
                    .ThenInclude(x => x!.Parent)
                .SingleOrDefaultAsync(x => x.Id == downloadTask.ParentId && x.Children.Count == 1, cancellationToken);
            if (track is null)
                return UnavailableMusicSource(downloadTask);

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
            // Quality is per part. One matching row need not be a complete replacement version.
            if (matches.Count != 1 || matches[0].Siblings.Count != 0)
                return UnavailableMusicSource(downloadTask);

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
                    return UnavailableMusicSource(downloadTask);
                _dbContext.Entry(track).CurrentValues.SetValues(new { source.PlexApiRatingKey });
            }
        }

        var reserved = await _dbContext
            .DownloadTaskMusicTrackFiles.Where(x => x.Parent!.ParentId == queued.AlbumId && x.Id != downloadTask.Id)
            .Select(x => x.FileName)
            .ToListAsync(cancellationToken);
        var fileName = PlexMediaExtensions.GetDownloadFileName(
            source.OriginalFilename,
            source.PlexApiPartId,
            source.Siblings.Concat(reserved)
        );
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
        return Result.Ok<DownloadTaskFileBase>(downloadTask);

        static Result<DownloadTaskFileBase> UnavailableMusicSource(DownloadTaskMusicTrackFile file) =>
            Result.Fail(
                "Could not find a unique compatible source for the music download \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                file.ToKey(),
                file.FullTitle
            );
    }

    private async Task<Result<DownloadTaskFileBase>> RefreshOtherVideoDownloadTask(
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
                Siblings = x
                    .PlexOtherVideo.MediaDataList.Where(p => p.PlexApiMediaId == x.PlexApiMediaId && p.Id != x.Id)
                    .Select(p => p.OriginalFilename)
                    .ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return Result.Fail(
                "Could not find the original source media for download task \"{DownloadTaskKey}\" with title \"{DownloadTaskFullTitle}\"",
                downloadTaskKey,
                downloadTask.FullTitle
            );
        }

        var reserved = await _dbContext
            .DownloadTaskOtherVideoFiles.Where(x => x.ParentId == downloadTask.ParentId && x.Id != downloadTask.Id)
            .Select(x => x.FileName)
            .ToListAsync(cancellationToken);
        var fileName = PlexMediaExtensions.GetDownloadFileName(
            source.FileName,
            downloadTask.PlexApiPartId,
            source.Siblings.Concat(reserved)
        );
        var entry = _dbContext.Entry(downloadTask);
        entry.State = EntityState.Modified;
        entry.CurrentValues.SetValues(
            new
            {
                Title = fileName,
                FullTitle = $"{source.FullTitle}/{fileName}",
                DownloadStatus = DownloadStatus.Restarting,
                CreatedAt = DateTime.UtcNow,
                DataTotal = source.Size,
                FileName = fileName,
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
        return Result.Ok<DownloadTaskFileBase>(downloadTask);
    }
}
