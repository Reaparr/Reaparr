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
        var outputs = new DownloadOutputPaths();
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
    public async Task ShouldReleaseOnlyPendingPaths_WhenTransferLookupIsCancelled()
    {
        await SetupDatabase(84033, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var outputs = new DownloadOutputPaths();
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
        var outputs = new DownloadOutputPaths();
        (await outputs.TryReserveAsync(db, contender, CancellationToken)).ShouldBeNull();
        var deleting = new HashSet<DownloadTaskKey> { contender.ToKey() };
        (await outputs.TryReserveAsync(db, contender, CancellationToken, deleting)).ShouldBeNull();
        deleting.Add(owner.ToKey());
        using (var cleanup = await outputs.TryReserveAsync(db, contender, CancellationToken, deleting))
        {
            if (status == DownloadStatus.MovePaused)
                cleanup.ShouldNotBeNull();
            else
                cleanup.ShouldBeNull();
        }
        await db.SetDownloadStatus(owner.ToKey(), DownloadStatus.Completed);
        using var released = await outputs.TryReserveAsync(db, contender, CancellationToken);
        released.ShouldNotBeNull();
    }
}
