using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class GenerateDownloadTaskOtherVideosCommandUnitTests
    : BaseCommandUnitTest<GenerateDownloadTaskOtherVideosCommand>
{
    [Test]
    [Arguments(false, false, true)]
    [Arguments(false, true, true)]
    [Arguments(true, false, true)]
    [Arguments(true, true, true)]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false, true)]
    public async Task ShouldPersistQueuedHierarchyAndUnresolvedDestinationMetadata_WhenVideoSelected(
        bool customDestination,
        bool keepCompleted,
        bool savedFolder,
        bool legacyPicker = false
    )
    {
        // Arrange
        await SetupDatabase(62539, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        var dbContext = IDbContext;
        var sources = await dbContext
            .PlexOtherVideos.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var source = sources[0];
        var data = source.MediaDataList.Single();
        sources[1].Id.ShouldNotBe(source.Id);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        var folder = (await dbContext.GetDestinationFolder(source.PlexLibraryId))!;
        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.OtherVideos,
                    SelectionKind = null,
                    PlexServerId = source.PlexServerId,
                    PlexLibraryId = source.PlexLibraryId,
                    MediaIds = [source.Id, source.Id],
                    Qualities = [],
                    KeepCompletedInDownloadFolder = keepCompleted,
                },
            ],
            customDestinationFolderPath: customDestination ? "relative/other-video/../target" : string.Empty
        )
        {
            DestinationFolderPathId =
                savedFolder ? folder.Id
                : legacyPicker ? 0
                : null,
        };
        var downloadRoot = (await dbContext.GetDownloadFolder()).DirectoryPath;

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand(request)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Total.ShouldBe(1);
        var task = await dbContext.DownloadTaskOtherVideos.Include(x => x.Children).SingleAsync(CancellationToken);
        task.Id.ShouldNotBe(Guid.Empty);
        result.Value.OtherVideos.ShouldBe(1);
        result.Value.RootTaskIds.ShouldBe([task.Id]);
        task.PlexApiRatingKey.ShouldBe(source.PlexApiRatingKey);
        task.PlexServerId.ShouldBe(source.PlexServerId);
        task.PlexLibraryId.ShouldBe(source.PlexLibraryId);
        task.Title.ShouldBe(source.Title);
        task.FullTitle.ShouldBe(source.Title);
        task.Year.ShouldBe(source.Year);
        task.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        task.Calculate();
        task.DataTotal.ShouldBe(data.Size);
        task.SonarrIntegrationId.ShouldBeNull();
        task.RadarrIntegrationId.ShouldBeNull();
        var file = task.Children.Single();
        file.Id.ShouldNotBe(Guid.Empty);
        file.ParentId.ShouldBe(task.Id);
        file.PlexServerId.ShouldBe(source.PlexServerId);
        file.PlexLibraryId.ShouldBe(source.PlexLibraryId);
        file.PlexApiRatingKey.ShouldBe(data.PlexApiRatingKey);
        file.PlexApiMediaId.ShouldBe(data.PlexApiMediaId);
        file.PlexApiPartId.ShouldBe(data.PlexApiPartId);
        file.FileName.ShouldBe(data.GetFileName);
        file.FileLocationUrl.ShouldBe(data.Key);
        file.FullTitle.ShouldBe($"{source.Title}/{data.GetFileName}");
        file.VideoQuality.ShouldBe(data.VideoQuality);
        file.DataTotal.ShouldBe(data.Size);
        file.DownloadClientType.ShouldBe(PlexDownloadClientType.Direct);
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        file.DirectDownloadSnapshot.ShouldBeNull();
        file.SonarrIntegrationId.ShouldBeNull();
        file.RadarrIntegrationId.ShouldBeNull();
        file.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBe(keepCompleted);
        file.DirectoryMeta.DestinationRootPath.ShouldBe(request.CustomDestinationFolderPath);
        file.DirectoryMeta.DestinationSource.ShouldBe(
            customDestination ? DownloadDestinationSource.Custom
            : savedFolder ? DownloadDestinationSource.SavedFolder
            : DownloadDestinationSource.Library
        );
        file.DirectoryMeta.DownloadRootPath.ShouldBe(downloadRoot);
        file.DirectoryMeta.OtherVideoFolder.ShouldBe(source.Title.SanitizeFolderName());
        file.DirectoryMeta.MovieFolder.ShouldBe(string.Empty);
        file.DirectoryMeta.TvShowFolder.ShouldBe(string.Empty);
        file.DirectoryMeta.SeasonFolder.ShouldBe(string.Empty);
        file.DirectoryMeta.MusicArtistFolder.ShouldBe(string.Empty);
        file.DirectoryMeta.MusicAlbumFolder.ShouldBe(string.Empty);
        file.DirectoryMeta.PhotoFolder.ShouldBe(string.Empty);
        file.DestinationFolderPathId.ShouldBe(savedFolder ? folder.Id : null);
        var log = await dbContext.DownloadTaskOtherVideoFileLogs.SingleAsync(CancellationToken);
        log.DownloadTaskFileId.ShouldBe(file.Id);
        log.DownloadTaskOtherVideoId.ShouldBe(task.Id);
        log.Status.ShouldBe(DownloadStatus.Queued);
        log.LogLevel.ShouldBe(NotificationLevel.Information);
        log.Message.ShouldBe($"DownloadTask {file.FileName} was queued for downloading");
        (await dbContext.PlexOtherVideos.Select(x => x.Id).OrderBy(x => x).ToListAsync(CancellationToken)).ShouldBe(
            sources.Select(x => x.Id).Order()
        );
    }

    [Test]
    public async Task ShouldRejectMissingDestinationWithoutQueuing_WhenSavedFolderNoLongerExists()
    {
        // Arrange
        await SetupDatabase(62539, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.SingleAsync(CancellationToken);
        var missingId = await dbContext.FolderPaths.MaxAsync(x => x.Id, CancellationToken) + 1;
        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.OtherVideos,
                    SelectionKind = null,
                    PlexServerId = source.PlexServerId,
                    PlexLibraryId = source.PlexLibraryId,
                    MediaIds = [source.Id],
                    Qualities = [],
                },
            ],
            destinationFolderPathId: missingId
        );

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand(request)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ToResult().Has400BadRequestError().ShouldBeTrue();
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldPreservePerVideoPlacementAndFirstQuality_WhenDirectSelectionsOverlap()
    {
        // Arrange
        var seed = await SetupDatabase(62543, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        using var db = IDbContext;
        var videos = await db
            .PlexOtherVideos.AsTracking()
            .Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var originals = videos.Select(x => x.MediaDataList.Single()).ToArray();
        var selections = new List<DownloadMediaDTO>();
        foreach (var original in originals)
        {
            db.Entry(original).CurrentValues.SetValues(new { VideoQuality = VideoQuality.SD });
            var parts = FakeData
                .GetPlexOtherVideoMediaData(seed)
                .RuleFor(x => x.Id, _ => 0)
                .RuleFor(x => x.PlexOtherVideoId, _ => original.PlexOtherVideoId)
                .RuleFor(x => x.PlexLibraryId, _ => original.PlexLibraryId)
                .RuleFor(x => x.PlexServerId, _ => original.PlexServerId)
                .RuleFor(x => x.PlexApiRatingKey, _ => original.PlexApiRatingKey)
                .RuleFor(x => x.PlexApiMediaId, _ => original.PlexApiMediaId + 1)
                .RuleFor(x => x.PlexApiPartId, f => 73000L + original.PlexOtherVideoId * 2 + f.IndexFaker)
                .RuleFor(x => x.PartIndex, f => f.IndexFaker)
                .RuleFor(x => x.VideoQuality, _ => VideoQuality.UHD_4K)
                .Generate(2);
            db.PlexOtherVideoData.AddRange(parts);
            selections.Add(
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.OtherVideos,
                    SelectionKind = null,
                    PlexServerId = original.PlexServerId,
                    PlexLibraryId = original.PlexLibraryId,
                    MediaIds = [original.PlexOtherVideoId],
                    Qualities =
                    [
                        new PlexMediaQualityDTO
                        {
                            MediaId = original.PlexOtherVideoId,
                            DataId = original.Id,
                            VideoQuality = VideoQuality.SD,
                            MediaDataType = PlexMediaType.OtherVideos,
                        },
                    ],
                }
            );
        }
        await db.SaveChangesAsync(CancellationToken);
        videos.ShouldAllBe(x => x.MediaDataList.Count == 3);
        var alternate = selections[1].Qualities.Single() with
        {
            DataId = videos[1].MediaDataList.First(x => x.VideoQuality == VideoQuality.UHD_4K).Id,
            VideoQuality = VideoQuality.UHD_4K,
        };
        selections[0].Qualities.Add(alternate);
        selections.Add(selections[1] with { Qualities = [alternate], KeepCompletedInDownloadFolder = true });
        var request = new CreateDownloadTasksRequest(selections, 0, "/clips");

        // Act
        var preview = await Mock.Create<GetOtherVideoDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetOtherVideoDownloadPreviewCommand(selections), CancellationToken);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand(request)
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        preview
            .Value.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Qualities.Single().DataId, x.Size))
            .ShouldBe(originals.Select(x => (x.PlexOtherVideoId, x.Id, x.Size)));
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (result.Value.OtherVideos, result.Value.Total).ShouldBe((2, 2));
        using var after = IDbContext;
        var roots = await after.DownloadTaskOtherVideos.Include(x => x.Children).ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        result.Value.RootTaskIds.Order().ShouldBe(roots.Select(x => x.Id).Order());
        foreach (var original in originals)
        {
            var root = roots.Single(x => x.PlexApiRatingKey == original.PlexApiRatingKey);
            var file = root.Children.Single();
            (file.ParentId, file.PlexApiMediaId, file.PlexApiPartId, file.DataTotal).ShouldBe(
                (root.Id, original.PlexApiMediaId, original.PlexApiPartId, original.Size)
            );
            file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
            file.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBe(original == originals[1]);
            file.DirectoryMeta.DestinationRootPath.ShouldBe("/clips");
            file.DestinationFolderPathId.ShouldBeNull();
        }
        var logs = await after.DownloadTaskOtherVideoFileLogs.ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskOtherVideoId, x.Status))
            .ShouldBe(roots.Select(x => (x.Children.Single().Id, x.Id, DownloadStatus.Queued)), ignoreOrder: true);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task ShouldPersistAllPartsOfRequestedOrAutomaticOriginal_WhenMultipleVersionsExist(int selector)
    {
        // Arrange
        await SetupDatabase(62540, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var original = source.MediaDataList.Single();
        await dbContext.PlexOtherVideoData.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.VideoQuality, VideoQuality.SD),
            CancellationToken
        );
        var parts = FakeData
            .GetPlexOtherVideoMediaData(new Seed(62541))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexOtherVideoId, _ => source.Id)
            .RuleFor(x => x.PlexLibraryId, _ => source.PlexLibraryId)
            .RuleFor(x => x.PlexServerId, _ => source.PlexServerId)
            .RuleFor(x => x.PlexApiRatingKey, _ => source.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => original.PlexApiMediaId + 1)
            .RuleFor(x => x.PartIndex, f => f.IndexFaker)
            .RuleFor(x => x.VideoQuality, _ => VideoQuality.UHD_4K)
            .RuleFor(x => x.Size, _ => 300)
            .Generate(2);
        parts[0].UpdateInitProperty(nameof(BasePlexMediaData.PlexApiPartId), 71001L);
        parts[1].UpdateInitProperty(nameof(BasePlexMediaData.PlexApiPartId), 71002L);
        if (selector == 1)
        {
            parts[0].UpdateInitProperty(nameof(BasePlexMediaData.OriginalFilename), "/first/clip.mp4");
            parts[1].UpdateInitProperty(nameof(BasePlexMediaData.OriginalFilename), "/second/clip.mp4");
        }
        dbContext.PlexOtherVideoData.AddRange(parts);
        await dbContext.SaveChangesAsync(CancellationToken);
        var available = await dbContext
            .PlexOtherVideoData.Where(x => x.PlexOtherVideoId == source.Id)
            .ToListAsync(CancellationToken);
        available.Count.ShouldBe(3);
        available.Single(x => x.Id == original.Id).VideoQuality.ShouldBe(VideoQuality.SD);
        var expected = selector == 3 ? available.Where(x => x.Id == original.Id).ToList() : parts;
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.OtherVideos,
            SelectionKind = null,
            PlexServerId = source.PlexServerId,
            PlexLibraryId = source.PlexLibraryId,
            MediaIds = [source.Id],
            Qualities =
                selector == 0
                    ? []
                    :
                    [
                        new PlexMediaQualityDTO
                        {
                            MediaId = source.Id,
                            DataId =
                                selector == 1 ? parts[1].Id
                                : selector == 3 ? original.Id
                                : int.MaxValue,
                            MediaDataType = PlexMediaType.OtherVideos,
                            VideoQuality = selector == 3 ? VideoQuality.SD : VideoQuality.UHD_4K,
                        },
                    ],
        };
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var preview = await Mock.Create<GetOtherVideoDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetOtherVideoDownloadPreviewCommand([selection]), CancellationToken);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand([selection])
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var shown = preview.Value.Single();
        (shown.Id, shown.ChildCount, shown.Size).ShouldBe((source.Id, expected.Count, expected.Sum(x => x.Size)));
        var quality = shown.Qualities.Single();
        (quality.MediaId, quality.DataId, quality.VideoQuality).ShouldBe(
            (source.Id, expected.Min(x => x.Id), expected[0].VideoQuality)
        );
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.OtherVideos.ShouldBe(1);
        var task = await dbContext.DownloadTaskOtherVideos.Include(x => x.Children).SingleAsync(CancellationToken);
        result.Value.RootTaskIds.ShouldBe([task.Id]);
        task.Calculate();
        task.DataTotal.ShouldBe(expected.Sum(x => x.Size));
        task.Children.OrderBy(x => x.PlexApiPartId)
            .Select(x =>
                (
                    x.ParentId,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.DataTotal,
                    x.FileName,
                    x.FileLocationUrl,
                    Quality: x.VideoQuality
                )
            )
            .ShouldBe(
                expected.Select(x =>
                    (
                        task.Id,
                        x.PlexApiMediaId,
                        x.PlexApiPartId,
                        x.Size,
                        selector == 1 ? $"clip.part{x.PlexApiPartId}.mp4" : x.GetFileName,
                        x.Key,
                        x.VideoQuality
                    )
                )
            );
        var logs = await dbContext
            .DownloadTaskOtherVideoFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskOtherVideoId, x.Status, x.LogLevel))
            .ShouldBe(
                task.Children.OrderBy(x => x.Id)
                    .Select(x => (x.Id, task.Id, DownloadStatus.Queued, NotificationLevel.Information))
            );
    }

    [Test]
    public async Task ShouldSkipExistingRootWithoutAddingFilesOrLogs_WhenDestinationChanges()
    {
        // Arrange
        await SetupDatabase(62545, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.SingleAsync(CancellationToken);
        var existing = source.MapToDownloadTask(null);
        existing.DownloadStatus = DownloadStatus.Completed;
        dbContext.DownloadTaskOtherVideos.Add(existing);
        await dbContext.SaveChangesAsync(CancellationToken);
        existing.Id.ShouldNotBe(Guid.Empty);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.OtherVideos,
                    SelectionKind = null,
                    PlexServerId = source.PlexServerId,
                    PlexLibraryId = source.PlexLibraryId,
                    MediaIds = [source.Id],
                    Qualities = [],
                },
            ],
            customDestinationFolderPath: "a-new-destination"
        );

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand(request)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var root = await dbContext.DownloadTaskOtherVideos.SingleAsync(CancellationToken);
        root.Id.ShouldBe(existing.Id);
        result.Value.OtherVideos.ShouldBe(0);
        result.Value.RootTaskIds.ShouldBe([existing.Id]);
        root.DownloadStatus.ShouldBe(DownloadStatus.Completed);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task ShouldRejectWrongLibraryServerOrPartOwnershipWithoutPersisting_WhenOwnershipMismatches(
        int mismatch
    )
    {
        // Arrange
        await SetupDatabase(62542, config =>
        {
            config.PlexServerCount = 2;
            config.PlexOtherVideoLibraryCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext
            .PlexOtherVideos.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        var otherLibrary = await dbContext
            .PlexLibraries.Where(x => x.Id != source.PlexLibraryId && x.Type == PlexMediaType.OtherVideos)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        var movieLibrary = await dbContext
            .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        var foreignServerId = await dbContext
            .PlexServers.Where(x => x.Id != source.PlexServerId)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);
        if (mismatch == 3)
        {
            await dbContext
                .PlexOtherVideoData.Where(x => x.PlexOtherVideoId == source.Id)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(x => x.PlexServerId, foreignServerId),
                    CancellationToken
                );
        }
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.OtherVideos,
            SelectionKind = null,
            PlexServerId = mismatch switch
            {
                0 => foreignServerId,
                2 => movieLibrary.PlexServerId,
                _ => source.PlexServerId,
            },
            PlexLibraryId = mismatch switch
            {
                1 => otherLibrary.Id,
                2 => movieLibrary.Id,
                _ => source.PlexLibraryId,
            },
            MediaIds = [source.Id],
            Qualities = [],
        };

        // Act
        var preview = await Mock.Create<GetOtherVideoDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetOtherVideoDownloadPreviewCommand([selection]), CancellationToken);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand([selection])
        );

        // Assert
        preview.IsFailed.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(1);
        preview.ToResult().Has400BadRequestError().ShouldBeTrue();
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.ToResult().Has400BadRequestError().ShouldBeTrue();
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.PlexOtherVideos.SingleAsync(x => x.Id == source.Id, CancellationToken)).PlexLibraryId.ShouldBe(
            source.PlexLibraryId
        );
    }

    [Test]
    [Arguments(IntegrationType.Radarr)]
    [Arguments(IntegrationType.Sonarr)]
    public async Task ShouldRejectUnsupportedIntegrationWithoutPersisting_WhenIntegrationRequested(
        IntegrationType integrationType
    )
    {
        // Arrange
        await SetupDatabase(62538, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.SingleAsync(CancellationToken);
        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.OtherVideos,
                    SelectionKind = null,
                    PlexServerId = source.PlexServerId,
                    PlexLibraryId = source.PlexLibraryId,
                    MediaIds = [source.Id],
                    Qualities = [],
                },
            ],
            integration: new IntegrationIdentity(integrationType, Guid.NewGuid())
        );
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand(request)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldReturnEmptyFailureWithoutTasks_WhenNoOtherVideoSelectionRequested()
    {
        // Arrange
        await SetupDatabase(62543, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.SingleAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = source.PlexServerId,
            PlexLibraryId = source.PlexLibraryId,
            MediaIds = [source.Id],
            Qualities = [],
        };
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand([selection])
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldReturnZeroReportWithoutTasks_WhenSelectedVideoHasNoMediaData()
    {
        // Arrange
        await SetupDatabase(62546, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.SingleAsync(CancellationToken);
        await dbContext
            .PlexOtherVideoData.Where(x => x.PlexOtherVideoId == source.Id)
            .ExecuteDeleteAsync(CancellationToken);
        (await dbContext.PlexOtherVideoData.CountAsync(CancellationToken)).ShouldBe(0);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.OtherVideos,
            SelectionKind = null,
            PlexServerId = source.PlexServerId,
            PlexLibraryId = source.PlexLibraryId,
            MediaIds = [source.Id],
            Qualities = [],
        };

        // Act
        var preview = await Mock.Create<GetOtherVideoDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetOtherVideoDownloadPreviewCommand([selection]), CancellationToken);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand([selection])
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        preview.Value.ShouldBeEmpty();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Total.ShouldBe(0);
        result.Value.RootTaskIds.ShouldBeEmpty();
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldCancelWithoutPersisting_WhenTokenAlreadyCancelled()
    {
        // Arrange
        await SetupDatabase(62547, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.SingleAsync(CancellationToken);
        var command = new GenerateDownloadTaskOtherVideosCommand([
            new DownloadMediaDTO
            {
                Type = PlexMediaType.OtherVideos,
                SelectionKind = null,
                PlexServerId = source.PlexServerId,
                PlexLibraryId = source.PlexLibraryId,
                MediaIds = [source.Id],
                Qualities = [],
            },
        ]);
        var validation = await new GenerateDownloadTaskOtherVideosCommandValidator().ValidateAsync(
            command,
            CancellationToken
        );
        validation.IsValid.ShouldBeTrue();
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var result = await new GenerateDownloadTaskOtherVideosCommandHandler(
            Serilog.Log.Logger,
            dbContext
        ).ExecuteAsync(command, new CancellationToken(true));

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldIgnoreMovieSelection_WhenRequestIncludesOtherFamilies()
    {
        // Arrange
        await SetupDatabase(62544, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var dbContext = IDbContext;
        var source = await dbContext.PlexOtherVideos.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var movie = await dbContext.PlexMovies.OrderBy(x => x.Id).FirstAsync(CancellationToken);
        var request = new CreateDownloadTasksRequest([
            new DownloadMediaDTO
            {
                Type = PlexMediaType.Movie,
                SelectionKind = null,
                PlexServerId = movie.PlexServerId,
                PlexLibraryId = movie.PlexLibraryId,
                MediaIds = [movie.Id],
                Qualities = [],
            },
            new DownloadMediaDTO
            {
                Type = PlexMediaType.OtherVideos,
                SelectionKind = null,
                PlexServerId = source.PlexServerId,
                PlexLibraryId = source.PlexLibraryId,
                MediaIds = [source.Id],
                Qualities = [],
            },
        ]);
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand(request)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.OtherVideos.ShouldBe(1);
        var root = await dbContext.DownloadTaskOtherVideos.Include(x => x.Children).SingleAsync(CancellationToken);
        root.PlexApiRatingKey.ShouldBe(source.PlexApiRatingKey);
        root.PlexServerId.ShouldBe(source.PlexServerId);
        root.PlexLibraryId.ShouldBe(source.PlexLibraryId);
        root.Children.Single().PlexApiPartId.ShouldBe(source.MediaDataList.Single().PlexApiPartId);
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        var log = await dbContext.DownloadTaskOtherVideoFileLogs.SingleAsync(CancellationToken);
        log.DownloadTaskOtherVideoId.ShouldBe(root.Id);
        log.DownloadTaskFileId.ShouldBe(root.Children.Single().Id);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepDistinctSelectedVideosWithTheSameKey_WhenReplayingSelections(bool prequeueSibling)
    {
        // Arrange
        await SetupDatabase(62549, config =>
        {
            config.PlexOtherVideoLibraryCount = 2;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var videos = await dbContext
            .PlexOtherVideos.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        videos.Count.ShouldBe(2);
        videos[0].PlexLibraryId.ShouldNotBe(videos[1].PlexLibraryId);
        videos[0].PlexServerId.ShouldBe(videos[1].PlexServerId);
        var sharedKey = videos[0].PlexApiRatingKey;
        await dbContext.PlexOtherVideos.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.PlexApiRatingKey, sharedKey),
            CancellationToken
        );
        await dbContext.PlexOtherVideoData.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.PlexApiRatingKey, sharedKey),
            CancellationToken
        );
        var selected = await dbContext.PlexOtherVideos.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        selected.Select(x => x.Id).Distinct().Count().ShouldBe(2);
        selected.ShouldAllBe(x => x.PlexApiRatingKey == sharedKey);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        var selections = videos
            .Select(video => new DownloadMediaDTO
            {
                Type = PlexMediaType.OtherVideos,
                SelectionKind = null,
                PlexServerId = video.PlexServerId,
                PlexLibraryId = video.PlexLibraryId,
                MediaIds = [video.Id],
                Qualities = [],
            })
            .ToList();
        var sibling = new GenerateDownloadTaskOtherVideosCommand([selections[1]]);
        if (prequeueSibling)
        {
            var initial = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(sibling);
            initial.IsSuccess.ShouldBeTrue();
            initial.Errors.ShouldBeEmpty();
            initial.Value.OtherVideos.ShouldBe(1);
        }
        var command = new GenerateDownloadTaskOtherVideosCommand(selections);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var parents = await dbContext.DownloadTaskOtherVideos.Include(x => x.Children).ToListAsync(CancellationToken);
        var replay = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var siblingReplay = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(sibling);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.OtherVideos.ShouldBe(prequeueSibling ? 1 : 2);
        result.Value.Total.ShouldBe(result.Value.OtherVideos);
        result.Value.RootTaskIds.Order().ShouldBe(parents.Select(x => x.Id).Order());
        replay.IsSuccess.ShouldBeTrue();
        replay.Errors.ShouldBeEmpty();
        replay.Value.Total.ShouldBe(0);
        replay.Value.RootTaskIds.Order().ShouldBe(parents.Select(x => x.Id).Order());
        siblingReplay.IsSuccess.ShouldBeTrue();
        siblingReplay.Errors.ShouldBeEmpty();
        siblingReplay.Value.Total.ShouldBe(0);
        siblingReplay.Value.RootTaskIds.ShouldBe([parents.Single(x => x.PlexLibraryId == videos[1].PlexLibraryId).Id]);
        parents.Select(x => x.Id).Distinct().Count().ShouldBe(2);
        parents.Select(x => x.Title).Order().ShouldBe(videos.Select(x => x.Title).Order());
        parents.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Queued);
        foreach (var video in videos)
        {
            var parent = parents.Single(x => x.PlexLibraryId == video.PlexLibraryId);
            var file = parent.Children.Single();
            var sourcePart = video.MediaDataList.Single();
            (file.ParentId, file.PlexLibraryId, file.PlexApiMediaId, file.PlexApiPartId).ShouldBe(
                (parent.Id, video.PlexLibraryId, sourcePart.PlexApiMediaId, sourcePart.PlexApiPartId)
            );
        }
        var files = parents.Select(x => x.Children.Single().Id).Order().ToArray();
        (await dbContext.DownloadTaskOtherVideoFiles.Select(x => x.Id).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(files);
        (
            await dbContext
                .DownloadTaskOtherVideoFileLogs.Select(x => x.DownloadTaskFileId)
                .ToListAsync(CancellationToken)
        )
            .Order()
            .ShouldBe(files);
    }

    [Test]
    public async Task ShouldRejectWithoutPersistingStagedTasks_WhenLaterSelectionOwnershipFails()
    {
        // Arrange
        await SetupDatabase(62551, config =>
        {
            config.PlexServerCount = 2;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var videos = await dbContext.PlexOtherVideos.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        videos.Count.ShouldBe(2);
        videos[0].PlexLibraryId.ShouldNotBe(videos[1].PlexLibraryId);
        videos[0].PlexServerId.ShouldNotBe(videos[1].PlexServerId);
        var command = new GenerateDownloadTaskOtherVideosCommand([
            new DownloadMediaDTO
            {
                Type = PlexMediaType.OtherVideos,
                SelectionKind = null,
                PlexServerId = videos[0].PlexServerId,
                PlexLibraryId = videos[0].PlexLibraryId,
                MediaIds = [videos[0].Id],
                Qualities = [],
            },
            new DownloadMediaDTO
            {
                Type = PlexMediaType.OtherVideos,
                SelectionKind = null,
                PlexServerId = videos[0].PlexServerId,
                PlexLibraryId = videos[1].PlexLibraryId,
                MediaIds = [videos[1].Id],
                Qualities = [],
            },
        ]);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.ToResult().Has400BadRequestError().ShouldBeTrue();
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldRollBackNewOtherVideoTasks_WhenQueueLogInsertFails()
    {
        // Arrange
        await SetupDatabase(62552, config =>
        {
            config.PlexServerCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        var dbContext = IDbContext;
        var videos = await dbContext.PlexOtherVideos.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.OtherVideos,
            SelectionKind = null,
            PlexServerId = videos[0].PlexServerId,
            PlexLibraryId = videos[0].PlexLibraryId,
            MediaIds = [videos[0].Id, videos[1].Id],
            Qualities = [],
        };
        var initial = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand([selection with { MediaIds = [videos[0].Id] }])
        );
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.Count.ShouldBe(0);
        initial.Value.OtherVideos.ShouldBe(1);
        var existing = await dbContext.DownloadTaskOtherVideos.Include(x => x.Children).SingleAsync(CancellationToken);
        var originalFile = existing.Children.Single();
        var originalLog = await dbContext.DownloadTaskOtherVideoFileLogs.SingleAsync(CancellationToken);
        initial.Value.RootTaskIds.ShouldBe([existing.Id]);
        originalLog.DownloadTaskFileId.ShouldBe(originalFile.Id);
        var database = (ReaparrDbContext)dbContext;
        var table = database.Model.FindEntityType(typeof(DownloadTaskOtherVideoFileLog))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectOtherVideoLog BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'other video log rejected'); END;";
        await database.Database.ExecuteSqlRawAsync(sql, CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskOtherVideosCommand([selection])
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result
            .Errors.Single()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.GetBaseException()
            .Message.ShouldContain("other video log rejected");
        using var fresh = IDbContext;
        var parent = await fresh.DownloadTaskOtherVideos.SingleAsync(CancellationToken);
        var file = await fresh.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
        var log = await fresh.DownloadTaskOtherVideoFileLogs.SingleAsync(CancellationToken);
        (parent.Id, parent.PlexApiRatingKey, parent.DownloadStatus).ShouldBe(
            (existing.Id, videos[0].PlexApiRatingKey, existing.DownloadStatus)
        );
        (file.Id, file.ParentId, file.PlexApiPartId, file.DownloadStatus).ShouldBe(
            (originalFile.Id, existing.Id, originalFile.PlexApiPartId, originalFile.DownloadStatus)
        );
        (log.Id, log.DownloadTaskFileId, log.DownloadTaskOtherVideoId, log.Message).ShouldBe(
            (originalLog.Id, originalFile.Id, existing.Id, originalLog.Message)
        );
    }
}
