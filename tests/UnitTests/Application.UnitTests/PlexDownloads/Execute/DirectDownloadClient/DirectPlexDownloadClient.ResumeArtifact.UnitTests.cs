using System.ComponentModel;
using Downloader;
using DownloadStatus = Reaparr.Domain.DownloadStatus;

namespace Reaparr.Application.UnitTests;

public class DirectPlexDownloadClientResumeArtifactUnitTests : BaseUnitTest<DirectPlexDownloadClient>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldFinishOriginalDownload_WhenRejectedWriterCleansUpSharedFiles(bool renamed)
    {
        await SetupDatabase(51002, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var owner = files[0];
        var rejected = files[1];
        rejected.DirectoryMeta.DownloadRootPath = owner.DirectoryMeta.DownloadRootPath;
        rejected.DirectoryMeta.MovieFolder = owner.DirectoryMeta.MovieFolder;
        rejected.FileName = owner.FileName;
        rejected.DirectDownloadSnapshot = owner.DirectDownloadSnapshot = null;
        owner.DataTotal = rejected.DataTotal = 4;
        db.Entry(owner).State = EntityState.Modified;
        db.Entry(rejected).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        owner.DownloadFilePath.ShouldBe(rejected.DownloadFilePath);
        SetupFileSystem(fs => fs.AddDirectory(owner.DownloadDirectory));
        SetupDependencies(builder =>
        {
            builder.Register(ctx => ctx.Resolve<IFileSystem>().FileInfo).As<IFileInfoFactory>();
            builder.RegisterType<DirectPlexDownloadClient>().InstancePerDependency();
        });
        var file = Mock.Container.Resolve<IFile>();
        var path = renamed ? owner.DownloadFilePath.RemoveReapTempSuffix() : owner.DownloadFilePath;
        byte[] bytes = [11, 22, 33, 44];
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(It.IsAny<string>()))
            .Returns(Observable.Return(0L));
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), CancellationToken))
            .ReturnsAsync(
                Result.Ok(new GetDirectDownloadUrlResult("http://plex/movie", new PlexServerToken("token", 1, "Test")))
            );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(owner.Id)).Returns(3L).Verifiable(Times.Once());
        dispatcher.Setup(x => x.GetLifecycleRevision(rejected.Id)).Returns(6L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    owner.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.Downloading,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    owner.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    rejected.ToKey(),
                    DownloadStatus.Queued,
                    6L,
                    DownloadStatus.StorageError,
                    CancellationToken.None,
                    It.Is<Result>(r => r.HasStorageError())
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        dispatcher.Setup(x =>
            x.OnProgressUpdated(owner.ToKey(), It.IsAny<DownloadTaskProgress>(), It.IsAny<DirectDownloadSnapshot?>())
        );
        var writer = new Mock<IDownloadService>(MockBehavior.Strict);
        var blocked = new Mock<IDownloadService>(MockBehavior.Strict);
        DirectPlexDownloadClient Client(Mock<IDownloadService> service) =>
            Mock.Container.Resolve<DirectPlexDownloadClient>(
                new NamedParameter(
                    "downloadServiceFactory",
                    (Func<DownloadConfiguration, IDownloadService>)(_ => service.Object)
                )
            );
        await using var first = Client(writer);
        writer
            .Setup(x =>
                x.DownloadFileTaskAsync(
                    "http://plex/movie",
                    owner.DownloadFilePath.RemoveReapTempSuffix(),
                    CancellationToken
                )
            )
            .Returns(async () =>
            {
                await file.WriteAllBytesAsync(path, bytes, CancellationToken);
                await using var second = Client(blocked);
                var conflict = await second.Start(rejected.ToKey(), CancellationToken);
                conflict.HasStorageError().ShouldBeTrue();
                var cleanup = await Mock.Create<DeleteDownloadTaskFilesCommandHandler>()
                    .ExecuteAsync(new DeleteDownloadTaskFilesCommand([rejected.ToKey()]), CancellationToken);
                cleanup.IsSuccess.ShouldBeTrue();
                (await file.ReadAllBytesAsync(path, CancellationToken)).ShouldBe(bytes);
                var package = new DownloadPackage
                {
                    FileName = path.RemoveReapTempSuffix(),
                    TotalFileSize = bytes.Length,
                };
                writer.Raise(
                    x => x.DownloadFileCompleted += null,
                    writer.Object,
                    new AsyncCompletedEventArgs(null, false, package)
                );
            });

        var result = await first.Start(owner.ToKey(), CancellationToken);
        result.IsSuccess.ShouldBeTrue(result.ToString());
        (await file.ReadAllBytesAsync(path, CancellationToken)).ShouldBe(bytes);
        dispatcher.Verify();
    }

    [Test]
    public async Task ShouldRejectWriterAndPreserveSavedRangesDuringCleanup_WhenAnotherLibraryHasPaused()
    {
        // Arrange
        await SetupDatabase(51003, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoDownloadTasksCount = 1;
            config.OtherVideoFileDownloadTasksCount = 1;
        });
        using var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var owner = await db.DownloadTaskOtherVideoFiles.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.Queued;
        task.FileName = "original.mkv";
        task.DataReceived = 0;
        task.DataTotal = 4;
        task.DirectDownloadSnapshot = null;
        var partial = task.DownloadFilePath;
        var plain = partial.RemoveReapTempSuffix();
        owner.FileName = "renamed.mkv";
        owner.DownloadStatus = DownloadStatus.Paused;
        owner.DataReceived = 2;
        owner.DataTotal = 4;
        owner.DirectDownloadSnapshot = new DownloadPackage
        {
            FileName = plain,
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            TotalFileSize = 4,
            IsSupportDownloadInRange = true,
            Chunks = [new Chunk(0, 3) { Id = "first", Position = 2 }],
        }.ToSnapshot();
        await db.SaveChangesAsync(CancellationToken);
        owner.DownloadFilePath.ShouldNotBe(partial);
        owner.PlexLibraryId.ShouldNotBe(task.PlexLibraryId);
        (
            await db
                .PlexLibraries.Where(x => x.Id == owner.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        byte[] bytes = [11, 22, 0, 0];
        SetupFileSystem(fs =>
        {
            fs.AddFile(partial, new MockFileData(bytes));
            fs.AddFile(plain, new MockFileData(new byte[] { 9 }));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), CancellationToken))
            .ReturnsAsync(
                Result.Ok(new GetDirectDownloadUrlResult("http://plex/movie", new PlexServerToken("token", 1, "Test")))
            )
            .Verifiable(Times.Once());
        commands
            .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(task.DownloadDirectory, 4), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var writer = new Mock<IDownloadService>(MockBehavior.Strict);
        writer
            .As<IAsyncDisposable>()
            .Setup(x => x.DisposeAsync())
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Once());
        var client = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => writer.Object)
            )
        );

        // Act
        Result result;
        await using (client)
            result = await client.Start(task.ToKey(), CancellationToken);

        // Assert
        (result.IsFailed, result.IsCancelled, result.HasStorageError()).ShouldBe((true, false, true));
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeOfType<IOException>();
        (await db.GetDownloadStatusAsync(task.ToKey())).ShouldBe(DownloadStatus.StorageError);
        var cleanup = await Mock.Create<DeleteDownloadTaskFilesCommandHandler>()
            .ExecuteAsync(new DeleteDownloadTaskFilesCommand([task.ToKey()]), CancellationToken);
        (cleanup.IsSuccess, cleanup.Errors.Count).ShouldBe((true, 0));
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(partial, CancellationToken)).ShouldBe(bytes);
        file.Exists(plain).ShouldBeFalse();
        using var after = IDbContext;
        var saved = await after.DownloadTaskOtherVideoFiles.IgnoreQueryFilters().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe((owner.ToKey(), DownloadStatus.Paused, 2L));
        var snapshot = saved.DirectDownloadSnapshot.ShouldNotBeNull();
        (snapshot.FileName + snapshot.DownloadingFileExtension, snapshot.Chunks.Single().Position).ShouldBe(
            (partial, 2L)
        );
        writer.As<IAsyncDisposable>().Verify();
        writer.VerifyNoOtherCalls();
        commands.Verify();
        commands.VerifyNoOtherCalls();
        Mock.Mock<IDownloadSpeedLimitProvider>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(-1)]
    [Arguments(19)]
    [Arguments(32, 15, 31, 4)]
    [Arguments(32, 17, 31, 4)]
    [Arguments(32, 16, 30, 4)]
    [Arguments(32, 16, 32, 4)]
    [Arguments(32, 16, 31, -1)]
    [Arguments(33, 16, 31, 17)]
    [Arguments(32, long.MaxValue, long.MaxValue, 1)]
    public async Task ShouldReturnStorageErrorAndPreserveSnapshot_WhenSavedRangesAreInvalidOrMissing(
        int partialLength,
        long start = 16,
        long end = 31,
        long position = 4
    )
    {
        // Arrange
        var (task, snapshot, fileSystem) = await CreateScenario(partialLength, secondPosition: position);
        snapshot.Chunks[1] = snapshot.Chunks[1] with { Start = start, End = end };
        var taskId = task.Id;
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == taskId)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.DirectDownloadSnapshot, snapshot), CancellationToken);
        var key = task.ToKey();
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);
        var partialPath = snapshot.FileName + snapshot.DownloadingFileExtension;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<EnsureDownloadDirectoryCommand>(c => c.FileSize == 32), CancellationToken))
            .ReturnsAsync(Result.Fail(new ExceptionalError(new IOException("Drive unavailable"))))
            .Verifiable(partialLength < 32 ? Times.Once() : Times.Never());
        var downloader = new Mock<IDownloadService>(MockBehavior.Strict);
        downloader.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<GetDirectDownloadUrlCommand>(c => c.PlexServerId == key.PlexServerId), CancellationToken)
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/resume.mkv",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(It.IsAny<string>()))
            .Returns(Observable.Return(0L))
            .Verifiable(Times.Never());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<long>(),
                    DownloadStatus.Downloading,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Result?>()
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Never());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.StorageError,
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1)
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        await using var sut = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloader.Object)
            )
        );

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.HasStorageError().ShouldBeTrue();
        var persisted = await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken);
        persisted.ShouldNotBeNull();
        persisted.DirectDownloadSnapshot.ShouldNotBeNull();
        JsonSerializer.Serialize(persisted.DirectDownloadSnapshot).ShouldBe(JsonSerializer.Serialize(snapshot));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadTaskProgress>(),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Never()
            );
        fileSystem.File.Exists(partialPath).ShouldBe(partialLength >= 0);
        if (partialLength >= 0)
            (await fileSystem.File.ReadAllBytesAsync(partialPath, CancellationToken)).ShouldBe([
                .. Enumerable.Repeat((byte)7, partialLength),
            ]);
        fileSystem.File.Exists(snapshot.FileName).ShouldBeFalse();
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        key,
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadSpeedLimitProvider>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.Downloading)]
    public async Task ShouldNotStartOver_WhenShortArtifactResetIsInterrupted(DownloadStatus expectedStatus)
    {
        // Arrange
        var (task, snapshot, fs) = await CreateScenario(19);
        var key = task.ToKey();
        var db = IDbContext;
        var partial = snapshot.FileName + snapshot.DownloadingFileExtension;
        var bytes = await fs.File.ReadAllBytesAsync(partial, CancellationToken);
        bytes.Length.ShouldBe(19);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        var resetting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = new TaskCanceledException("Reset persistence was cancelled");
        var cancelledWrite = expectedStatus == DownloadStatus.Downloading;
        var downloader = new Mock<IDownloadService>(MockBehavior.Strict);
        downloader.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1).Verifiable(Times.Once());
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x =>
                x.Send(
                    new GetDirectDownloadUrlCommand(key.PlexServerId, key.PlexLibraryId, task.FileLocationUrl),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult("http://plex/resume.mkv", new PlexServerToken("token", 1, "Test"))
                )
            )
            .Verifiable(Times.Once());
        commands
            .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(task.DownloadDirectory, 32), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(It.IsAny<string>()))
            .Returns(Observable.Return(0L))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        using var real = Mock.Create<DownloadTaskUpdateDispatcher>();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(() => real.GetLifecycleRevision(key.Id))
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    0L,
                    DownloadStatus.Downloading,
                    CancellationToken.None,
                    null
                )
            )
            .Returns(() =>
                real.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    0L,
                    DownloadStatus.Downloading,
                    CancellationToken.None
                )
            )
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x => x.ResetProgressAsync(key, 1L, 32, CancellationToken))
            .Returns(async () =>
            {
                resetting.SetResult();
                await release.Task.WaitAsync(CancellationToken);
                if (cancelledWrite)
                    return Result.Fail(new ExceptionalError(cancellation));
                return await real.ResetProgressAsync(key, 1L, 32, CancellationToken);
            })
            .Verifiable(Times.Once());
        await using var sut = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloader.Object)
            )
        );

        sut.RetryTimeProvider = new RetryClock();

        // Act
        var pending = sut.Start(key, CancellationToken);
        try
        {
            await resetting.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            if (expectedStatus == DownloadStatus.Queued)
            {
                await real.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);
                await real.OnStatusChangedAsync(key, DownloadStatus.Queued, CancellationToken);
                real.GetLifecycleRevision(key.Id).ShouldBe(3L);
            }
            else if (!cancelledWrite)
            {
                (await db.SetDownloadStatus(key, DownloadStatus.Paused, DownloadStatus.Downloading)).ShouldBe(1);
                await db.DetermineDownloadStatus(key, CancellationToken);
            }
        }
        finally
        {
            release.TrySetResult();
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has503ServiceUnavailableError().ShouldBeFalse();
        if (cancelledWrite)
            result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(cancellation);
        else
            result.Errors.Single().ShouldBeOfType<DownloadSupersededError>();
        real.GetLifecycleRevision(key.Id).ShouldBe(expectedStatus == DownloadStatus.Queued ? 3L : 1L);
        result.Reasons.OfType<VerifiedDownload>().ShouldBeEmpty();
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DataTotal).ShouldBe(
            (key, expectedStatus, task.DataReceived, 32L)
        );
        (await db.GetDownloadStatusAsync(task.ToParentKey())).ShouldBe(expectedStatus);
        JsonSerializer.Serialize(saved.DirectDownloadSnapshot).ShouldBe(JsonSerializer.Serialize(snapshot));
        (await fs.File.ReadAllBytesAsync(partial, CancellationToken)).ShouldBe(bytes);
        fs.File.Exists(snapshot.FileName).ShouldBeFalse();
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        commands.Verify();
        commands.VerifyNoOtherCalls();
        Mock.Mock<IDownloadSpeedLimitProvider>().Verify();
        Mock.Mock<IDownloadManagerSettings>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldPreserveConfirmedRanges_WhenResumedTransferFailsBeforeProgressFlush(
        bool advanced,
        bool storageFailure
    )
    {
        // Arrange
        var (task, snapshot, fs) = await CreateScenario(32);
        var key = task.ToKey();
        task.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var bytes = await fs.File.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken);
        bytes.Length.ShouldBe(32);
        var scheduler = new System.Reactive.Concurrency.HistoricalScheduler();
        var clock = new RetryClock();
        Exception failure = storageFailure ? new IOException("Disk full") : new TaskCanceledException("Read timed out");
        var expectedAttempts = storageFailure ? 1 : 3;
        var expectedStatus = storageFailure ? DownloadStatus.StorageError : DownloadStatus.ServerUnreachable;
        var attempts = new List<(long First, long Second)>();
        var downloader = new Mock<IDownloadService>(MockBehavior.Strict);
        downloader.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(2).Verifiable(Times.Once());
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(It.IsAny<string>()))
            .Returns(Observable.Return(0L))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x =>
                x.Send(
                    new GetDirectDownloadUrlCommand(key.PlexServerId, key.PlexLibraryId, task.FileLocationUrl),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult("http://plex/resume.mkv", new PlexServerToken("token", 1, "Test"))
                )
            )
            .Verifiable(Times.Exactly(expectedAttempts));
        commands
            .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(task.DownloadDirectory, 20), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        void Report(long written, bool sample)
        {
            downloader.Raise(
                x => x.DownloadProgressChanged += null,
                downloader.Object,
                new DownloadProgressChangedEventArgs("Main")
                {
                    TotalBytesToReceive = 32,
                    ReceivedBytesSize = written,
                    BytesPerSecondSpeed = 4,
                }
            );
            if (sample)
                scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
        }
        downloader
            .Setup(x =>
                x.DownloadFileTaskAsync(
                    It.Is<DownloadPackage>(p => p.Urls.Single() == "http://plex/resume.mkv"),
                    CancellationToken
                )
            )
            .Returns<DownloadPackage, CancellationToken>(
                (package, _) =>
                {
                    attempts.Add((package.Chunks[0].Position, package.Chunks[1].Position));
                    if (attempts.Count == 1)
                    {
                        downloader
                            .SetupGet(x => x.Package)
                            .Returns(package)
                            .Verifiable(Times.Exactly(advanced ? 2 : 1));
                        if (advanced)
                        {
                            package.SaveProgress = 50;
                            package.Chunks[0].Position = 12;
                            Report(16, sample: true);
                        }
                        package.Chunks[0].Position = 16;
                        package.Chunks[1].Position = 12;
                        package.SaveProgress = 62.5;
                        Report(20, sample: false);
                    }
                    if (!storageFailure)
                        return Task.FromException<Stream>(failure);
                    downloader.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloader.Object,
                        new AsyncCompletedEventArgs(failure, false, package)
                    );
                    return Task.FromResult(Stream.Null);
                }
            )
            .Verifiable(Times.Exactly(expectedAttempts));
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        await using var sut = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher),
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloader.Object)
            )
        );
        sut.RetryTimeProvider = clock;
        sut.ProgressScheduler = scheduler;

        // Act
        var pending = sut.Start(key, CancellationToken);
        for (var i = 1; i < expectedAttempts; i++)
        {
            var delay = await clock.NextTimerAsync(CancellationToken);
            delay.DueTime.ShouldBe(TimeSpan.FromSeconds(3));
            delay.Advance(delay.DueTime);
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Has503ServiceUnavailableError().ShouldBe(!storageFailure);
        var exception = result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeOfType<IOException>();
        if (storageFailure)
            exception.ShouldBeSameAs(failure);
        else
            exception.InnerException.ShouldBeSameAs(failure);
        result.Successes.ShouldBeEmpty();
        var first = advanced ? 12L : 8L;
        attempts.ShouldBe(storageFailure ? [(8L, 4L)] : [(8L, 4L), (first, 4L), (first, 4L)]);
        var saved = (await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DataTotal, saved.Percentage).ShouldBe(
            (key, expectedStatus, 20L, 32L, 62.5m)
        );
        (saved.DownloadSpeed, saved.TimeRemaining).ShouldBe((0L, 0));
        (await IDbContext.GetDownloadStatusAsync(task.ToParentKey())).ShouldBe(expectedStatus);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(2L);
        var checkpoint = saved.DirectDownloadSnapshot.ShouldNotBeNull();
        (checkpoint.FileName, checkpoint.SaveProgress).ShouldBe(
            (snapshot.FileName, advanced ? 50 : snapshot.SaveProgress)
        );
        checkpoint
            .Chunks.Select(x => (x.Id, x.Start, x.End, x.Position))
            .ShouldBe([("first", 0L, 15L, first), ("second", 16L, 31L, 4L)]);
        (await fs.File.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        fs.File.Exists(snapshot.FileName).ShouldBeFalse();
        downloader.Verify();
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        commands.Verify();
        commands.VerifyNoOtherCalls();
        Mock.Mock<IDownloadManagerSettings>().Verify();
        Mock.Mock<IDownloadSpeedLimitProvider>().Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(32, 20, 8, 4)]
    [Arguments(32, 0, 16, 16)]
    [Arguments(32, 1, 16, 15)]
    [Arguments(32, 16, 16, 0)]
    [Arguments(-1, 32, 8, 4, true)]
    [Arguments(-1, 32, 8, 4)]
    [Arguments(19, 32, 8, 4)]
    [Arguments(20, 32, 8, 4)]
    [Arguments(31, 32, 8, 4)]
    [Arguments(32, 20, 8, 4, false, true)]
    [Arguments(32, 20, 8, 4, false, false, true)]
    [Arguments(32, 20, 8, 4, false, false, true, true)]
    public async Task ShouldFinishDownload_WhenResumeArtifactIsPartialOrAlreadyRenamed(
        int partialLength,
        long availableSpace,
        long firstPosition,
        long secondPosition,
        bool renamed = false,
        bool interrupted = false,
        bool legacy = false,
        bool conflictingPartial = false
    )
    {
        // Arrange
        var (task, snapshot, fileSystem) = await CreateScenario(
            partialLength,
            availableSpace,
            firstPosition,
            secondPosition,
            legacy
        );
        if (renamed)
            await fileSystem.File.WriteAllBytesAsync(snapshot.FileName, [.. Enumerable.Repeat((byte)7, 31)]);
        if (conflictingPartial)
            await fileSystem.File.WriteAllBytesAsync(
                task.DownloadFilePath,
                [.. Enumerable.Repeat((byte)91, 32)],
                CancellationToken
            );
        var restart = partialLength < snapshot.TotalFileSize;
        var remainingBytes = restart ? 32 : 32 - firstPosition - secondPosition;
        var directoryHandler = Mock.Create<EnsureDownloadDirectoryCommandHandler>();
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);
        var key = task.ToKey();
        var downloader = new Mock<IDownloadService>(MockBehavior.Strict);
        downloader.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var output = Enumerable.Range(1, 32).Select(x => (byte)x).ToArray();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<GetDirectDownloadUrlCommand>(c => c.PlexServerId == key.PlexServerId), CancellationToken)
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/resume.mkv",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnsureDownloadDirectoryCommand>(c =>
                        c.Directory == task.DownloadDirectory && c.FileSize == remainingBytes
                    ),
                    CancellationToken
                )
            )
            .Returns(
                (EnsureDownloadDirectoryCommand command, CancellationToken ct) =>
                    directoryHandler.ExecuteAsync(command, ct)
            )
            .Verifiable(remainingBytes == 0 ? Times.Never() : Times.Once());
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(It.IsAny<string>()))
            .Returns(Observable.Return(0L))
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.Downloading,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        var resetCompleted = false;
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.ResetProgressAsync(key, 4L, 32, CancellationToken))
            .Callback(() => resetCompleted = true)
            .ReturnsAsync(Result.Ok())
            .Verifiable(restart ? Times.Once() : Times.Never());
        var interruption = new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
        Result? reported = null;
        if (conflictingPartial)
        {
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Setup(x =>
                    x.TryChangeStatusAsync(
                        key,
                        DownloadStatus.Downloading,
                        4L,
                        DownloadStatus.Error,
                        CancellationToken.None,
                        It.IsAny<Result>()
                    )
                )
                .Callback<DownloadTaskKey, DownloadStatus, long, DownloadStatus, CancellationToken, Result?>(
                    (_, _, _, _, _, failure) => reported = failure
                )
                .ReturnsAsync((true, Result.Ok()))
                .Verifiable(Times.Once());
        }
        else if (interrupted)
        {
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Setup(x =>
                    x.TryChangeStatusAsync(
                        key,
                        DownloadStatus.Downloading,
                        4L,
                        DownloadStatus.ServerUnreachable,
                        CancellationToken.None,
                        It.Is<Result>(r => r.Errors.OfType<ExceptionalError>().Single().Exception == interruption)
                    )
                )
                .ReturnsAsync((true, Result.Ok()))
                .Verifiable(Times.Once());
        }
        else
        {
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Setup(x =>
                    x.TryChangeStatusAsync(
                        key,
                        DownloadStatus.Downloading,
                        restart ? 5L : 4L,
                        DownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    )
                )
                .ReturnsAsync((true, Result.Ok()))
                .Verifiable(Times.Once());
        }
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    key,
                    It.Is<DownloadTaskProgress>(p =>
                        p.LifecycleRevision == (restart ? 5L : 4L)
                        && p.DataTotal == 32
                        && p.DataReceived == 32
                        && p.Percentage == 100
                    ),
                    It.Is<DirectDownloadSnapshot>(s => s.FileName == task.DownloadFilePath.RemoveReapTempSuffix())
                )
            )
            .Verifiable(interrupted || conflictingPartial ? Times.Never() : Times.Once());
        downloader
            .Setup(x =>
                x.DownloadFileTaskAsync(
                    It.Is<DownloadPackage>(p =>
                        p.Chunks[0].Position == firstPosition
                        && p.Chunks[1].Position == secondPosition
                        && p.Urls.Single() == "http://plex/resume.mkv"
                    ),
                    CancellationToken
                )
            )
            .Returns<DownloadPackage, CancellationToken>(
                async (package, _) =>
                {
                    package.FileName.ShouldBe(snapshot.FileName);
                    if (interrupted)
                        package.Chunks[0].Position = 12;
                    else if (legacy)
                    {
                        fileSystem.File.Move(package.FileName + package.DownloadingFileExtension, package.FileName);
                        await fileSystem.File.WriteAllBytesAsync(package.FileName, output, CancellationToken);
                    }
                    else
                        await fileSystem.File.WriteAllBytesAsync(task.DownloadFilePath, output, CancellationToken);
                    downloader.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloader.Object,
                        new AsyncCompletedEventArgs(interrupted ? interruption : null, false, package)
                    );
                    return Stream.Null;
                }
            )
            .Verifiable(restart ? Times.Never() : Times.Once());
        if (restart)
            downloader
                .Setup(x => x.DownloadFileTaskAsync("http://plex/resume.mkv", snapshot.FileName, CancellationToken))
                .Returns(async () =>
                {
                    resetCompleted.ShouldBeTrue();
                    await fileSystem.File.WriteAllBytesAsync(task.DownloadFilePath, output, CancellationToken);
                    fileSystem.File.Move(task.DownloadFilePath, snapshot.FileName, true);
                    var package = new DownloadPackage { FileName = snapshot.FileName, TotalFileSize = output.Length };
                    downloader.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloader.Object,
                        new AsyncCompletedEventArgs(null, false, package)
                    );
                })
                .Verifiable(Times.Once());
        await using var sut = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloader.Object)
            )
        );

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        if (conflictingPartial)
        {
            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
            result.Errors.ShouldHaveSingleItem().Message.ShouldContain("Both completed and partial files exist");
            result.Reasons.OfType<VerifiedDownload>().ShouldBeEmpty();
            reported.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
            (await fileSystem.File.ReadAllBytesAsync(snapshot.FileName, CancellationToken)).ShouldBe(output);
            (await fileSystem.File.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(
                Enumerable.Repeat((byte)91, 32).ToArray()
            );
            fileSystem.File.Exists(task.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeFalse();
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Verify(
                    x =>
                        x.OnProgressUpdated(
                            It.IsAny<DownloadTaskKey>(),
                            It.IsAny<DownloadTaskProgress>(),
                            It.IsAny<DirectDownloadSnapshot?>()
                        ),
                    Times.Never()
                );
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Verify(
                    x =>
                        x.TryChangeStatusAsync(
                            key,
                            It.IsAny<DownloadStatus>(),
                            It.IsAny<long>(),
                            DownloadStatus.DownloadFinished,
                            It.IsAny<CancellationToken>(),
                            It.IsAny<Result?>()
                        ),
                    Times.Never()
                );
        }
        else if (interrupted)
        {
            result.IsFailed.ShouldBeTrue();
            result.Errors.Count.ShouldBe(1);
            result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(interruption);
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Verify(
                    x =>
                        x.PersistProgressAsync(
                            key,
                            It.IsAny<DownloadTaskProgress>(),
                            It.IsAny<DirectDownloadSnapshot?>(),
                            It.IsAny<CancellationToken>()
                        ),
                    Times.Never()
                );
            fileSystem.File.Exists(snapshot.FileName).ShouldBeFalse();
            (await fileSystem.File.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(
                Enumerable.Repeat((byte)7, 32).ToArray()
            );
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Verify(
                    x =>
                        x.TryChangeStatusAsync(
                            key,
                            It.IsAny<DownloadStatus>(),
                            It.IsAny<long>(),
                            DownloadStatus.DownloadFinished,
                            It.IsAny<CancellationToken>(),
                            It.IsAny<Result?>()
                        ),
                    Times.Never()
                );
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            (
                await fileSystem.File.ReadAllBytesAsync(
                    legacy ? task.DownloadFilePath.RemoveReapTempSuffix()
                        : restart ? snapshot.FileName
                        : task.DownloadFilePath,
                    CancellationToken
                )
            ).ShouldBe(output);
        }
        if (legacy && !conflictingPartial)
        {
            fileSystem.File.Exists(snapshot.FileName).ShouldBeFalse();
            fileSystem.File.Exists(task.DownloadFilePath).ShouldBeFalse();
        }
        if (renamed || legacy)
            fileSystem.File.Exists(snapshot.FileName + snapshot.DownloadingFileExtension).ShouldBeFalse();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        key,
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.StorageError,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            restart ? Times.Once() : Times.Never()
        );
        downloader.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadSpeedLimitProvider>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(ResumeSpaceScenario.Partial, 19, 20)]
    [Arguments(ResumeSpaceScenario.ShortArtifact, 31, 32)]
    [Arguments(ResumeSpaceScenario.ShrunkAfterPreflight, 20, 32)]
    [Arguments(ResumeSpaceScenario.Fresh, 31, 32)]
    [Arguments(ResumeSpaceScenario.NoChunks, 31, 32)]
    [Arguments(ResumeSpaceScenario.NoRanges, 31, 32)]
    [Arguments(ResumeSpaceScenario.SizeMismatch, 31, 32)]
    public async Task ShouldPreservePartialFileWithoutStarting_WhenFreeSpaceIsLessThanRequiredBytes(
        ResumeSpaceScenario scenario,
        long availableSpace,
        long expectedRequiredBytes
    )
    {
        // Arrange
        var (task, snapshot, fileSystem) = await CreateScenario(
            scenario == ResumeSpaceScenario.ShortArtifact ? 20 : 32,
            availableSpace
        );
        var key = task.ToKey();
        var dbContext = IDbContext;
        var taskId = task.Id;
        var savedSnapshot = CreateSpaceSnapshot(snapshot, scenario);
        var shrunk = scenario == ResumeSpaceScenario.ShrunkAfterPreflight;
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == taskId)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.DirectDownloadSnapshot, savedSnapshot), CancellationToken);
        var before = await fileSystem.File.ReadAllBytesAsync(
            snapshot.FileName + snapshot.DownloadingFileExtension,
            CancellationToken
        );
        var directoryHandler = Mock.Create<EnsureDownloadDirectoryCommandHandler>();
        var downloader = new Mock<IDownloadService>(MockBehavior.Strict);
        downloader.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<GetDirectDownloadUrlCommand>(c => c.PlexServerId == task.PlexServerId), CancellationToken)
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/resume.mkv",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            )
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Once());
        if (shrunk)
        {
            before.Length.ShouldBe(32);
            Mock.Mock<ICommandExecutor>()
                .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(task.DownloadDirectory, 20), CancellationToken))
                .Returns<EnsureDownloadDirectoryCommand, CancellationToken>(
                    async (command, ct) =>
                    {
                        var check = await directoryHandler.ExecuteAsync(command, ct);
                        check.IsSuccess.ShouldBeTrue();
                        await fileSystem.File.WriteAllBytesAsync(task.DownloadFilePath, before[..20], ct);
                        return check;
                    }
                )
                .Verifiable(Times.Once());
            Mock.Mock<IDownloadSpeedLimitProvider>()
                .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(It.IsAny<string>()))
                .Returns(Observable.Return(0L));
            dispatcher
                .Setup(x =>
                    x.TryChangeStatusAsync(
                        key,
                        DownloadStatus.Queued,
                        3L,
                        DownloadStatus.Downloading,
                        CancellationToken.None,
                        null
                    )
                )
                .ReturnsAsync((true, Result.Ok()));
        }
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnsureDownloadDirectoryCommand>(c =>
                        c.Directory == task.DownloadDirectory && c.FileSize == expectedRequiredBytes
                    ),
                    CancellationToken
                )
            )
            .Returns(
                (EnsureDownloadDirectoryCommand command, CancellationToken ct) =>
                    directoryHandler.ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    shrunk ? DownloadStatus.Downloading : DownloadStatus.Queued,
                    shrunk ? 4L : 3L,
                    DownloadStatus.StorageError,
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1)
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        await using var sut = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloader.Object)
            )
        );

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<DownloadDirectoryStorageError>()
            .Message.ShouldContain("not enough space");
        result.Reasons.OfType<VerifiedDownload>().ShouldBeEmpty();
        (
            await fileSystem.File.ReadAllBytesAsync(
                snapshot.FileName + snapshot.DownloadingFileExtension,
                CancellationToken
            )
        ).ShouldBe(shrunk ? before[..20] : before);
        fileSystem.File.Exists(snapshot.FileName).ShouldBeFalse();
        var persisted = await dbContext.GetDownloadTaskFileAsync(key, CancellationToken);
        persisted.ShouldNotBeNull();
        JsonSerializer.Serialize(persisted.DirectDownloadSnapshot).ShouldBe(JsonSerializer.Serialize(savedSnapshot));
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        downloader.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        key,
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.Downloading,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                shrunk ? Times.Once() : Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x => x.ResetProgressAsync(key, It.IsAny<long>(), It.IsAny<long>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        key,
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    public enum ResumeSpaceScenario
    {
        Partial,
        ShortArtifact,
        ShrunkAfterPreflight,
        Fresh,
        NoChunks,
        NoRanges,
        SizeMismatch,
    }

    private static DirectDownloadSnapshot? CreateSpaceSnapshot(
        DirectDownloadSnapshot snapshot,
        ResumeSpaceScenario scenario
    ) =>
        scenario switch
        {
            ResumeSpaceScenario.Fresh => null,
            ResumeSpaceScenario.NoChunks => snapshot with { Chunks = [] },
            ResumeSpaceScenario.NoRanges => snapshot with { IsSupportDownloadInRange = false },
            ResumeSpaceScenario.SizeMismatch => snapshot with
            {
                TotalFileSize = 64,
                Chunks = [snapshot.Chunks[0], snapshot.Chunks[1] with { End = 63 }],
            },
            _ => snapshot,
        };

    private async Task<(
        DownloadTaskMovieFile Task,
        DirectDownloadSnapshot Snapshot,
        IFileSystem FileSystem
    )> CreateScenario(
        int partialLength,
        long availableSpace = 1024,
        long firstPosition = 8,
        long secondPosition = 4,
        bool legacy = false
    )
    {
        await SetupDatabase(51001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        SetupFileSystem(fs =>
            fs.AddDrive(
                "/",
                new MockDriveData
                {
                    IsReady = true,
                    DriveType = DriveType.Fixed,
                    AvailableFreeSpace = availableSpace,
                }
            )
        );
        SetupDependencies(builder =>
            builder.Register(ctx => ctx.Resolve<IFileSystem>().FileInfo).As<IFileInfoFactory>()
        );
        var fileSystem = Mock.Container.Resolve<IFileSystem>();
        var dbContext = IDbContext;
        var task = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        if (legacy)
        {
            task.FileName = new string('あ', 90) + ".mkv";
            task.DownloadFilePath.ShouldNotBe(
                Path.Combine(task.DownloadDirectory, task.FileName + FilePathExtensions.TempDownloadFileSuffix)
            );
        }
        var snapshot = new DirectDownloadSnapshot
        {
            SaveProgress = (firstPosition + secondPosition) * 100.0 / 32,
            Status = (int)Downloader.DownloadStatus.Stopped,
            Urls = ["http://old-plex/resume.mkv"],
            TotalFileSize = 32,
            FileName = Path.Combine(task.DownloadDirectory, task.FileName),
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            IsSupportDownloadInRange = true,
            Chunks =
            [
                new DirectDownloadSnapshotChunk
                {
                    Id = "first",
                    Start = 0,
                    End = 15,
                    Position = firstPosition,
                    MaxTryAgainOnFailure = 3,
                    Timeout = 1000,
                },
                new DirectDownloadSnapshotChunk
                {
                    Id = "second",
                    Start = 16,
                    End = 31,
                    Position = secondPosition,
                    MaxTryAgainOnFailure = 3,
                    Timeout = 1000,
                },
            ],
        };
        var taskId = task.Id;
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == taskId)
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(p => p.DirectDownloadSnapshot, snapshot)
                        .SetProperty(p => p.DataTotal, 32)
                        .SetProperty(p => p.FileName, task.FileName),
                CancellationToken
            );
        task = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        fileSystem.Directory.CreateDirectory(task.DownloadDirectory);
        if (partialLength >= 0)
            await fileSystem.File.WriteAllBytesAsync(
                snapshot.FileName + snapshot.DownloadingFileExtension,
                [.. Enumerable.Repeat((byte)7, partialLength)]
            );
        return (task, snapshot, fileSystem);
    }
}
