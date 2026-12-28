namespace Reaparr.Application.UnitTests;

public class PauseDownloadTaskCommandPhotoUnitTests : BaseCommandUnitTest<PauseDownloadTaskCommand>
{
    [Test]
    [Arguments(DownloadStatus.Downloading, DownloadStatus.Paused, DownloadTaskType.PhotoAsset)]
    [Arguments(DownloadStatus.DownloadFinished, DownloadStatus.MovePaused, DownloadTaskType.PhotoAsset)]
    [Arguments(DownloadStatus.Moving, DownloadStatus.MovePaused, DownloadTaskType.PhotoAsset)]
    [Arguments(DownloadStatus.MoveFinished, DownloadStatus.MoveFinished, DownloadTaskType.PhotoAsset)]
    [Arguments(DownloadStatus.Completed, DownloadStatus.Completed, DownloadTaskType.PhotoAsset)]
    [Arguments(DownloadStatus.Downloading, DownloadStatus.Paused, DownloadTaskType.PhotoFolder)]
    public async Task ShouldPauseSelectedPhotoFilesAndPreserveFinishedMoves_WhenPausing(
        DownloadStatus before,
        DownloadStatus expected,
        DownloadTaskType selection
    )
    {
        // Arrange
        await SetupDatabase(88090, c => c.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var root = FakeData.GetDownloadTaskPhotoFolder(new Seed(88090)).Generate();
        var nested = FakeData
            .GetDownloadTaskPhotoFolder(new Seed(88091))
            .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(88092)).Generate(2))
            .Generate();
        nested.ParentId = root.Id;
        nested.Parent = root;
        nested.Title = "Trips";
        nested.RelativePath = "Trips";
        nested.FullTitle = $"{root.FullTitle}/Trips";
        root.Children.Add(nested);
        new List<DownloadTaskPhotoFolder> { root }.SetRelationshipIds(library.PlexServerId, library.Id);
        var target = nested.Files.First();
        var sibling = nested.Files.Last();
        target.DownloadStatus = before;
        target.DataReceived = 512;
        target.FileDataTransferred = 256;
        target.CurrentFileTransferBytesOffset = 256;
        sibling.DownloadStatus = DownloadStatus.Queued;
        sibling.DataReceived = 64;
        root.DownloadStatus = DownloadStatus.Queued;
        nested.DownloadStatus = DownloadStatus.Queued;
        foreach (var file in nested.Files)
            file.DirectoryMeta.PhotoFolder = "Trips";
        dbContext.DownloadTaskPhotoFolders.Add(root);
        await dbContext.SaveChangesAsync(CancellationToken);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });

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
            calendar
                .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        if (before is DownloadStatus.Moving or DownloadStatus.DownloadFinished)
        {
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.IsDownloadFileMoving(target.ToKey(), CancellationToken))
                .ReturnsAsync(before == DownloadStatus.Moving)
                .Verifiable(Times.Once());
            if (before == DownloadStatus.Moving)
                Mock.Mock<IMoveDownloadFileScheduler>()
                    .Setup(x => x.StopMoveDownloadFileJob(target.ToKey(), CancellationToken))
                    .ReturnsAsync(Result.Ok())
                    .Verifiable(Times.Once());
        }
        if (selection == DownloadTaskType.PhotoFolder)
        {
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.IsDownloading(sibling.ToKey(), CancellationToken))
                .ReturnsAsync(false)
                .Verifiable(Times.Once());
        }

        var selectedId = selection == DownloadTaskType.PhotoFolder ? nested.Id : target.Id;

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(selectedId));

        dbContext.ClearChangeTracker();
        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var afterTarget = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(
            x => x.Id == target.Id,
            CancellationToken
        );
        afterTarget.DownloadStatus.ShouldBe(expected);
        afterTarget.DataReceived.ShouldBe(512);
        afterTarget.FileDataTransferred.ShouldBe(256);
        afterTarget.CurrentFileTransferBytesOffset.ShouldBe(256);
        var afterSibling = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(
            x => x.Id == sibling.Id,
            CancellationToken
        );
        afterSibling.DownloadStatus.ShouldBe(
            selection == DownloadTaskType.PhotoFolder ? DownloadStatus.Paused : DownloadStatus.Queued
        );
        afterSibling.DataReceived.ShouldBe(64);
        (
            await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(x => x.ParentId == root.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var afterNested = await dbContext.DownloadTaskPhotoFolders.SingleAsync(
            x => x.Id == nested.Id,
            CancellationToken
        );
        afterNested.DownloadStatus.ShouldBe(
            before is DownloadStatus.MoveFinished or DownloadStatus.Completed ? DownloadStatus.Queued
            : selection == DownloadTaskType.PhotoFolder ? DownloadStatus.Paused
            : expected
        );
        (
            await dbContext.DownloadTaskPhotoFolders.SingleAsync(x => x.Id == root.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(
            afterNested.DownloadStatus is DownloadStatus.Paused or DownloadStatus.MovePaused
                ? afterNested.DownloadStatus
                : DownloadStatus.Queued
        );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        calendar.Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                before == DownloadStatus.Moving ? Times.Once() : Times.Never()
            );
    }

    [Test]
    [Arguments(DownloadStatus.MoveFinished)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldKeepFinalPhotoState_WhenMoveFinishesDuringPause(DownloadStatus finalStatus)
    {
        await SetupDatabase(88017, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var file = await db.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        var key = file.ToKey();
        await db
            .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(y => y.DownloadStatus, DownloadStatus.Moving)
                        .SetProperty(y => y.DataReceived, file.DataTotal),
                CancellationToken
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(true);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StopMoveDownloadFileJob(key, CancellationToken))
            .Returns(async () =>
            {
                await db
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        x =>
                            x.SetProperty(y => y.DownloadStatus, finalStatus)
                                .SetProperty(y => y.FileDataTransferred, file.DataTotal),
                        CancellationToken
                    );
                return Result.Ok();
            })
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(key.Id));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await db.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        (after.ToKey(), after.DownloadStatus, after.DataReceived, after.FileDataTransferred).ShouldBe(
            (key, finalStatus, file.DataTotal, file.DataTotal)
        );
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x => x.OnStatusChangedAsync(key, It.IsAny<DownloadStatus>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.AutoMovePaused)]
    public async Task ShouldPauseBothWaitingQueuesBeforeInterruptingActivePhoto(DownloadStatus waitingStatus)
    {
        await SetupDatabase(88019, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var folder = await db.DownloadTaskPhotoFolders.SingleAsync(CancellationToken);
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        photos[0].DownloadStatus = DownloadStatus.Downloading;
        photos[1].DownloadStatus = waitingStatus;
        photos[1].FileDataTransferred = photos[1].CurrentFileTransferBytesOffset = 123;
        photos[2].DownloadStatus = DownloadStatus.Queued;
        await db.SaveChangesAsync(CancellationToken);
        var active = photos[0].ToKey();
        var waiting = photos[1].ToKey();
        var queued = photos[2].ToKey();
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
        downloads.Setup(x => x.IsDownloading(active, CancellationToken)).ReturnsAsync(true);
        downloads.Setup(x => x.IsDownloading(queued, CancellationToken)).ReturnsAsync(false);
        downloads
            .Setup(x => x.StopDownloadTaskJob(active, CancellationToken, true, true))
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(waiting)).ShouldBe(DownloadStatus.MovePaused);
                (await db.GetDownloadStatusAsync(queued)).ShouldBe(DownloadStatus.Paused);
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.IsDownloadFileMoving(waiting, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(folder.Id));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(active)).ShouldBe(DownloadStatus.Paused);
        var saved = await db
            .DownloadTaskPhotoImageFiles.AsNoTracking()
            .SingleAsync(x => x.Id == waiting.Id, CancellationToken);
        (saved.DownloadStatus, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (DownloadStatus.MovePaused, 123L, 123L)
        );
        calendar.Verify();
        downloads.Verify();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.DownloadFinished)]
    public async Task ShouldFollowLaterPhotoIntoTransfer_WhenItFinishesDuringFolderPause(DownloadStatus next)
    {
        await SetupDatabase(88018, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var folder = await db.DownloadTaskPhotoFolders.SingleAsync(CancellationToken);
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        photos[0].FullTitle = "A";
        photos[1].FullTitle = "B";
        photos[0].DownloadStatus = DownloadStatus.Queued;
        photos[1].DownloadStatus = DownloadStatus.Downloading;
        await db.SaveChangesAsync(CancellationToken);
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var first = photos[0].ToKey();
        var later = photos[1].ToKey();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(first, CancellationToken))
            .Returns(async () =>
            {
                await db
                    .DownloadTaskPhotoImageFiles.Where(x => x.Id == later.Id)
                    .ExecuteUpdateAsync(
                        x =>
                            x.SetProperty(y => y.DownloadStatus, next)
                                .SetProperty(y => y.DataReceived, photos[1].DataTotal),
                        CancellationToken
                    );
                return false;
            });
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(later, CancellationToken)).ReturnsAsync(false);
        if (next == DownloadStatus.DownloadFinished)
        {
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.IsDownloadFileMoving(later, CancellationToken))
                .ReturnsAsync(true);
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.StopMoveDownloadFileJob(later, CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
            Mock.Mock<IMoveDownloadFileQueue>()
                .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }

        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(folder.Id));

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(first)).ShouldBe(DownloadStatus.Paused);
        var persisted = await db
            .DownloadTaskPhotoImageFiles.AsNoTracking()
            .SingleAsync(x => x.Id == later.Id, CancellationToken);
        persisted.DownloadStatus.ShouldBe(
            next == DownloadStatus.Completed ? DownloadStatus.Completed : DownloadStatus.MovePaused
        );
        persisted.DataReceived.ShouldBe(photos[1].DataTotal);
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    public async Task ShouldPauseDirectPhotoFileInRootFolder()
    {
        // Arrange
        await SetupDatabase(88101, config => config.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(x => x.Type == PlexMediaType.PhotoAlbum);
        var folder = FakeData.GetDownloadTaskPhotoFolder(new Seed(88101)).Generate();
        new List<DownloadTaskPhotoFolder> { folder }.SetRelationshipIds(library.PlexServerId, library.Id);
        folder.DownloadStatus = DownloadStatus.Downloading;
        var file = folder.Files.Single();
        file.DownloadStatus = DownloadStatus.Downloading;
        file.DataReceived = 700;
        dbContext.DownloadTaskPhotoFolders.Add(folder);
        await dbContext.SaveChangesAsync(CancellationToken);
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
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(file.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(file.ToKey(), CancellationToken, true, true))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.Id));

        // Assert
        dbContext.ClearChangeTracker();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var persisted = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        persisted.ParentId.ShouldBe(folder.Id);
        persisted.DownloadStatus.ShouldBe(DownloadStatus.Paused);
        persisted.DataReceived.ShouldBe(700);
        (await dbContext.DownloadTaskPhotoFolders.SingleAsync(CancellationToken)).DownloadStatus.ShouldBe(
            DownloadStatus.Paused
        );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        calendar.Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldSetAutoPausedForEveryNestedPhotoFile_WhenAutoPauseIsRequested()
    {
        // Arrange
        await SetupDatabase(88104, config => config.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var root = FakeData.GetDownloadTaskPhotoFolder(new Seed(88104)).Generate();
        var nested = FakeData
            .GetDownloadTaskPhotoFolder(new Seed(88105))
            .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(88106)).Generate(2))
            .Generate();
        nested.ParentId = root.Id;
        nested.Parent = root;
        nested.Title = "Trips";
        nested.RelativePath = "Trips";
        nested.FullTitle = $"{root.FullTitle}/Trips";
        root.Children.Add(nested);
        new List<DownloadTaskPhotoFolder> { root }.SetRelationshipIds(library.PlexServerId, library.Id);
        root.DownloadStatus = DownloadStatus.Queued;
        nested.DownloadStatus = DownloadStatus.Queued;
        foreach (var file in nested.Files)
            file.DownloadStatus = DownloadStatus.Downloading;
        dbContext.DownloadTaskPhotoFolders.Add(root);
        await dbContext.SaveChangesAsync(CancellationToken);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(nested.Files.Count));
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        foreach (var file in nested.Files)
        {
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.IsDownloading(file.ToKey(), CancellationToken))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.StopDownloadTaskJob(file.ToKey(), CancellationToken, true, true))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(nested.Id, AutoPause: true));

        // Assert
        dbContext.ClearChangeTracker();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (
            await dbContext
                .DownloadTaskPhotoImageFiles.Where(x => x.ParentId == nested.Id)
                .OrderBy(x => x.Id)
                .Select(x => x.DownloadStatus)
                .ToListAsync(CancellationToken)
        ).ShouldBe([DownloadStatus.AutoPaused, DownloadStatus.AutoPaused]);
        (
            await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(x => x.ParentId == root.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(DownloadStatus.Queued);
        (
            await dbContext.DownloadTaskPhotoFolders.SingleAsync(x => x.Id == nested.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(DownloadStatus.AutoPaused);
        (
            await dbContext.DownloadTaskPhotoFolders.SingleAsync(x => x.Id == root.Id, CancellationToken)
        ).DownloadStatus.ShouldBe(DownloadStatus.AutoPaused);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        calendar.Verify();
    }

    [Test]
    public async Task ShouldReturnStopFailureWithoutResettingPhotoProgress_WhenDownloadStopFails()
    {
        // Arrange
        await SetupDatabase(88107, config => config.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var folder = FakeData.GetDownloadTaskPhotoFolder(new Seed(88107)).Generate();
        new List<DownloadTaskPhotoFolder> { folder }.SetRelationshipIds(library.PlexServerId, library.Id);
        var file = folder.Files.Single();
        file.DownloadStatus = DownloadStatus.Downloading;
        file.DataReceived = 321;
        dbContext.DownloadTaskPhotoFolders.Add(folder);
        await dbContext.SaveChangesAsync(CancellationToken);
        var stopError = Result.Fail("photo stop failed");
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(file.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(file.ToKey(), CancellationToken, true, true))
            .ReturnsAsync(stopError)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.Id));

        // Assert
        dbContext.ClearChangeTracker();
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        var after = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        after.DownloadStatus.ShouldBe(DownloadStatus.Downloading);
        after.DataReceived.ShouldBe(321);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x => x.StopMoveDownloadFileJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPropagateCancellationWithoutChangingPhotoFile_WhenDownloadStopIsCancelled()
    {
        // Arrange
        await SetupDatabase(88108, config => config.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var folder = FakeData.GetDownloadTaskPhotoFolder(new Seed(88108)).Generate();
        new List<DownloadTaskPhotoFolder> { folder }.SetRelationshipIds(library.PlexServerId, library.Id);
        var file = folder.Files.Single();
        file.DownloadStatus = DownloadStatus.Downloading;
        file.DataReceived = 654;
        dbContext.DownloadTaskPhotoFolders.Add(folder);
        await dbContext.SaveChangesAsync(CancellationToken);
        var cancelled = Result.Try((Action)(() => throw new OperationCanceledException(CancellationToken)));
        cancelled.IsCancelled.ShouldBeTrue();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(file.ToKey(), CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StopDownloadTaskJob(file.ToKey(), CancellationToken, true, true))
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new PauseDownloadTaskCommand(file.Id));

        // Assert
        dbContext.ClearChangeTracker();
        result.ShouldBeSameAs(cancelled);
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var after = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        after.DownloadStatus.ShouldBe(DownloadStatus.Downloading);
        after.DataReceived.ShouldBe(654);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }
}
