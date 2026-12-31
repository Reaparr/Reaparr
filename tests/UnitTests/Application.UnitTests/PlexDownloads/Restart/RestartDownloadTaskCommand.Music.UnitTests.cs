namespace Reaparr.Application.UnitTests;

public class RestartDownloadTaskCommandMusicUnitTests : BaseCommandUnitTest<RestartDownloadTaskCommand>
{
    [Test]
    [Arguments(DownloadTaskType.MusicArtist, false)]
    [Arguments(DownloadTaskType.MusicAlbum, false)]
    [Arguments(DownloadTaskType.MusicTrack, false)]
    [Arguments(DownloadTaskType.MusicTrackData, false)]
    [Arguments(DownloadTaskType.MusicArtist, true)]
    [Arguments(DownloadTaskType.MusicAlbum, true)]
    [Arguments(DownloadTaskType.MusicTrack, true)]
    [Arguments(DownloadTaskType.MusicTrackData, true)]
    public async Task ShouldRefreshSelectedOriginalMusicOrPreserveMissingSourceSettings_WhenRestarting(
        DownloadTaskType selection,
        bool sourceMissing
    )
    {
        // Arrange
        await SetupDatabase(88290, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistCount = 1;
            c.MusicAlbumCount = 1;
            c.MusicTrackCount = 1;
            c.MusicArtistDownloadTasksCount = 2;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var musicFiles = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        DownloadTaskFileBase target = musicFiles[0];
        DownloadTaskFileBase retained = musicFiles[1];
        var source = await dbContext
            .PlexMusicTrackData.Include(x => x.PlexTrack)
                .ThenInclude(x => x!.PlexAlbum)
                    .ThenInclude(x => x!.PlexArtist)
            .SingleAsync(CancellationToken);
        DownloadTaskBase node = selection switch
        {
            DownloadTaskType.MusicArtist => ((DownloadTaskMusicTrackFile)target).Parent!.Parent!.Parent!,
            DownloadTaskType.MusicAlbum => ((DownloadTaskMusicTrackFile)target).Parent!.Parent!,
            DownloadTaskType.MusicTrack => ((DownloadTaskMusicTrackFile)target).Parent!,
            _ => target,
        };
        dbContext
            .Entry(target)
            .CurrentValues.SetValues(
                new
                {
                    source.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    Title = "old.flac",
                    FileName = "old.flac",
                    DownloadStatus = DownloadStatus.Stopped,
                    DataReceived = 128L,
                    FileDataTransferred = 64L,
                    CurrentFileTransferBytesOffset = 32L,
                    Percentage = 50m,
                    HashId = "retained-hash",
                    DownloadClientType = PlexDownloadClientType.Direct,
                    AudioQuality = AudioQuality.None,
                }
            );
        target.DirectoryMeta.KeepCompletedInDownloadFolder = true;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var before = (await dbContext.GetDownloadTaskFileAsync(target.ToKey(), CancellationToken))!;
        before.DataReceived.ShouldBe(128);
        before.FileDataTransferred.ShouldBe(64);
        var retainedBefore = (await dbContext.GetDownloadTaskFileAsync(retained.ToKey(), CancellationToken))!;
        var parentKeys = new[]
        {
            ((DownloadTaskMusicTrackFile)target).Parent!.ToKey(),
            ((DownloadTaskMusicTrackFile)target).Parent!.Parent!.ToKey(),
            ((DownloadTaskMusicTrackFile)target).Parent!.Parent!.Parent!.ToKey(),
        };
        if (sourceMissing)
            await dbContext.PlexMusicTrackData.Where(x => x.Id == source.Id).ExecuteDeleteAsync(CancellationToken);
        dbContext.ClearChangeTracker();
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<StopDownloadTaskCommand>(c => c.DownloadTaskGuid == target.Id && c.DeleteFiles),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { target.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        if (!sourceMissing)
            Mock.Mock<INotificationHubService>()
                .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(node.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = (await dbContext.GetDownloadTaskFileAsync(target.ToKey(), CancellationToken))!;
        after.DownloadStatus.ShouldBe(sourceMissing ? DownloadStatus.SourceUnavailable : DownloadStatus.Queued);
        after.FileName.ShouldBe(sourceMissing ? before.FileName : source.OriginalFilename.GetFileName());
        after.FileLocationUrl.ShouldBe(sourceMissing ? before.FileLocationUrl : source.Key);
        after.DataTotal.ShouldBe(sourceMissing ? before.DataTotal : source.Size);
        after.DataReceived.ShouldBe(sourceMissing ? 128 : 0);
        after.FileDataTransferred.ShouldBe(sourceMissing ? 64 : 0);
        after.CurrentFileTransferBytesOffset.ShouldBe(sourceMissing ? 32 : 0);
        after.Percentage.ShouldBe(sourceMissing ? 50 : 0);
        after.HashId.ShouldBe("retained-hash");
        after.DownloadClientType.ShouldBe(PlexDownloadClientType.Direct);
        ((DownloadTaskMusicTrackFile)after).AudioQuality.ShouldBe(
            sourceMissing ? AudioQuality.None : source.AudioQuality
        );
        after.DirectoryMeta.DownloadRootPath.ShouldBe(before.DirectoryMeta.DownloadRootPath);
        after.DirectoryMeta.DestinationRootPath.ShouldBe(before.DirectoryMeta.DestinationRootPath);
        after.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBeTrue();
        after.PlexApiMediaId.ShouldBe(source.PlexApiMediaId);
        after.PlexApiPartId.ShouldBe(source.PlexApiPartId);
        after.ToParentKey().ShouldBe(before.ToParentKey());
        if (!sourceMissing)
        {
            var track = source.PlexTrack!;
            after.Title.ShouldBe(source.OriginalFilename.GetFileName());
            after.FullTitle.ShouldBe(
                $"{track.PlexAlbum!.PlexArtist!.Title}/{track.PlexAlbum.Title}/{track.Title}/{source.OriginalFilename.GetFileName()}"
            );
            after.DirectoryMeta.MusicArtistFolder.ShouldBe(track.PlexAlbum!.PlexArtist!.Title.SanitizeFolderName());
            after.DirectoryMeta.MusicAlbumFolder.ShouldBe(track.PlexAlbum.Title.SanitizeFolderName());
        }
        else
        {
            after.Title.ShouldBe(before.Title);
            after.FullTitle.ShouldBe(before.FullTitle);
        }
        foreach (var parentKey in parentKeys)
            (await dbContext.GetDownloadTaskAsync(parentKey, CancellationToken))!.DownloadStatus.ShouldBe(
                after.DownloadStatus
            );
        var control = (await dbContext.GetDownloadTaskFileAsync(retained.ToKey(), CancellationToken))!;
        control.FileName.ShouldBe(retainedBefore.FileName);
        control.DataReceived.ShouldBe(retainedBefore.DataReceived);
        control.DownloadStatus.ShouldBe(retainedBefore.DownloadStatus);
        Mock.Mock<INotificationHubService>()
            .Verify(
                x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks),
                sourceMissing ? Times.Never() : Times.Once()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<StopDownloadTaskCommand>(c => c.DownloadTaskGuid != target.Id),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReservePausedAlbumOutput_WhenRefreshingOneMusicFile(bool sameTrack)
    {
        // Arrange
        await SetupDatabase(88364, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistCount = 1;
            c.MusicAlbumCount = 1;
            c.MusicTrackCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = sameTrack ? 1 : 2;
            c.MusicTrackFileDownloadTasksCount = sameTrack ? 2 : 1;
        });
        using var db = IDbContext;
        var source = await db
            .PlexMusicTrackData.AsTracking()
            .Include(x => x.PlexTrack)
                .ThenInclude(x => x!.PlexAlbum)
                    .ThenInclude(x => x!.PlexArtist)
            .SingleAsync(CancellationToken);
        db.Entry(source).CurrentValues.SetValues(new { OriginalFilename = "/new/song.flac" });
        var album = source.PlexTrack!.PlexAlbum!;
        var files = await db.DownloadTaskMusicTrackFiles.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files.Count.ShouldBe(2);
        var target = files[0];
        var sibling = files[1];
        (target.ParentId == sibling.ParentId).ShouldBe(sameTrack);
        db.Entry(target)
            .CurrentValues.SetValues(
                new
                {
                    source.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    FileName = "before.flac",
                    Title = "before.flac",
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        foreach (var file in files)
        {
            db.Entry(file)
                .CurrentValues.SetValues(
                    new
                    {
                        DirectoryMeta = file.DirectoryMeta with
                        {
                            DownloadRootPath = "/downloads",
                            DestinationRootPath = "/music",
                            MusicArtistFolder = album.PlexArtist!.Title.SanitizeFolderName(),
                            MusicAlbumFolder = album.Title.SanitizeFolderName(),
                        },
                    }
                );
        }
        sibling.FileName = "song.flac";
        sibling.DownloadStatus = DownloadStatus.Paused;
        sibling.DataReceived = 513;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        var before = await db.DownloadTaskMusicTrackFiles.SingleAsync(x => x.Id == sibling.Id, CancellationToken);
        (before.DownloadFilePath, before.DestinationFilePath).ShouldBe(
            (sibling.DownloadFilePath, sibling.DestinationFilePath)
        );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(target.ToKey()), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { target.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(target.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var after = await db.DownloadTaskMusicTrackFiles.SingleAsync(x => x.Id == target.Id, CancellationToken);
        var name = $"song.part{source.PlexApiPartId}.flac";
        (after.Title, after.FileName, after.DownloadStatus).ShouldBe((name, name, DownloadStatus.Queued));
        after.FullTitle.ShouldBe($"{album.PlexArtist!.Title}/{album.Title}/{source.PlexTrack.Title}/{name}");
        (after.FileLocationUrl, after.DataTotal).ShouldBe((source.Key, source.Size));
        var retained = await db.DownloadTaskMusicTrackFiles.SingleAsync(x => x.Id == sibling.Id, CancellationToken);
        (retained.FileName, retained.DataReceived, retained.DownloadStatus).ShouldBe(
            ("song.flac", 513L, DownloadStatus.Paused)
        );
        retained.DownloadFilePath.ShouldBe(before.DownloadFilePath);
        retained.DestinationFilePath.ShouldBe(before.DestinationFilePath);
        after.DownloadDirectory.ShouldBe(retained.DownloadDirectory);
        after.DestinationDirectory.ShouldBe(retained.DestinationDirectory);
        after.DownloadFilePath.ShouldNotBe(retained.DownloadFilePath);
        after.DestinationFilePath.ShouldNotBe(retained.DestinationFilePath);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments("same-track", true)]
    [Arguments("reimport", true)]
    [Arguments("ambiguous", false)]
    [Arguments("different-quality", false)]
    [Arguments("different-album", false)]
    [Arguments("different-artist", false)]
    [Arguments("different-title", false)]
    [Arguments("multipart", false)]
    [Arguments("multipart-replacement", false)]
    [Arguments("already-queued", false)]
    public async Task ShouldRecoverOnlyUniqueCompatibleMusicSources_WhenOriginalPartDisappears(
        string scenario,
        bool recovered
    )
    {
        // Arrange
        await SetupDatabase(88360, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistCount = 1;
            c.MusicAlbumCount = 1;
            c.MusicTrackCount = scenario == "ambiguous" ? 2 : 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = scenario == "already-queued" ? 2 : 1;
            c.MusicTrackFileDownloadTasksCount = scenario == "multipart" ? 2 : 1;
        });
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMusicTrackFiles.AsTracking()
            .Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var file = files[0];
        var track = file.Parent!;
        var album = track.Parent!;
        var artist = album.Parent!;
        var sources = await dbContext
            .PlexMusicTrackData.AsTracking()
            .Include(x => x.PlexTrack)
                .ThenInclude(x => x!.PlexAlbum)
                    .ThenInclude(x => x!.PlexArtist)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        foreach (var item in sources)
            item.PlexTrack!.Title = "Kids";
        var source = sources[0];
        var sourceAlbum = source.PlexTrack!.PlexAlbum!;
        var sourceArtist = sourceAlbum.PlexArtist!;
        var oldKey = scenario == "same-track" ? source.PlexApiRatingKey : -1;
        if (scenario == "multipart-replacement")
        {
            var otherQuality =
                source.AudioQuality == AudioQuality.MP3_128Kbps ? AudioQuality.None : AudioQuality.MP3_128Kbps;
            var extra = FakeData
                .GetPlexMusicTrackMediaData(new Seed(88365))
                .RuleFor(x => x.Id, _ => 0)
                .RuleFor(x => x.PlexTrackId, _ => source.PlexTrackId)
                .RuleFor(x => x.PlexLibraryId, _ => source.PlexLibraryId)
                .RuleFor(x => x.PlexServerId, _ => source.PlexServerId)
                .RuleFor(x => x.PlexApiRatingKey, _ => source.PlexApiRatingKey)
                .RuleFor(x => x.PlexApiMediaId, _ => source.PlexApiMediaId)
                .RuleFor(x => x.PlexApiPartId, _ => source.PlexApiPartId + 1)
                .RuleFor(x => x.PartIndex, _ => source.PartIndex + 1)
                .RuleFor(x => x.AudioQuality, _ => otherQuality)
                .Generate();
            dbContext.PlexMusicTrackData.Add(extra);
        }
        if (scenario == "already-queued")
            dbContext.Entry(files[1].Parent!).CurrentValues.SetValues(new { source.PlexApiRatingKey });
        dbContext
            .Entry(artist)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiRatingKey = scenario == "different-artist" ? -2 : sourceArtist.PlexApiRatingKey,
                    sourceArtist.Title,
                }
            );
        dbContext
            .Entry(album)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiRatingKey = scenario == "different-album" ? -3 : sourceAlbum.PlexApiRatingKey,
                    sourceAlbum.Title,
                }
            );
        dbContext
            .Entry(track)
            .CurrentValues.SetValues(
                new { PlexApiRatingKey = oldKey, Title = scenario == "different-title" ? "Another song" : "Kids" }
            );
        dbContext
            .Entry(file)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiRatingKey = oldKey,
                    PlexApiMediaId = -4L,
                    PlexApiPartId = -5L,
                    DownloadStatus = DownloadStatus.Stopped,
                    FileName = "03 - Kids.flac",
                    FileLocationUrl = "/library/parts/old/file.flac",
                    DataTotal = 20001556L,
                    DataReceived = 128L,
                    AudioQuality = scenario == "different-quality" ? AudioQuality.MP3_128Kbps : source.AudioQuality,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();
        var before = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(x => x.Id == file.Id, CancellationToken);
        (before.PlexApiRatingKey, before.PlexApiMediaId, before.PlexApiPartId).ShouldBe((oldKey, -4, -5));
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        if (recovered)
            Mock.Mock<INotificationHubService>()
                .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<StopDownloadTaskCommand>(c => c.DownloadTaskGuid == file.Id && c.DeleteFiles),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { file.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(file.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
            .SingleAsync(x => x.Id == file.Id, CancellationToken);
        after.DownloadStatus.ShouldBe(recovered ? DownloadStatus.Queued : DownloadStatus.SourceUnavailable);
        after.ParentId.ShouldBe(track.Id);
        after.Parent!.PlexApiRatingKey.ShouldBe(recovered ? source.PlexApiRatingKey : oldKey);
        after.PlexApiRatingKey.ShouldBe(recovered ? source.PlexApiRatingKey : oldKey);
        after.PlexApiMediaId.ShouldBe(recovered ? source.PlexApiMediaId : before.PlexApiMediaId);
        after.PlexApiPartId.ShouldBe(recovered ? source.PlexApiPartId : before.PlexApiPartId);
        after.FileLocationUrl.ShouldBe(recovered ? source.Key : before.FileLocationUrl);
        after.FileName.ShouldBe(recovered ? source.OriginalFilename.GetFileName() : before.FileName);
        after.DataTotal.ShouldBe(recovered ? source.Size : before.DataTotal);
        after.DataReceived.ShouldBe(recovered ? 0L : before.DataReceived);
        after.AudioQuality.ShouldBe(before.AudioQuality);
        Mock.Mock<INotificationHubService>()
            .Verify(
                x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks),
                recovered ? Times.Once() : Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task ShouldNotifyOnceForCommittedMusicReplacements_WhenLaterWorkFails(
        bool failPublication,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(88361, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistCount = 1;
            c.MusicAlbumCount = 1;
            c.MusicTrackCount = 3;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 3;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var album = await db.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(album.ToKey(), CancellationToken);
        keys.Count.ShouldBe(3);
        var sources = await db.PlexMusicTrackData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var files = await db.DownloadTaskMusicTrackFiles.AsTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        for (var index = 0; index < keys.Count; index++)
        {
            var source = sources[index];
            // A replacement needs a snapshot even when no filename changed before cancellation.
            var name = cancelled ? source.OriginalFilename.GetFileName() : "old.flac";
            db.Entry(files[keys[index].Id])
                .CurrentValues.SetValues(
                    new
                    {
                        source.PlexApiRatingKey,
                        source.AudioQuality,
                        PlexApiMediaId = -1L,
                        PlexApiPartId = -1L,
                        Title = name,
                        FileName = name,
                        FileLocationUrl = $"/old/{index}",
                        DownloadStatus = failPublication || index == 0 ? DownloadStatus.Stopped : DownloadStatus.Paused,
                        DataReceived = 128L + index,
                        FileDataTransferred = 64L + index,
                        CurrentFileTransferBytesOffset = 32L + index,
                    }
                );
        }
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var stopFailure = cancelled
            ? ResultExtensions.TaskIsCancelled(nameof(StopDownloadTaskCommand))
            : Result.Fail("Second stop failed");
        var executor = Mock.Mock<ICommandExecutor>();
        foreach (var key in keys.Take(failPublication ? keys.Count : 2))
            executor
                .Setup(x => x.Send(new StopDownloadTaskCommand(key), CancellationToken))
                .ReturnsAsync(!failPublication && key == keys[1] ? stopFailure : Result.Ok())
                .Verifiable(Times.Once());
        var publicationFailure = new InvalidOperationException("Queue publication failed");
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { album.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(() => failPublication ? Task.FromException(publicationFailure) : Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act & Assert
        var command = new RestartDownloadTaskCommand(album.Id);
        if (failPublication)
        {
            var thrown = await Should.ThrowAsync<InvalidOperationException>(() => TestHandlerExecuteAsync(command));
            thrown.ShouldBeSameAs(publicationFailure);
        }
        else
        {
            var result = await TestHandlerExecuteAsync(command);
            result.ShouldBeSameAs(stopFailure);
            result.IsCancelled.ShouldBe(cancelled);
            result.Errors.Count.ShouldBe(1);
        }

        var stored = await db
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .ToDictionaryAsync(x => x.Id, CancellationToken);
        stored.Keys.Order().ShouldBe(keys.Select(x => x.Id).Order());
        for (var index = 0; index < keys.Count; index++)
        {
            var saved = stored[keys[index].Id];
            var before = files[saved.Id];
            var source = sources[index];
            var replaced = failPublication || index == 0;
            saved.ParentId.ShouldBe(before.ParentId);
            saved.PlexApiRatingKey.ShouldBe(source.PlexApiRatingKey);
            saved.AudioQuality.ShouldBe(source.AudioQuality);
            saved.DownloadStatus.ShouldBe(replaced ? DownloadStatus.Queued : DownloadStatus.Paused);
            saved.PlexApiMediaId.ShouldBe(replaced ? source.PlexApiMediaId : before.PlexApiMediaId);
            saved.PlexApiPartId.ShouldBe(replaced ? source.PlexApiPartId : before.PlexApiPartId);
            saved.FileLocationUrl.ShouldBe(replaced ? source.Key : before.FileLocationUrl);
            saved.FileName.ShouldBe(replaced ? source.OriginalFilename.GetFileName() : before.FileName);
            saved.Title.ShouldBe(saved.FileName);
            saved.DataTotal.ShouldBe(replaced ? source.Size : before.DataTotal);
            saved.DataReceived.ShouldBe(replaced ? 0L : before.DataReceived);
            saved.FileDataTransferred.ShouldBe(replaced ? 0L : before.FileDataTransferred);
            saved.CurrentFileTransferBytesOffset.ShouldBe(replaced ? 0L : before.CurrentFileTransferBytesOffset);
        }
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreserveMusicProgressAndPropagateCancellation_WhenRestartStopIsCancelled()
    {
        // Arrange
        await SetupDatabase(88350, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var file = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
        file.DownloadStatus = DownloadStatus.Paused;
        file.DataReceived = 128;
        dbContext.Entry(file).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var cancelled = Result.Try((Action)(() => throw new OperationCanceledException(CancellationToken)));
        cancelled.IsCancelled.ShouldBeTrue();
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<StopDownloadTaskCommand>(c => c.DownloadTaskGuid == file.Id && c.DeleteFiles),
                    CancellationToken
                )
            )
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(file.Id));

        // Assert
        result.ShouldBeSameAs(cancelled);
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var after = (await dbContext.GetDownloadTaskFileAsync(file.ToKey(), CancellationToken))!;
        after.DownloadStatus.ShouldBe(DownloadStatus.Paused);
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        after.DataReceived.ShouldBe(128);
        after.FileName.ShouldBe(file.FileName);
        after.FileLocationUrl.ShouldBe(file.FileLocationUrl);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.VerifyEventPublished(It.IsAny<CheckDownloadQueueEvent>, Times.Never());
    }

    [Test]
    public async Task ShouldQueueRenamedChildAndMarkMissingChildUnavailableAndNotifyOnce_WhenRestartingGroupWithMixedSources()
    {
        // Arrange
        await SetupDatabase(88362, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistCount = 1;
            c.MusicAlbumCount = 1;
            c.MusicTrackCount = 2;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 2;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMusicTrackFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var sources = await dbContext.PlexMusicTrackData.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var album = await dbContext.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        var renamed = files[0];
        var missing = files[1];
        dbContext
            .Entry(renamed)
            .CurrentValues.SetValues(
                new
                {
                    sources[0].PlexApiRatingKey,
                    sources[0].PlexApiMediaId,
                    sources[0].PlexApiPartId,
                    Title = "old.flac",
                    FileName = "old.flac",
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        dbContext
            .Entry(missing)
            .CurrentValues.SetValues(
                new
                {
                    sources[1].PlexApiRatingKey,
                    sources[1].PlexApiMediaId,
                    sources[1].PlexApiPartId,
                    Title = "still-missing.flac",
                    FileName = "still-missing.flac",
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexMusicTrackData.Where(x => x.Id == sources[1].Id).ExecuteDeleteAsync(CancellationToken);
        dbContext.ClearChangeTracker();
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        foreach (var file in files)
            Mock.Mock<ICommandExecutor>()
                .Setup(x => x.Send(new StopDownloadTaskCommand(file.ToKey()), CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackDownloadFailedAsync(
                    missing.Id,
                    DownloadTaskType.MusicTrackData,
                    DownloadStatus.SourceUnavailable
                )
            )
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { album.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(album.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var afterRenamed = (await dbContext.GetDownloadTaskFileAsync(renamed.ToKey(), CancellationToken))!;
        afterRenamed.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        afterRenamed.FileName.ShouldBe(sources[0].OriginalFilename.GetFileName());
        var afterMissing = (await dbContext.GetDownloadTaskFileAsync(missing.ToKey(), CancellationToken))!;
        afterMissing.DownloadStatus.ShouldBe(DownloadStatus.SourceUnavailable);
        afterMissing.FileName.ShouldBe("still-missing.flac");
        afterMissing.PlexApiRatingKey.ShouldBe(sources[1].PlexApiRatingKey);
        (await dbContext.GetDownloadStatusAsync(renamed.ToParentKey())).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(missing.ToParentKey())).ShouldBe(DownloadStatus.SourceUnavailable);
        (await dbContext.GetDownloadStatusAsync(album.ToKey())).ShouldBe(DownloadStatus.SourceUnavailable);
        (await dbContext.GetDownloadStatusAsync(album.ToParentKey())).ShouldBe(DownloadStatus.SourceUnavailable);
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }
}
