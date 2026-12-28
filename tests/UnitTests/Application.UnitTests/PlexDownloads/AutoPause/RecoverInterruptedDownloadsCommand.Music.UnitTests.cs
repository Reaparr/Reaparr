namespace Reaparr.Application.UnitTests;

public class RecoverInterruptedDownloadsCommandMusicUnitTests : BaseUnitTest<RecoverInterruptedDownloadsCommandHandler>
{
    [Test]
    [Arguments(DownloadStatus.Completed, DownloadStatus.MoveFinished)]
    [Arguments(DownloadStatus.AutoPaused, DownloadStatus.Downloading)]
    [Arguments(DownloadStatus.AutoMovePaused, DownloadStatus.Moving)]
    public async Task ShouldRepairInterruptedAncestorsWithoutDispatching_WhenFileStatusAlreadyCommitted(
        DownloadStatus committed,
        DownloadStatus interrupted
    )
    {
        await SetupDatabase(88271, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 2;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        using var db = IDbContext;
        var artist = await db
            .DownloadTaskMusicArtists.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .SingleAsync(CancellationToken);
        var album = artist.Children.Single();
        var tracks = album.Children.OrderBy(x => x.Id).ToArray();
        artist.DownloadStatus = album.DownloadStatus = tracks[1].DownloadStatus = interrupted;
        tracks[0].DownloadStatus = DownloadStatus.Completed;
        var files = tracks.Select(x => x.Children.Single()).OrderBy(x => x.Id).ToArray();
        foreach (var file in files)
        {
            file.DownloadStatus = DownloadStatus.Completed;
            file.DataReceived = file.CurrentFileTransferBytesOffset = file.FileDataTransferred = file.DataTotal;
        }
        var target = tracks[1].Children.Single();
        target.DownloadStatus = committed;
        if (committed != DownloadStatus.Completed)
        {
            target.DataTotal = 1000;
            target.DataReceived = committed == DownloadStatus.AutoPaused ? 375 : 1000;
            target.CurrentFileTransferBytesOffset = target.FileDataTransferred =
                committed == DownloadStatus.AutoPaused ? 0 : 250;
            target.DownloadSpeed = committed == DownloadStatus.AutoPaused ? 128 : 0;
            target.FileTransferSpeed = committed == DownloadStatus.AutoMovePaused ? 256 : 0;
            target.TimeRemaining = 6;
        }
        await db.SaveChangesAsync(CancellationToken);

        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        using var after = IDbContext;
        (await after.GetDownloadStatusAsync(tracks[0].ToKey())).ShouldBe(DownloadStatus.Completed);
        var parents = new[] { artist.ToKey(), album.ToKey(), tracks[1].ToKey() };
        (await after.GetDownloadTaskKeysByStatusAsync(parents, [committed], CancellationToken))
            .OrderBy(x => x.Id)
            .ShouldBe(parents.OrderBy(x => x.Id));
        var retained = await after.DownloadTaskMusicTrackFiles.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        retained
            .Select(x =>
                (
                    x.Id,
                    x.ParentId,
                    x.DownloadStatus,
                    x.DownloadFilePath,
                    x.DestinationFilePath,
                    x.DataReceived,
                    x.FileDataTransferred,
                    x.CurrentFileTransferBytesOffset
                )
            )
            .ShouldBe(
                files.Select(x =>
                    (
                        x.Id,
                        x.ParentId,
                        x.DownloadStatus,
                        x.DownloadFilePath,
                        x.DestinationFilePath,
                        x.DataReceived,
                        x.FileDataTransferred,
                        x.CurrentFileTransferBytesOffset
                    )
                )
            );
        var saved = retained.Single(x => x.Id == target.Id);
        (saved.DownloadSpeed, saved.FileTransferSpeed, saved.TimeRemaining).ShouldBe((0L, 0L, 0));
        (await after.DownloadTaskTrackFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRecoverInterruptedMusicFilesWithoutResettingProgressOrIdleControls_WhenRecovering()
    {
        // Arrange
        await SetupDatabase(88270, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 4;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var files = (
            await dbContext.DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey).ToListAsync(CancellationToken)
        )
            .Cast<DownloadTaskFileBase>()
            .ToList();
        DownloadStatus[] statuses =
        [
            DownloadStatus.Downloading,
            DownloadStatus.Moving,
            DownloadStatus.MoveFinished,
            DownloadStatus.Paused,
        ];
        for (var index = 0; index < statuses.Length; index++)
        {
            var file = files[index];
            file.DownloadStatus = statuses[index];
            file.DataReceived = 128;
            file.FileDataTransferred = 64;
            file.CurrentFileTransferBytesOffset = 32;
            dbContext.Entry(file).State = EntityState.Modified;
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        foreach (var file in files)
            (await dbContext.GetDownloadTaskFileAsync(file.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
                file.DownloadStatus
            );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());

        // Act
        var result = await Sut.ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var expectedStatuses = new[]
        {
            DownloadStatus.AutoPaused,
            DownloadStatus.AutoMovePaused,
            DownloadStatus.Completed,
            DownloadStatus.Paused,
        };
        var after = await dbContext
            .DownloadTaskMusicTrackFiles.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.DownloadStatus,
                x.DataReceived,
                x.FileDataTransferred,
                x.CurrentFileTransferBytesOffset,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            files
                .Select(
                    (x, index) =>
                        new
                        {
                            x.Id,
                            ((DownloadTaskMusicTrackFile)x).ParentId,
                            DownloadStatus = expectedStatuses[index],
                            DataReceived = 128L,
                            FileDataTransferred = 64L,
                            CurrentFileTransferBytesOffset = 32L,
                        }
                )
                .OrderBy(x => x.Id)
        );
        for (var index = 0; index < 3; index++)
        {
            var key = files[index].ToParentKey()!;
            (await dbContext.GetDownloadTaskAsync(key, CancellationToken))!.DownloadStatus.ShouldBe(
                expectedStatuses[index]
            );
        }
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Verify(
                x =>
                    x.StartMoveDownloadFileJob(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<CancellationToken>(),
                        It.IsAny<long?>()
                    ),
                Times.Never()
            );
    }
}
