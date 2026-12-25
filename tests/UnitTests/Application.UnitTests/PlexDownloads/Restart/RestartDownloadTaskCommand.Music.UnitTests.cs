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
                    CancellationToken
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
    [Arguments("same-track", true)]
    [Arguments("reimport", true)]
    [Arguments("ambiguous", false)]
    [Arguments("different-quality", false)]
    [Arguments("different-album", false)]
    [Arguments("different-artist", false)]
    [Arguments("different-title", false)]
    [Arguments("multipart", false)]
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
                    CancellationToken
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
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotifyOnceForCommittedMusicReplacements_WhenLaterWorkFails(bool failPublication)
    {
        await SetupDatabase(88361, c =>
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
        var db = IDbContext;
        var album = await db.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(album.ToKey(), CancellationToken);
        keys.Count.ShouldBe(2);
        var sources = await db.PlexMusicTrackData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var files = await db.DownloadTaskMusicTrackFiles.AsTracking().ToDictionaryAsync(x => x.Id, CancellationToken);
        for (var index = 0; index < keys.Count; index++)
        {
            var source = sources[index];
            db.Entry(files[keys[index].Id])
                .CurrentValues.SetValues(
                    new
                    {
                        source.PlexApiRatingKey,
                        source.AudioQuality,
                        PlexApiMediaId = -1L,
                        PlexApiPartId = -1L,
                        FileName = "old.flac",
                    }
                );
        }
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var stopFailure = Result.Fail("Second stop failed");
        foreach (var key in keys)
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(It.Is<StopDownloadTaskCommand>(c => c.DownloadTaskGuid == key.Id), CancellationToken)
                )
                .ReturnsAsync(!failPublication && key == keys[1] ? stopFailure : Result.Ok())
                .Verifiable(Times.Once());
        var publicationFailure = new InvalidOperationException("Queue publication failed");
        if (failPublication)
            Mock.Mock<IEventPublisher>()
                .Setup(x => x.PublishAsync(It.IsAny<CheckDownloadQueueEvent>(), CancellationToken))
                .ThrowsAsync(publicationFailure)
                .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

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
            Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        }

        var stored = await db.DownloadTaskMusicTrackFiles.ToDictionaryAsync(x => x.Id, CancellationToken);
        stored[keys[0].Id].FileName.ShouldBe(sources[0].OriginalFilename.GetFileName());
        stored[keys[1].Id].FileName.ShouldBe(failPublication ? sources[1].OriginalFilename.GetFileName() : "old.flac");
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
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
                    CancellationToken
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
