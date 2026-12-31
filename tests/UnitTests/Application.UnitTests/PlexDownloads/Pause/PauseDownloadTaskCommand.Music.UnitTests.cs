namespace Reaparr.Application.UnitTests;

public class PauseDownloadTaskCommandMusicUnitTests : BaseCommandUnitTest<PauseDownloadTaskCommand>
{
    [Test]
    [Arguments(DownloadTaskType.MusicArtist, false, DownloadStatus.Downloading)]
    [Arguments(DownloadTaskType.MusicAlbum, false, DownloadStatus.Downloading)]
    [Arguments(DownloadTaskType.MusicTrack, false, DownloadStatus.Downloading)]
    [Arguments(DownloadTaskType.MusicTrackData, false, DownloadStatus.Downloading)]
    [Arguments(DownloadTaskType.MusicArtist, true, DownloadStatus.Moving)]
    [Arguments(DownloadTaskType.MusicAlbum, true, DownloadStatus.Moving)]
    [Arguments(DownloadTaskType.MusicTrack, true, DownloadStatus.Moving)]
    [Arguments(DownloadTaskType.MusicTrackData, true, DownloadStatus.DownloadFinished)]
    [Arguments(DownloadTaskType.MusicTrackData, false, DownloadStatus.MoveFinished)]
    [Arguments(DownloadTaskType.MusicTrackData, true, DownloadStatus.Completed)]
    public async Task ShouldPauseSelectedMusicByPhase_WhenPausing(
        DownloadTaskType selection,
        bool autoPause,
        DownloadStatus before
    )
    {
        // Arrange
        await SetupDatabase(88210, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 2;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
                    .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.FullTitle)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(2);
        var target = files[0];
        var sibling = files[1];
        await dbContext
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == target.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DataReceived, 128L).SetProperty(x => x.FileDataTransferred, 64L),
                CancellationToken
            );
        await dbContext
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == sibling.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DataReceived, 256L).SetProperty(x => x.FileDataTransferred, 32L),
                CancellationToken
            );
        await dbContext.SetDownloadStatus(target.ToKey(), before);

        var nodeKey = selection switch
        {
            DownloadTaskType.MusicArtist => target.Parent!.Parent!.Parent!.ToKey(),
            DownloadTaskType.MusicAlbum => target.Parent!.Parent!.ToKey(),
            DownloadTaskType.MusicTrack => target.Parent!.ToKey(),
            _ => target.ToKey(),
        };
        (await dbContext.GetDownloadableChildTaskKeys(nodeKey, CancellationToken)).ShouldBe([target.ToKey()]);
        var expected = before switch
        {
            DownloadStatus.Completed => DownloadStatus.Completed,
            DownloadStatus.MoveFinished => DownloadStatus.MoveFinished,
            DownloadStatus.Moving or DownloadStatus.DownloadFinished => autoPause
                ? DownloadStatus.AutoMovePaused
                : DownloadStatus.MovePaused,
            _ => autoPause ? DownloadStatus.AutoPaused : DownloadStatus.Paused,
        };
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        if (before == DownloadStatus.Downloading)
        {
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.IsDownloading(target.ToKey(), CancellationToken))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.StopDownloadTaskJob(target.ToKey(), CancellationToken, true, true))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        if (before is DownloadStatus.Moving or DownloadStatus.DownloadFinished)
        {
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.IsDownloadFileMoving(target.ToKey(), CancellationToken))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.StopMoveDownloadFileJob(target.ToKey(), CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(nodeKey.Id, autoPause));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = (await dbContext.GetDownloadTaskFileAsync(target.ToKey(), CancellationToken))!;
        after.DownloadStatus.ShouldBe(expected);
        after.DataReceived.ShouldBe(128);
        after.FileDataTransferred.ShouldBe(64);
        var siblingAfter = (await dbContext.GetDownloadTaskFileAsync(sibling.ToKey(), CancellationToken))!;
        siblingAfter.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        siblingAfter.DataReceived.ShouldBe(256);
        siblingAfter.FileDataTransferred.ShouldBe(32);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPropagateRejectedMoveStop_WhenPausingMusic()
    {
        // Arrange
        await SetupDatabase(88320, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var file = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
        file.DownloadStatus = DownloadStatus.Moving;
        file.DataReceived = 128;
        file.FileDataTransferred = 64;
        dbContext.Entry(file).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var stopResult = Result.Fail(new Error("move stop rejected"));

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(file.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(file.ToKey(), CancellationToken))
            .ReturnsAsync(stopResult)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.Id, AutoPause: true));

        // Assert
        result.ShouldBeSameAs(stopResult);
        result.IsFailed.ShouldBeTrue();
        var after = (await dbContext.GetDownloadTaskFileAsync(file.ToKey(), CancellationToken))!;
        after.DownloadStatus.ShouldBe(DownloadStatus.Moving);
        after.DataReceived.ShouldBe(128);
        after.FileDataTransferred.ShouldBe(64);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPauseWaitingTracksBeforeInterruptingActiveMove_WhenAlbumStopFailsOrIsCancelled(
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(88326, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 4;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var album = await db.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(album.ToKey(), CancellationToken);
        keys.Count.ShouldBe(4);
        var downloading = keys[0];
        var moving = keys[1];
        var waiting = keys[2];
        var queued = keys[3];
        await db.SetDownloadStatus(downloading, DownloadStatus.Downloading);
        await db.SetDownloadStatus(moving, DownloadStatus.Moving);
        await db.SetDownloadStatus(waiting, DownloadStatus.DownloadFinished);
        await db.SetDownloadStatus(queued, DownloadStatus.Queued);
        await db
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == moving.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.FileDataTransferred, 64L).SetProperty(x => x.FileTransferSpeed, 128),
                CancellationToken
            );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var downloadFailure = new Error("Download still running");
        var moveFailure = cancelled ? ResultExtensions.TaskIsCancelled("move") : Result.Fail("Move still running");
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads
            .Setup(x => x.IsDownloading(downloading, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        downloads.Setup(x => x.IsDownloading(queued, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(downloading, CancellationToken, true, true))
            .ReturnsAsync(Result.Fail(downloadFailure))
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.IsDownloadFileMoving(moving, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        moves
            .Setup(x => x.StopMoveDownloadFileJob(moving, CancellationToken))
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.MovePaused);
                return moveFailure;
            })
            .Verifiable(Times.Once());
        moves
            .Setup(x => x.IsDownloadFileMoving(waiting, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(album.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldBe([downloadFailure, moveFailure.Errors.Single()]);
        (await db.GetDownloadStatusAsync(downloading)).ShouldBe(DownloadStatus.Downloading);
        (await db.GetDownloadStatusAsync(queued)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.MovePaused);
        var active = await db
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .SingleAsync(x => x.Id == moving.Id, CancellationToken);
        active.DownloadStatus.ShouldBe(DownloadStatus.Moving);
        active.FileDataTransferred.ShouldBe(64L);
        active.FileTransferSpeed.ShouldBe(128);
        downloads.Verify();
        moves.Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    public async Task ShouldPreserveUnconfirmedTracksAndPauseSiblings_WhenQuartzThrowsDuringAlbumPause()
    {
        // Arrange
        await SetupDatabase(88327, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 5;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var album = await db.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        var keys = await db.GetDownloadableChildTaskKeys(album.ToKey(), CancellationToken);
        var unknown = keys[0];
        var active = keys[1];
        var queued = keys[2];
        var moving = keys[3];
        var waiting = keys[4];
        await db.SetDownloadStatus(unknown, DownloadStatus.Downloading);
        await db.SetDownloadStatus(active, DownloadStatus.Downloading);
        await db.SetDownloadStatus(queued, DownloadStatus.Queued);
        await db.SetDownloadStatus(moving, DownloadStatus.Moving);
        await db.SetDownloadStatus(waiting, DownloadStatus.DownloadFinished);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var lookupFailure = new Quartz.SchedulerException("lookup failed");
        var downloadFailure = new Quartz.SchedulerException("interrupt failed");
        var moveFailure = new Quartz.SchedulerException("move interrupt failed");
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads.Setup(x => x.IsDownloading(unknown, CancellationToken)).ThrowsAsync(lookupFailure);
        downloads.Setup(x => x.IsDownloading(active, CancellationToken)).ReturnsAsync(true);
        downloads.Setup(x => x.IsDownloading(queued, CancellationToken)).ReturnsAsync(false);
        downloads.Setup(x => x.StopDownloadTaskJob(active, CancellationToken, true, true)).ThrowsAsync(downloadFailure);
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.IsDownloadFileMoving(moving, CancellationToken)).ReturnsAsync(true);
        moves.Setup(x => x.StopMoveDownloadFileJob(moving, CancellationToken)).ThrowsAsync(moveFailure);
        moves.Setup(x => x.IsDownloadFileMoving(waiting, CancellationToken)).ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(album.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result
            .Errors.Select(x => x.ShouldBeOfType<ExceptionalError>().Exception)
            .ShouldBe([lookupFailure, downloadFailure, moveFailure]);
        (await db.GetDownloadStatusAsync(unknown)).ShouldBe(DownloadStatus.Downloading);
        (await db.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.Downloading);
        (await db.GetDownloadStatusAsync(queued)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(moving)).ShouldBe(DownloadStatus.Moving);
        (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.MovePaused);
        downloads.Verify(
            x => x.StopDownloadTaskJob(unknown, It.IsAny<CancellationToken>(), true, It.IsAny<bool>()),
            Times.Never()
        );
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    public async Task ShouldPauseQueuedSiblingTracksBeforeStoppingDownloadingTrack_WhenPausingMusicAlbum()
    {
        // Arrange
        await SetupDatabase(88325, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 2;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(2);

        var albumKey = files[0].Parent!.Parent!.ToKey();
        var childKeys = await dbContext.GetDownloadableChildTaskKeys(albumKey, CancellationToken);
        childKeys.Count.ShouldBe(2);

        var downloadingFile = files.Single(x => x.Id == childKeys[0].Id);
        var queuedFile = files.Single(x => x.Id == childKeys[1].Id);
        await dbContext.SetDownloadStatus(downloadingFile.ToKey(), DownloadStatus.Downloading);
        await dbContext.SetDownloadStatus(queuedFile.ToKey(), DownloadStatus.Queued);

        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());

        DownloadStatus? queuedStatusWhenStopRan = null;
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(downloadingFile.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(queuedFile.ToKey(), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(downloadingFile.ToKey(), CancellationToken, true, true))
            .Returns(async () =>
            {
                queuedStatusWhenStopRan = await dbContext.GetDownloadStatusAsync(queuedFile.ToKey());
                return Result.Ok();
            })
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(albumKey.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        queuedStatusWhenStopRan.ShouldBe(DownloadStatus.Paused);
        (await dbContext.GetDownloadStatusAsync(downloadingFile.ToKey())).ShouldBe(DownloadStatus.Paused);
        (await dbContext.GetDownloadStatusAsync(queuedFile.ToKey())).ShouldBe(DownloadStatus.Paused);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
    }

    [Test]
    public async Task ShouldPauseOnlySelectedMusicAlbumAndPreserveTerminalManualAndSiblingTracks_WhenAutoPausing()
    {
        // Arrange
        await SetupDatabase(88328, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 2;
            c.MusicTrackDownloadTasksCount = 6;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var albums = await db
            .DownloadTaskMusicAlbums.AsNoTracking()
            .OrderBy(x => x.FullTitle)
            .ToListAsync(CancellationToken);
        albums.Count.ShouldBe(2);
        var album = albums[0];
        var siblingAlbum = albums[1];
        var keys = await db.GetDownloadableChildTaskKeys(album.ToKey(), CancellationToken);
        var siblingKeys = await db.GetDownloadableChildTaskKeys(siblingAlbum.ToKey(), CancellationToken);
        keys.Count.ShouldBe(6);
        siblingKeys.Count.ShouldBe(6);
        var downloading = keys[0];
        var queued = keys[1];
        var manualPaused = keys[2];
        var manualMovePaused = keys[3];
        var completed = keys[4];
        var moveFinished = keys[5];
        var siblingActive = siblingKeys[0];
        await db.SetDownloadStatus(downloading, DownloadStatus.Downloading);
        await db.SetDownloadStatus(queued, DownloadStatus.Queued);
        await db.SetDownloadStatus(manualPaused, DownloadStatus.Paused);
        await db.SetDownloadStatus(manualMovePaused, DownloadStatus.MovePaused);
        await db.SetDownloadStatus(completed, DownloadStatus.Completed);
        await db.SetDownloadStatus(moveFinished, DownloadStatus.MoveFinished);
        await db.SetDownloadStatus(siblingActive, DownloadStatus.Downloading);
        await db
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == manualMovePaused.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DataReceived, 500L)
                        .SetProperty(x => x.FileDataTransferred, 250L)
                        .SetProperty(x => x.CurrentFileTransferBytesOffset, 250L)
                        .SetProperty(x => x.FileTransferSpeed, 77),
                CancellationToken
            );
        await db
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == queued.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DataReceived, 64L), CancellationToken);
        var siblingIds = siblingKeys.Select(x => x.Id).ToList();
        var siblingBefore = await db
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .Where(x => siblingIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.DownloadStatus,
                x.DataReceived,
                x.FileDataTransferred,
            })
            .ToListAsync(CancellationToken);
        siblingBefore.Count.ShouldBe(6);
        siblingBefore.Single(x => x.Id == siblingActive.Id).DownloadStatus.ShouldBe(DownloadStatus.Downloading);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        var downloads = Mock.Mock<IDownloadTaskScheduler>();
        downloads
            .Setup(x => x.IsDownloading(downloading, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        downloads
            .Setup(x => x.StopDownloadTaskJob(downloading, CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        downloads.Setup(x => x.IsDownloading(queued, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(album.Id, AutoPause: true));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(downloading)).ShouldBe(DownloadStatus.AutoPaused);
        (await db.GetDownloadStatusAsync(queued)).ShouldBe(DownloadStatus.AutoPaused);
        (await db.GetDownloadStatusAsync(manualPaused)).ShouldBe(DownloadStatus.Paused);
        (await db.GetDownloadStatusAsync(manualMovePaused)).ShouldBe(DownloadStatus.MovePaused);
        (await db.GetDownloadStatusAsync(completed)).ShouldBe(DownloadStatus.Completed);
        (await db.GetDownloadStatusAsync(moveFinished)).ShouldBe(DownloadStatus.MoveFinished);
        var manualMoveAfter = await db
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .SingleAsync(x => x.Id == manualMovePaused.Id, CancellationToken);
        manualMoveAfter.DataReceived.ShouldBe(500L);
        manualMoveAfter.FileDataTransferred.ShouldBe(250L);
        manualMoveAfter.CurrentFileTransferBytesOffset.ShouldBe(250L);
        manualMoveAfter.FileTransferSpeed.ShouldBe(77);
        (
            await db.DownloadTaskMusicTrackFiles.AsNoTracking().SingleAsync(x => x.Id == queued.Id, CancellationToken)
        ).DataReceived.ShouldBe(64L);
        var siblingAfter = await db
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .Where(x => siblingIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.DownloadStatus,
                x.DataReceived,
                x.FileDataTransferred,
            })
            .ToListAsync(CancellationToken);
        siblingAfter.ShouldBe(siblingBefore);
        downloads.Verify();
        downloads.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()), Times.Never());
        calendar.Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.MoveFinished)]
    [Arguments(DownloadStatus.DownloadFinished)]
    public async Task ShouldFollowLateMoveStatus_WhenPausingMusicThatFinishesDuringStop(DownloadStatus next)
    {
        // Arrange
        await SetupDatabase(88329, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 1;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var file = await db.DownloadTaskMusicTrackFiles.AsNoTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        await db
            .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Moving)
                        .SetProperty(x => x.DataTotal, 4000L)
                        .SetProperty(x => x.DataReceived, 4000L)
                        .SetProperty(x => x.FileDataTransferred, 1000L)
                        .SetProperty(x => x.CurrentFileTransferBytesOffset, 1000L)
                        .SetProperty(x => x.FileTransferSpeed, 77),
                CancellationToken
            );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .Returns(async () =>
            {
                await db
                    .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadStatus, next)
                                .SetProperty(
                                    x => x.FileDataTransferred,
                                    next == DownloadStatus.DownloadFinished ? 1000L : 4000L
                                )
                                .SetProperty(
                                    x => x.CurrentFileTransferBytesOffset,
                                    next == DownloadStatus.DownloadFinished ? 1000L : 4000L
                                ),
                        CancellationToken
                    );
                return Result.Fail(new QuartzJobNotScheduledError(MoveDownloadFileJob.GetJobKey(key.Id)));
            })
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(next == DownloadStatus.DownloadFinished ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await db
            .DownloadTaskMusicTrackFiles.AsNoTracking()
            .SingleAsync(x => x.Id == key.Id, CancellationToken);
        after.DownloadStatus.ShouldBe(next == DownloadStatus.DownloadFinished ? DownloadStatus.MovePaused : next);
        after.DataReceived.ShouldBe(4000L);
        after.FileDataTransferred.ShouldBe(next == DownloadStatus.DownloadFinished ? 1000L : 4000L);
        after.CurrentFileTransferBytesOffset.ShouldBe(next == DownloadStatus.DownloadFinished ? 1000L : 4000L);
        after.FileTransferSpeed.ShouldBe(next == DownloadStatus.DownloadFinished ? 0 : 77);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }
}
