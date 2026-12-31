namespace Reaparr.Application.UnitTests;

public class StopDownloadTaskCommandDisabledLibraryUnitTests : BaseCommandUnitTest<StopDownloadTaskCommand>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Arguments(false, DownloadStatus.StorageError)]
    [Arguments(true, DownloadStatus.StorageError)]
    [Arguments(false, DownloadStatus.ServerUnreachable)]
    public async Task ShouldPublishStoppedOnceAndContinueOnlyTransfers_WhenDisabledLibrarySourceWasRemoved(
        bool stageLocked,
        DownloadStatus status = DownloadStatus.MovePaused
    )
    {
        // Arrange
        await SetupDatabase(33007, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var transfer = status == DownloadStatus.MovePaused;
        task.DownloadStatus = status;
        task.DataTotal = 4;
        task.DataReceived = transfer ? 4 : 2;
        task.FileDataTransferred = task.CurrentFileTransferBytesOffset = transfer ? 2 : 0;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        (
            await db
                .PlexLibraries.Where(x => x.Id == key.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        (await db.GetDownloadTaskFilesAsync([key], CancellationToken)).ShouldBeEmpty();
        var source = task.DownloadFilePath;
        var stage = Path.Combine(task.DestinationDirectory, $".{key.Id:N}.reaptemp");
        var firstCopy = Path.Combine(task.DestinationDirectory, $".{key.Id:N}.new.reaptemp");
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(firstCopy)).Returns(false).Verifiable(Times.Once());
        file.Setup(x => x.Exists(source)).Returns(true);
        file.Setup(x => x.Exists(source.RemoveReapTempSuffix())).Returns(false);
        file.Setup(x => x.Exists(stage)).Returns(true);
        file.Setup(x => x.Delete(source)).Verifiable(Times.Once());
        if (stageLocked)
            file.Setup(x => x.Delete(stage)).Throws(new IOException("Stage locked")).Verifiable(Times.Once());
        else
            file.Setup(x => x.Delete(stage)).Verifiable(Times.Once());
        Mock.Mock<IPath>()
            .Setup(x => x.GetFullPath(It.IsAny<string>()))
            .Returns((string path) => Path.GetFullPath(path));
        Mock.Mock<IDirectory>().Setup(x => x.Exists(task.DownloadDirectory)).Returns(false);
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c => c.Keys.SequenceEqual(new[] { key })),
                    CancellationToken
                )
            )
            .Returns(
                (DeleteDownloadTaskFilesCommand command, CancellationToken ct) =>
                    Mock.Create<DeleteDownloadTaskFilesCommandHandler>().ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(transfer ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(key));

        // Assert
        result.IsCancelled.ShouldBeFalse();
        result.IsFailed.ShouldBe(stageLocked);
        result.Errors.Count.ShouldBe(stageLocked ? 2 : 0);
        if (stageLocked)
            result.HasException<IOException>().ShouldBeTrue();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, DownloadStatus.Stopped, 0L, 0L, 0L));
        file.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.SourceUnavailable)]
    [Arguments(DownloadStatus.Restarting)]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.Queued, true)]
    [Arguments(DownloadStatus.Queued, true, true)]
    public async Task ShouldRemoveOnlyPartialBytes_WhenStoppingAgainAfterCompletion(
        DownloadStatus nextStatus,
        bool scheduled = false,
        bool pauseBeforeWriting = false
    )
    {
        await SetupDatabase(33009, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.Completed;
        task.DataReceived = task.DataTotal = 4;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var plain = task.DownloadFilePath.RemoveReapTempSuffix();
        byte[] content = [31, 41, 59, 26];
        SetupFileSystem(fs => fs.AddFile(plain, new MockFileData(content)));
        var file = Mock.Container.Resolve<IFile>();
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(false);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(0L)
            .Verifiable(scheduled ? Times.Once() : Times.Never());
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c =>
                        c.SkipCompletedFiles
                        && !c.PartialsOnly
                        && c.PreservePlainFile
                        && c.Keys.SequenceEqual(new[] { key })
                    ),
                    CancellationToken
                )
            )
            .Returns<DeleteDownloadTaskFilesCommand, CancellationToken>(
                (c, ct) => Mock.Create<DeleteDownloadTaskFilesCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Once());

        var first = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(key));
        first.IsSuccess.ShouldBeTrue();
        first.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Stopped);
        executor.VerifyNoOtherCalls();
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
        if (nextStatus != DownloadStatus.Stopped)
            await db.SetDownloadStatus(key, nextStatus);
        (
            await db
                .PlexLibraries.Where(x => x.Id == key.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        await file.WriteAllBytesAsync(task.DownloadFilePath, [1, 2], CancellationToken);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(scheduled);
        scheduler
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .Returns(async () =>
            {
                if (pauseBeforeWriting)
                    (await db.SetDownloadStatus(key, DownloadStatus.Paused)).ShouldBe(1);
                return Result.Ok();
            })
            .Verifiable(scheduled ? Times.Once() : Times.Never());

        var again = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(key));

        again.IsSuccess.ShouldBeTrue();
        again.Errors.ShouldBeEmpty();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe((key, DownloadStatus.Stopped, 0L));
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
        file.Exists(task.DownloadFilePath).ShouldBeFalse();
        scheduler.Verify();
        dispatcher.Verify();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldDeletePlainPartial_WhenQueuedJobWritesBeforeStopCompletes()
    {
        // Arrange
        await SetupDatabase(33011, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.Queued;
        task.DataReceived = 0;
        task.DataTotal = 4;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var plain = task.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs => fs.AddDirectory(task.DownloadDirectory));
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(plain).ShouldBeFalse();
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.IsDownloading(key, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StopDownloadTaskJob(key, CancellationToken, true, true))
            .Returns(async () =>
            {
                await file.WriteAllBytesAsync(plain, [1, 2], CancellationToken);
                await db
                    .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                    .ExecuteUpdateAsync(
                        p =>
                            p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused)
                                .SetProperty(x => x.DataReceived, 2L),
                        CancellationToken
                    );
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.IsDownloadFileMoving(key, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c =>
                        c.SkipCompletedFiles
                        && !c.PartialsOnly
                        && !c.PreservePlainFile
                        && c.Keys.SequenceEqual(new[] { key })
                    ),
                    CancellationToken
                )
            )
            .Returns<DeleteDownloadTaskFilesCommand, CancellationToken>(
                (c, ct) => Mock.Create<DeleteDownloadTaskFilesCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(0L).Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new StopDownloadTaskCommand(key));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        file.Exists(plain).ShouldBeFalse();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe((key, DownloadStatus.Stopped, 0L));
        scheduler.Verify();
        moves.Verify();
        executor.Verify();
        dispatcher.Verify();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldResetOnlySelectedCompletedFile_WhenLibraryIsDisabled(bool resolved, bool selectParent)
    {
        // Arrange
        await SetupDatabase(33004, config => config.MovieDownloadTasksCount = 2);
        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMovieFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        files.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);
        var target = files[0].ToKey();
        var control = files[1];
        control.PlexLibraryId.ShouldBe(target.PlexLibraryId);
        var selection = selectParent ? files[0].ToParentKey() : target;
        var command = resolved ? new StopDownloadTaskCommand(selection) : new StopDownloadTaskCommand(selection.Id);
        var disabled = await dbContext
            .PlexLibraries.Where(x => x.Id == target.PlexLibraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        disabled.ShouldBe(1);
        (await dbContext.GetDownloadTaskAsync(selection, CancellationToken)).ShouldBeNull();
        (await dbContext.GetDownloadTaskFilesAsync([target], CancellationToken)).ShouldBeEmpty();
        (await dbContext.GetDownloadStatusAsync(target)).ShouldBe(DownloadStatus.Completed);
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(target, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(target, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(target, DownloadStatus.Stopped, CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        after
            .Select(x => (x.ToKey(), x.DownloadStatus, x.DataReceived))
            .ShouldBe([
                (target, DownloadStatus.Stopped, 0L),
                (control.ToKey(), DownloadStatus.Completed, control.DataTotal),
            ]);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTaskFilesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
