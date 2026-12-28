using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class RecoverInterruptedDownloadsCommandPhotoUnitTests : BaseCommandUnitTest<RecoverInterruptedDownloadsCommand>
{
    [Test]
    public async Task ShouldRecoverInterruptedPhotoFilesWithoutChangingIdleSiblings_WhenRecovering()
    {
        // Arrange
        await SetupDatabase(88060, c => c.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var root = FakeData
            .GetDownloadTaskPhotoFolder(new Seed(88060))
            .RuleFor(
                x => x.Children,
                _ =>
                    FakeData
                        .GetDownloadTaskPhotoFolder(new Seed(88061))
                        .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(88062)).Generate(1))
                        .Generate(4)
            )
            .Generate();
        new List<DownloadTaskPhotoFolder> { root }.SetRelationshipIds(library.PlexServerId, library.Id);
        var files = root.Children.SelectMany(x => x.Files).ToList();
        var folderIndex = 0;
        foreach (var folder in root.Children)
        {
            folder.RelativePath = $"folder-{folderIndex}";
            folder.Title = folder.RelativePath;
            folder.FullTitle = $"{root.FullTitle}/{folder.RelativePath}";
            folderIndex++;
        }
        files[0].DownloadStatus = DownloadStatus.Downloading;
        files[1].DownloadStatus = DownloadStatus.Moving;
        files[2].DownloadStatus = DownloadStatus.MoveFinished;
        files[3].DownloadStatus = DownloadStatus.Paused;
        foreach (var file in files)
            file.DataReceived = 512;
        dbContext.DownloadTaskPhotoFolders.Add(root);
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

        // Act
        var result = await TestHandlerExecuteAsync(new RecoverInterruptedDownloadsCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var expected = new[]
        {
            DownloadStatus.AutoPaused,
            DownloadStatus.AutoMovePaused,
            DownloadStatus.Completed,
            DownloadStatus.Paused,
        };
        var after = await dbContext
            .DownloadTaskPhotoImageFiles.Where(x => x.ParentId != root.Id)
            .OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.DownloadStatus,
                x.DataReceived,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe(
            files
                .Select(
                    (x, i) =>
                        new
                        {
                            x.Id,
                            x.ParentId,
                            DownloadStatus = expected[i],
                            DataReceived = 512L,
                        }
                )
                .OrderBy(x => x.Id)
        );
        var idleRootFile = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(
            x => x.ParentId == root.Id,
            CancellationToken
        );
        idleRootFile.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        idleRootFile.DataReceived.ShouldBe(0);
        calendar.Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldResumeOnlyInterruptedClip_WhenNestedFolderSharesRootWithManuallyPausedImage()
    {
        await SetupDatabase(88105, c => c.PlexPhotoLibraryCount = 1);
        var db = IDbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var root = FakeData.GetDownloadTaskPhotoFolder(new Seed(88105)).Generate();
        var manual = root.Files.Single();
        var clip = FakeData.GetDownloadTaskPhotoImageFile(new Seed(88106), isClip: true).Generate();
        var finished = FakeData.GetDownloadTaskPhotoImageFile(new Seed(88107)).Generate();
        var nested = FakeData
            .GetDownloadTaskPhotoFolder(new Seed(88108))
            .RuleFor(x => x.Files, _ => new List<DownloadTaskPhotoImageFile> { clip, finished })
            .Generate();
        nested.ParentId = root.Id;
        nested.Parent = root;
        nested.RelativePath = nested.Title = "Trips";
        nested.FullTitle = $"{root.FullTitle}/Trips";
        root.Children.Add(nested);
        new List<DownloadTaskPhotoFolder> { root }.SetRelationshipIds(library.PlexServerId, library.Id);
        foreach (var file in nested.Files)
        {
            file.DirectoryMeta.PhotoFolder = $"{manual.DirectoryMeta.PhotoFolder}/Trips";
            file.FullTitle = $"{nested.FullTitle}/{file.FileName}";
        }
        root.DownloadStatus = nested.DownloadStatus = DownloadStatus.Moving;
        manual.DownloadStatus = DownloadStatus.MovePaused;
        clip.DownloadStatus = DownloadStatus.Moving;
        finished.DownloadStatus = DownloadStatus.MoveFinished;
        DownloadTaskPhotoImageFile[] files = [manual, clip, finished];
        for (var i = 0; i < files.Length; i++)
        {
            var file = files[i];
            file.DataTotal = file.DataReceived = 1024 + i;
            file.FileDataTransferred = file.CurrentFileTransferBytesOffset =
                file == finished ? file.DataTotal : 128 + i;
            file.DownloadSpeed = 100 + i;
            file.FileTransferSpeed = 200 + i;
            file.TimeRemaining = 30 + i;
        }
        db.DownloadTaskPhotoFolders.Add(root);
        await db.SaveChangesAsync(CancellationToken);
        await db
            .DownloadTaskPhotoImageFiles.Where(x => x.Id == manual.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.CreatedAt, clip.CreatedAt.AddMinutes(-1)), CancellationToken);
        var before = await db
            .DownloadTaskPhotoImageFiles.AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        before
            .Select(x => (x.Id, x.ParentId, x.AssetKind, x.DownloadStatus))
            .ShouldBe(
                new[]
                {
                    (manual.Id, root.Id, PhotoAssetKind.Image, DownloadStatus.MovePaused),
                    (clip.Id, nested.Id, PhotoAssetKind.VideoClip, DownloadStatus.Moving),
                    (finished.Id, nested.Id, PhotoAssetKind.Image, DownloadStatus.MoveFinished),
                }.OrderBy(x => x.Item1)
            );
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadPausedAsync(clip.Id, DownloadTaskType.PhotoAsset, DownloadStatus.AutoMovePaused))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);

        var result = await TestHandlerExecuteAsync(new RecoverInterruptedDownloadsCommand());

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var after = await db
            .DownloadTaskPhotoImageFiles.AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        static object Checkpoint(DownloadTaskPhotoImageFile file) =>
            new
            {
                Key = file.ToKey(),
                file.ParentId,
                file.AssetKind,
                file.DownloadFilePath,
                file.DestinationFilePath,
                file.DataReceived,
                file.DataTotal,
                file.FileDataTransferred,
                file.CurrentFileTransferBytesOffset,
            };
        after.Select(Checkpoint).ShouldBe(before.Select(Checkpoint));
        after
            .Select(x => (x.Id, x.DownloadStatus, x.DownloadSpeed, x.FileTransferSpeed, x.TimeRemaining))
            .ShouldBe(
                new[]
                {
                    (manual.Id, DownloadStatus.MovePaused, 100L, 200L, 30),
                    (clip.Id, DownloadStatus.AutoMovePaused, 0L, 0L, 0),
                    (finished.Id, DownloadStatus.Completed, 0L, 0L, 0),
                }.OrderBy(x => x.Id)
            );
        var folders = await db
            .DownloadTaskPhotoFolders.AsNoTracking()
            .OrderBy(x => x.ParentId)
            .ToListAsync(CancellationToken);
        folders
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe([
                (root.Id, (Guid?)null, DownloadStatus.MovePaused),
                (nested.Id, root.Id, DownloadStatus.AutoMovePaused),
            ]);
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        moves.VerifyNoOtherCalls();

        moves
            .Setup(x => x.StartMoveDownloadFileJob(clip.ToKey(), CancellationToken, null))
            .ReturnOk()
            .Verifiable(Times.Once());
        var queued = await Mock.Create<MoveDownloadFileJobQueue>().CheckMoveDownloadFileJobQueue(CancellationToken);
        queued.IsSuccess.ShouldBeTrue();
        queued.Errors.ShouldBeEmpty();
        moves.Verify();
        moves.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRecoverInterruptedPhotoFileInRootFolder()
    {
        // Arrange
        await SetupDatabase(88104, c => c.PlexPhotoLibraryCount = 1);
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(x => x.Type == PlexMediaType.PhotoAlbum);
        var folder = FakeData.GetDownloadTaskPhotoFolder(new Seed(88104)).Generate();
        var file = folder.Files.Single();
        folder.PlexServerId = library.PlexServerId;
        folder.PlexLibraryId = library.Id;
        file.PlexServerId = library.PlexServerId;
        file.PlexLibraryId = library.Id;
        file.DownloadStatus = DownloadStatus.Downloading;
        file.DataReceived = 512;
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

        // Act
        var result = await TestHandlerExecuteAsync(new RecoverInterruptedDownloadsCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        after.DownloadStatus.ShouldBe(DownloadStatus.AutoPaused);
        after.DataReceived.ShouldBe(512);
        var persistedFolder = await dbContext.DownloadTaskPhotoFolders.SingleAsync(CancellationToken);
        persistedFolder.ParentId.ShouldBeNull();
        persistedFolder.DownloadStatus.ShouldBe(DownloadStatus.AutoPaused);
        calendar.Verify();
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(
                x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
