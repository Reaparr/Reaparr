namespace Reaparr.Application.UnitTests;

public class DownloadOutputPathsUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldExcludeOverlappingWritersUntilRelease()
    {
        await SetupDatabase(84031, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var first = files[0];
        var other = files[1];
        var legacy = Path.Combine(first.DownloadDirectory, "legacy.mkv");
        first.DirectDownloadSnapshot = new DirectDownloadSnapshot
        {
            FileName = legacy,
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            SaveProgress = 50,
            TotalFileSize = 10,
            Status = 1,
            Urls = [],
            Chunks = [],
            IsSupportDownloadInRange = true,
        };
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        using (var writer = await outputs.TryReserveAsync(db, first, CancellationToken))
        {
            writer.ShouldNotBeNull();
            outputs
                .TryReservePartial(Path.Combine(first.DownloadDirectory, ".", Path.GetFileName(first.DownloadFilePath)))
                .ShouldBeNull();
            outputs.TryReservePartial(first.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeNull();
            outputs.TryReservePartial(legacy).ShouldBeNull();
            outputs.TryReservePartial(legacy + FilePathExtensions.TempDownloadFileSuffix).ShouldBeNull();
            other.DirectDownloadSnapshot = first.DirectDownloadSnapshot;
            (await outputs.TryReserveAsync(db, other, CancellationToken)).ShouldBeNull();
            other.DirectDownloadSnapshot = null;
            using var independent = await outputs.TryReserveAsync(db, other, CancellationToken);
            independent.ShouldNotBeNull();
            outputs.TryReservePartial(first.DownloadFilePath).ShouldBeNull();
            outputs.TryReservePartial(other.DownloadFilePath).ShouldBeNull();
        }

        using var next = await outputs.TryReserveAsync(db, first, CancellationToken);
        next.ShouldNotBeNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldWaitOnlyForOwnWriterAndRecheckAllPaths_WhenMoveOverlapsDownloadDisposal(bool stageTaken)
    {
        // Arrange
        await SetupDatabase(84034, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var files = await db.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = files[0];
        var sibling = files[1];
        sibling.ParentId.ShouldBe(target.ParentId);
        sibling.DownloadFilePath.ShouldNotBe(target.DownloadFilePath);
        var stage = Path.Combine(target.DestinationDirectory, $".{target.Id:N}.reaptemp");
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        using var cancellation = new CancellationTokenSource();
        var writer = await outputs.TryReserveAsync(db, target, CancellationToken);
        writer.ShouldNotBeNull();
        (await db.SetDownloadStatus(target.ToKey(), DownloadStatus.DownloadFinished)).ShouldBe(1);
        var finished = await db.DownloadTaskPhotoImageFiles.SingleAsync(x => x.Id == target.Id, CancellationToken);
        finished.DownloadStatus.ShouldBe(DownloadStatus.DownloadFinished);

        // Act: a cancelled move must not release the writer or cancel a second waiter.
        var cancelled = outputs.TryReserveMoveAsync(db, finished, stage, cancellation.Token);
        var pending = outputs.TryReserveMoveAsync(db, finished, stage, CancellationToken);
        cancelled.IsCompleted.ShouldBeFalse();
        pending.IsCompleted.ShouldBeFalse();
        await cancellation.CancelAsync();
        var error = await Should.ThrowAsync<OperationCanceledException>(() =>
            cancelled.WaitAsync(TimeSpan.FromSeconds(5))
        );
        error.CancellationToken.ShouldBe(cancellation.Token);
        pending.IsCompleted.ShouldBeFalse();
        outputs.TryReservePartial(target.DownloadFilePath).ShouldBeNull();
        outputs.TryReservePartial(target.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeNull();
        sibling.FileName = target.FileName;
        sibling.DownloadFilePath.ShouldBe(target.DownloadFilePath);
        (
            await outputs.TryReserveMoveAsync(db, sibling, null, CancellationToken).WaitAsync(TimeSpan.FromSeconds(5))
        ).ShouldBeNull();
        using var competitor = stageTaken ? outputs.TryReservePartial(stage) : null;
        if (stageTaken)
            competitor.ShouldNotBeNull();
        writer.Dispose();

        // Assert
        using var move = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        if (stageTaken)
        {
            move.ShouldBeNull();
            using var source = outputs.TryReservePartial(target.DownloadFilePath);
            source.ShouldNotBeNull();
            using var destination = outputs.TryReservePartial(target.DestinationFilePath);
            destination.ShouldNotBeNull();
        }
        else
        {
            move.ShouldNotBeNull();
            outputs.TryReservePartial(target.DownloadFilePath).ShouldBeNull();
            outputs.TryReservePartial(target.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeNull();
            outputs.TryReservePartial(target.DestinationFilePath).ShouldBeNull();
            (
                await outputs
                    .TryReserveMoveAsync(db, finished, stage, CancellationToken)
                    .WaitAsync(TimeSpan.FromSeconds(5))
            ).ShouldBeNull();
        }
        outputs.TryReservePartial(stage).ShouldBeNull();
    }

    [Test]
    public async Task ShouldReleaseOnlyPendingPaths_WhenTransferLookupIsCancelled()
    {
        await SetupDatabase(84033, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        using var writer = await outputs.TryReserveAsync(db, files[0], CancellationToken);
        writer.ShouldNotBeNull();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var error = await Should.ThrowAsync<OperationCanceledException>(() =>
            outputs.TryReserveAsync(db, files[1], cancellation.Token)
        );

        error.CancellationToken.ShouldBe(cancellation.Token);
        using var retry = await outputs.TryReserveAsync(db, files[1], CancellationToken);
        retry.ShouldNotBeNull();
        outputs.TryReservePartial(files[0].DownloadFilePath).ShouldBeNull();
        outputs.TryReservePartial(files[1].DownloadFilePath.RemoveReapTempSuffix()).ShouldBeNull();
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.Moving)]
    [Arguments(DownloadStatus.MovePaused)]
    [Arguments(DownloadStatus.AutoMovePaused)]
    [Arguments(DownloadStatus.MoveError)]
    [Arguments(DownloadStatus.MoveFinished)]
    public async Task ShouldProtectTransferSourceAfterRestartUntilCompletion(DownloadStatus status)
    {
        await SetupDatabase(84032, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var owner = files[0];
        var contender = files[1];
        contender.DirectoryMeta.DownloadRootPath = owner.DirectoryMeta.DownloadRootPath;
        contender.DirectoryMeta.MovieFolder = owner.DirectoryMeta.MovieFolder;
        contender.FileName = owner.FileName;
        await db.SetDownloadStatus(owner.ToKey(), status);
        SetupFileSystem();
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        (await outputs.TryReserveAsync(db, contender, CancellationToken)).ShouldBeNull();
        var deleting = new HashSet<DownloadTaskKey> { contender.ToKey() };
        var stage = Path.Combine(contender.DestinationDirectory, $".{contender.Id:N}.reaptemp");
        var blocked = await outputs.TryReserveCleanupAsync(db, contender, stage, CancellationToken, deleting, null);
        blocked.Reservation.ShouldBeNull();
        blocked.Busy.ShouldBeFalse();
        deleting.Add(owner.ToKey());
        using (
            var cleanup = (
                await outputs.TryReserveCleanupAsync(db, contender, stage, CancellationToken, deleting, null)
            ).Reservation
        )
        {
            if (status == DownloadStatus.MovePaused)
            {
                cleanup.ShouldNotBeNull();
                outputs.TryReservePartial(stage).ShouldBeNull();
            }
            else
                cleanup.ShouldBeNull();
        }
        using var stageOwner = outputs.TryReservePartial(stage);
        stageOwner.ShouldNotBeNull();
        await db.SetDownloadStatus(owner.ToKey(), DownloadStatus.Completed);
        var file = Mock.Container.Resolve<IFile>();
        var plain = owner.DownloadFilePath.RemoveReapTempSuffix();
        Mock.Container.Resolve<IDirectory>().CreateDirectory(owner.DownloadDirectory);
        await file.WriteAllBytesAsync(plain, [1, 2, 3], CancellationToken);
        (await outputs.TryReserveAsync(db, contender, CancellationToken)).ShouldBeNull();
        (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(new byte[] { 1, 2, 3 });
        file.Delete(plain);
        using var released = await outputs.TryReserveAsync(db, contender, CancellationToken);
        released.ShouldNotBeNull();
    }
}
