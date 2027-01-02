using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class GenerateDownloadTaskMusicTracksCommandUnitTests
    : BaseCommandUnitTest<GenerateDownloadTaskMusicTracksCommand>
{
    [Test]
    public async Task ShouldCreateMissingHierarchyAndEverySelectedPartWithLog_WhenTrackIsSelected()
    {
        // Arrange
        await SetupDatabase(62605, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var track = await dbContext
            .PlexMusicTracks.Include(x => x.PlexAlbum)
                .ThenInclude(x => x!.PlexArtist)
            .Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var original = track.MediaDataList.Single();
        var secondPart = FakeData
            .GetPlexMusicTrackMediaData(new Seed(62606))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexTrackId, _ => track.Id)
            .RuleFor(x => x.PlexServerId, _ => track.PlexServerId)
            .RuleFor(x => x.PlexLibraryId, _ => track.PlexLibraryId)
            .RuleFor(x => x.PlexApiRatingKey, _ => track.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => original.PlexApiMediaId)
            .RuleFor(x => x.PartIndex, _ => original.PartIndex + 1)
            .RuleFor(x => x.OriginalFilename, _ => "/second/song.flac")
            .Generate();
        await dbContext.PlexMusicTrackData.ExecuteUpdateAsync(
            x => x.SetProperty(t => t.OriginalFilename, "/first/song.flac"),
            CancellationToken
        );
        dbContext.PlexMusicTrackData.Add(secondPart);
        await dbContext.SaveChangesAsync(CancellationToken);
        (
            await dbContext
                .PlexMusicTrackData.Where(x => x.PlexTrackId == track.Id)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe([original.Id, secondPart.Id]);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = track.PlexServerId,
            PlexLibraryId = track.PlexLibraryId,
            MediaIds = [track.Id],
            Qualities = [],
            KeepCompletedInDownloadFolder = true,
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(new CreateDownloadTasksRequest([selection], 9, "/music"))
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (result.Value.MusicTracks, result.Value.Total).ShouldBe((1, 1));
        var artistTask = await dbContext
            .DownloadTaskMusicArtists.Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .SingleAsync(CancellationToken);
        result.Value.RootTaskIds.ShouldBe([artistTask.Id]);
        var albumTask = artistTask.Children.Single();
        var trackTask = albumTask.Children.Single();
        trackTask.PlexApiRatingKey.ShouldBe(track.PlexApiRatingKey);
        trackTask.Children.Select(x => x.DownloadFilePath).Distinct().Count().ShouldBe(2);
        trackTask.Children.Select(x => x.DestinationFilePath).Distinct().Count().ShouldBe(2);
        foreach (var file in trackTask.Children)
        {
            var name = $"song.part{file.PlexApiPartId}.flac";
            (file.Title, file.FileName, file.FullTitle).ShouldBe((name, name, $"{trackTask.FullTitle}/{name}"));
        }
        trackTask
            .Children.Select(x => (x.PlexApiMediaId, x.PlexApiPartId))
            .OrderBy(x => x.PlexApiPartId)
            .ShouldBe(
                new[] { original, secondPart }
                    .Select(x => (x.PlexApiMediaId, x.PlexApiPartId))
                    .OrderBy(x => x.PlexApiPartId)
            );
        trackTask.Children.ShouldAllBe(x =>
            x.DestinationFolderPathId == 9
            && x.DirectoryMeta.DestinationRootPath == "/music"
            && x.DirectoryMeta.DestinationSource == DownloadDestinationSource.Custom
            && x.DirectoryMeta.KeepCompletedInDownloadFolder
        );
        var logs = await dbContext
            .DownloadTaskTrackFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskTrackId, x.DownloadTaskAlbumId, x.DownloadTaskArtistId))
            .ShouldBe(
                trackTask.Children.OrderBy(x => x.Id).Select(x => (x.Id, trackTask.Id, albumTask.Id, artistTask.Id))
            );
    }

    [Test]
    public async Task ShouldRollBackDirectTrackHierarchy_WhenQueueLogInsertFails()
    {
        // Arrange
        await SetupDatabase(62626, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var track = await db.PlexMusicTracks.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var part = track.MediaDataList.Single();
        (await db.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
        var table = db.Model.FindEntityType(typeof(DownloadTaskTrackFileLog))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectTrackLog BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'track log rejected'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = track.PlexServerId,
            PlexLibraryId = track.PlexLibraryId,
            MediaIds = [track.Id],
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand([selection])
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result
            .Errors.Single()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.GetBaseException()
            .Message.ShouldContain("track log rejected");
        using var after = IDbContext;
        (await after.PlexMusicTrackData.SingleAsync(CancellationToken)).Id.ShouldBe(part.Id);
        (await after.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicAlbums.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicTracks.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicTrackFiles.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTrackFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldUseRequestedOriginalAndSkipDuplicateAtNewDestination_WhenTrackAlreadyExists()
    {
        // Arrange
        await SetupDatabase(62607, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var track = await dbContext
            .PlexMusicTracks.Include(x => x.PlexAlbum)
                .ThenInclude(x => x!.PlexArtist)
            .Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var original = track.MediaDataList.Single();
        var alternate = FakeData
            .GetPlexMusicTrackMediaData(new Seed(62608))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexTrackId, _ => track.Id)
            .RuleFor(x => x.PlexServerId, _ => track.PlexServerId)
            .RuleFor(x => x.PlexLibraryId, _ => track.PlexLibraryId)
            .RuleFor(x => x.PlexApiRatingKey, _ => track.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => original.PlexApiMediaId + 1)
            .Generate();
        dbContext.PlexMusicTrackData.Add(alternate);
        await dbContext.SaveChangesAsync(CancellationToken);
        (
            await dbContext
                .PlexMusicTrackData.Where(x => x.PlexTrackId == track.Id)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe([original.Id, alternate.Id]);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = track.PlexServerId,
            PlexLibraryId = track.PlexLibraryId,
            MediaIds = [track.Id],
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaId = track.Id,
                    DataId = alternate.Id,
                    MediaDataType = PlexMediaType.MusicTrack,
                    VideoQuality = VideoQuality.Unknown,
                },
            ],
        };
        var first = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(
                new CreateDownloadTasksRequest([selection], customDestinationFolderPath: "/one")
            )
        );
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        first.Value.MusicTracks.ShouldBe(1);
        var firstArtist = await dbContext.DownloadTaskMusicArtists.SingleAsync(CancellationToken);
        first.Value.RootTaskIds.ShouldBe([firstArtist.Id]);

        // Act
        var repeated = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(
                new CreateDownloadTasksRequest([selection], customDestinationFolderPath: "/two")
            )
        );

        // Assert
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.Count.ShouldBe(0);
        repeated.Value.ShouldBe(new DownloadTaskCreationReport());
        repeated.Value.RootTaskIds.ShouldBeEmpty();
        var files = await dbContext.DownloadTaskMusicTrackFiles.ToListAsync(CancellationToken);
        files.Count.ShouldBe(1);
        files.Single().PlexApiMediaId.ShouldBe(alternate.PlexApiMediaId);
        files.Single().DirectoryMeta.DestinationRootPath.ShouldBe("/one");
        (
            await dbContext.DownloadTaskTrackFileLogs.Select(x => x.DownloadTaskFileId).ToListAsync(CancellationToken)
        ).ShouldBe([files.Single().Id]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldHonorFirstSelectorAndLocalFallback_WhenSelectorMediaDataTypeDiffers(
        bool firstDataIdFromAnotherTrack
    )
    {
        // Arrange
        await SetupDatabase(62615, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var tracks = await dbContext
            .PlexMusicTracks.Include(x => x.PlexAlbum)
                .ThenInclude(x => x!.PlexArtist)
            .Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = tracks[0];
        var control = tracks[1];
        target.Id.ShouldNotBe(control.Id);
        var automatic = target.MediaDataList.Single();
        var foreignOriginal = control.MediaDataList.Single();
        var requested = FakeData
            .GetPlexMusicTrackMediaData(new Seed(62616))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexTrackId, _ => target.Id)
            .RuleFor(x => x.PlexServerId, _ => target.PlexServerId)
            .RuleFor(x => x.PlexLibraryId, _ => target.PlexLibraryId)
            .RuleFor(x => x.PlexApiRatingKey, _ => target.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => automatic.PlexApiMediaId + 1)
            .RuleFor(x => x.VideoQuality, _ => VideoQuality.Unknown)
            .Generate();
        dbContext.PlexMusicTrackData.Add(requested);
        await dbContext.SaveChangesAsync(CancellationToken);
        foreignOriginal.PlexTrackId.ShouldBe(control.Id);
        (await dbContext.DownloadTaskMusicTrackFiles.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBeEmpty();
        var expected = firstDataIdFromAnotherTrack ? automatic : requested;
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = target.PlexServerId,
            PlexLibraryId = target.PlexLibraryId,
            MediaIds = [target.Id],
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaId = control.Id,
                    DataId = automatic.Id,
                    MediaDataType = PlexMediaType.MusicTrack,
                    VideoQuality = VideoQuality.Unknown,
                },
                new PlexMediaQualityDTO
                {
                    MediaId = target.Id,
                    DataId = firstDataIdFromAnotherTrack ? foreignOriginal.Id : requested.Id,
                    MediaDataType = PlexMediaType.MusicArtist,
                    VideoQuality = VideoQuality.Unknown,
                },
                new PlexMediaQualityDTO
                {
                    MediaId = target.Id,
                    DataId = firstDataIdFromAnotherTrack ? requested.Id : automatic.Id,
                    MediaDataType = PlexMediaType.MusicTrack,
                    VideoQuality = VideoQuality.Unknown,
                },
            ],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(new CreateDownloadTasksRequest([selection]))
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.MusicTracks.ShouldBe(1);
        var artistTask = await dbContext
            .DownloadTaskMusicArtists.Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .SingleAsync(CancellationToken);
        result.Value.RootTaskIds.ShouldBe([artistTask.Id]);
        artistTask.PlexApiRatingKey.ShouldBe(target.PlexAlbum!.PlexArtist!.PlexApiRatingKey);
        var albumTask = artistTask.Children.Single();
        albumTask.PlexApiRatingKey.ShouldBe(target.PlexAlbum.PlexApiRatingKey);
        var trackTask = albumTask.Children.Single();
        trackTask.PlexApiRatingKey.ShouldBe(target.PlexApiRatingKey);
        var file = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
        trackTask.Children.Select(x => x.Id).ShouldBe([file.Id]);
        (
            file.ParentId,
            file.PlexServerId,
            file.PlexLibraryId,
            file.PlexApiRatingKey,
            file.PlexApiMediaId,
            file.PlexApiPartId
        ).ShouldBe(
            (
                trackTask.Id,
                target.PlexServerId,
                target.PlexLibraryId,
                target.PlexApiRatingKey,
                expected.PlexApiMediaId,
                expected.PlexApiPartId
            )
        );
        file.FileLocationUrl.ShouldBe(expected.Key);
        file.DataTotal.ShouldBe(expected.Size);
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var logs = await dbContext.DownloadTaskTrackFileLogs.ToListAsync(CancellationToken);
        logs.Select(x =>
                (x.DownloadTaskFileId, x.DownloadTaskTrackId, x.DownloadTaskAlbumId, x.DownloadTaskArtistId, x.Status)
            )
            .ShouldBe([(file.Id, trackTask.Id, albumTask.Id, artistTask.Id, DownloadStatus.Queued)]);
    }

    [Test]
    public async Task ShouldPreservePerTrackPlacementAndFirstQuality_WhenDirectSelectionsOverlapByTrack()
    {
        // Arrange
        await SetupDatabase(62617, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var tracks = await dbContext
            .PlexMusicTracks.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = tracks[0];
        var sibling = tracks[1];
        var siblingOriginal = sibling.MediaDataList.Single();
        var siblingAlternate = FakeData
            .GetPlexMusicTrackMediaData(new Seed(62618))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexTrackId, _ => sibling.Id)
            .RuleFor(x => x.PlexServerId, _ => sibling.PlexServerId)
            .RuleFor(x => x.PlexLibraryId, _ => sibling.PlexLibraryId)
            .RuleFor(x => x.PlexApiRatingKey, _ => sibling.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => siblingOriginal.PlexApiMediaId + 1)
            .Generate();
        dbContext.PlexMusicTrackData.Add(siblingAlternate);
        await dbContext.SaveChangesAsync(CancellationToken);

        var selections = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.MusicTrack,
                SelectionKind = null,
                PlexServerId = target.PlexServerId,
                PlexLibraryId = target.PlexLibraryId,
                MediaIds = [target.Id],
                Qualities = [],
                KeepCompletedInDownloadFolder = false,
            },
            new()
            {
                Type = PlexMediaType.MusicTrack,
                SelectionKind = null,
                PlexServerId = sibling.PlexServerId,
                PlexLibraryId = sibling.PlexLibraryId,
                MediaIds = [sibling.Id],
                Qualities =
                [
                    new PlexMediaQualityDTO
                    {
                        MediaId = sibling.Id,
                        DataId = siblingAlternate.Id,
                        MediaDataType = PlexMediaType.MusicTrack,
                        VideoQuality = VideoQuality.Unknown,
                    },
                ],
                KeepCompletedInDownloadFolder = false,
            },
            new()
            {
                Type = PlexMediaType.MusicTrack,
                SelectionKind = null,
                PlexServerId = sibling.PlexServerId,
                PlexLibraryId = sibling.PlexLibraryId,
                MediaIds = [sibling.Id],
                Qualities =
                [
                    new PlexMediaQualityDTO
                    {
                        MediaId = sibling.Id,
                        DataId = siblingOriginal.Id,
                        MediaDataType = PlexMediaType.MusicTrack,
                        VideoQuality = VideoQuality.Unknown,
                    },
                ],
                KeepCompletedInDownloadFolder = true,
            },
        };
        // The first selection does not own the sibling's selector.
        selections[0].Qualities.Add(selections[2].Qualities.Single());
        var request = new CreateDownloadTasksRequest(selections, customDestinationFolderPath: "/direct");

        // Act
        var preview = await Mock.Create<GetMusicDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetMusicDownloadPreviewCommand(selections), CancellationToken);
        var first = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(request)
        );
        var repeated = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(request)
        );

        // Assert
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        first.Value.MusicTracks.ShouldBe(2);
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var expected = new[] { target.MediaDataList.Single(), siblingAlternate };
        preview
            .Value.Single()
            .Children.Single()
            .Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Qualities.Single().DataId, x.Size))
            .ShouldBe(expected.Select(x => (x.PlexTrackId, x.Id, x.Size)));
        var rootId = await dbContext.DownloadTaskMusicArtists.Select(x => x.Id).SingleAsync(CancellationToken);
        first.Value.RootTaskIds.ShouldBe([rootId]);
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.Count.ShouldBe(0);
        repeated.Value.RootTaskIds.ShouldBeEmpty();
        repeated.Value.ShouldBe(new DownloadTaskCreationReport());

        var files = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
            .OrderBy(x => x.PlexApiRatingKey)
            .ThenBy(x => x.PlexApiPartId)
            .ToListAsync(CancellationToken);
        files
            .Select(x =>
                (
                    x.Parent!.PlexApiRatingKey,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.DirectoryMeta.KeepCompletedInDownloadFolder
                )
            )
            .ShouldBe(
                new[]
                {
                    (
                        target.PlexApiRatingKey,
                        target.MediaDataList.Single().PlexApiMediaId,
                        target.MediaDataList.Single().PlexApiPartId,
                        false
                    ),
                    (sibling.PlexApiRatingKey, siblingAlternate.PlexApiMediaId, siblingAlternate.PlexApiPartId, true),
                }
                    .OrderBy(x => x.Item1)
                    .ThenBy(x => x.Item3)
            );
        files.Count.ShouldBe(2);
        files
            .Select(x => (x.FileLocationUrl, x.DataTotal))
            .ShouldBe(expected.Select(x => (x.Key, x.Size)), ignoreOrder: true);
        var logs = await dbContext.DownloadTaskTrackFileLogs.ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskTrackId, x.DownloadTaskArtistId, x.Status))
            .ShouldBe(files.Select(x => (x.Id, x.ParentId, rootId, DownloadStatus.Queued)), ignoreOrder: true);
    }

    [Test]
    public async Task ShouldFallBackToAutomaticOriginal_WhenRequestedDataIdIsMissing()
    {
        // Arrange
        await SetupDatabase(62611, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var track = await IDbContext.PlexMusicTracks.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var automatic = track.MediaDataList.PickMediaQuality()!;
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = track.PlexServerId,
            PlexLibraryId = track.PlexLibraryId,
            MediaIds = [track.Id],
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaId = track.Id,
                    DataId = int.MaxValue,
                    MediaDataType = PlexMediaType.MusicTrack,
                    VideoQuality = VideoQuality.Unknown,
                },
            ],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(new CreateDownloadTasksRequest([selection]))
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.MusicTracks.ShouldBe(1);
        var rootId = await IDbContext.DownloadTaskMusicArtists.Select(x => x.Id).SingleAsync(CancellationToken);
        result.Value.RootTaskIds.ShouldBe([rootId]);
        (await IDbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken)).PlexApiMediaId.ShouldBe(
            automatic.PlexApiMediaId
        );
    }

    [Test]
    public async Task ShouldRejectTrackFromAnotherLibraryWithoutCreatingHierarchy_WhenOwnershipMismatches()
    {
        // Arrange
        await SetupDatabase(62609, config =>
        {
            config.PlexMusicLibraryCount = 2;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var tracks = await IDbContext.PlexMusicTracks.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = tracks[0].PlexServerId,
            PlexLibraryId = tracks[1].PlexLibraryId,
            MediaIds = [tracks[0].Id],
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicTracksCommand(new CreateDownloadTasksRequest([selection]))
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await IDbContext.DownloadTaskMusicArtists.CountAsync(CancellationToken)).ShouldBe(0);
        (await IDbContext.DownloadTaskMusicTrackFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await IDbContext.DownloadTaskTrackFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
    }
}
