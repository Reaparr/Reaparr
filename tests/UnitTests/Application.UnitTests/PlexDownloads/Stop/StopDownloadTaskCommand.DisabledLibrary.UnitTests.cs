namespace Reaparr.Application.UnitTests;

public class StopDownloadTaskCommandDisabledLibraryUnitTests : BaseCommandUnitTest<StopDownloadTaskCommand>
{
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
