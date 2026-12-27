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
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(owner.ToKey(), DownloadStatus.Downloading, CancellationToken.None))
            .Returns(Task.CompletedTask);
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(owner.ToKey(), DownloadStatus.DownloadFinished, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.OnStatusChangedAsync(
                    rejected.ToKey(),
                    DownloadStatus.StorageError,
                    It.IsAny<Result>(),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    key,
                    DownloadStatus.StorageError,
                    It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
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
                x => x.OnStatusChangedAsync(key, DownloadStatus.DownloadFinished, It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadSpeedLimitProvider>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(32, 20, 8, 4)]
    [Arguments(32, 0, 16, 16)]
    [Arguments(32, 1, 16, 15)]
    [Arguments(32, 16, 16, 0)]
    [Arguments(-1, 32, 8, 4, true)]
    [Arguments(-1, 32, 8, 4)]
    [Arguments(19, 32, 8, 4)]
    [Arguments(32, 20, 8, 4, false, true)]
    [Arguments(32, 20, 8, 4, false, false, true)]
    public async Task ShouldFinishDownload_WhenResumeArtifactIsPartialOrAlreadyRenamed(
        int partialLength,
        long availableSpace,
        long firstPosition,
        long secondPosition,
        bool renamed = false,
        bool interrupted = false,
        bool legacy = false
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
        var restart = partialLength < 16 + secondPosition;
        var remainingBytes = restart ? 32 : 32 - firstPosition - secondPosition;
        var directoryHandler = new EnsureDownloadDirectoryCommandHandler(fileSystem.Path, fileSystem.Directory);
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var resetCompleted = false;
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.ResetProgressAsync(key, 32, CancellationToken))
            .Callback(() => resetCompleted = true)
            .ReturnsAsync(Result.Ok())
            .Verifiable(restart ? Times.Once() : Times.Never());
        var interruption = new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
        if (interrupted)
        {
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Setup(x =>
                    x.OnStatusChangedAsync(
                        key,
                        DownloadStatus.ServerUnreachable,
                        It.Is<Result>(r => r.Errors.OfType<ExceptionalError>().Single().Exception == interruption),
                        CancellationToken.None
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        }
        else
        {
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Setup(x => x.OnStatusChangedAsync(key, DownloadStatus.DownloadFinished, CancellationToken.None))
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        }
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    key,
                    It.Is<DownloadTaskProgress>(p => p.DataTotal == 32 && p.DataReceived == 32 && p.Percentage == 100),
                    It.IsAny<DirectDownloadSnapshot>()
                )
            )
            .Verifiable(interrupted ? Times.Never() : Times.Once());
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
        if (interrupted)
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
                    x => x.OnStatusChangedAsync(key, DownloadStatus.DownloadFinished, CancellationToken.None),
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
        if (legacy)
            fileSystem.File.Exists(snapshot.FileName).ShouldBeFalse();
        if (renamed || legacy)
            fileSystem.File.Exists(snapshot.FileName + snapshot.DownloadingFileExtension).ShouldBeFalse();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        key,
                        DownloadStatus.StorageError,
                        It.IsAny<Result>(),
                        It.IsAny<CancellationToken>()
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
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == taskId)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.DirectDownloadSnapshot, savedSnapshot), CancellationToken);
        var before = await fileSystem.File.ReadAllBytesAsync(
            snapshot.FileName + snapshot.DownloadingFileExtension,
            CancellationToken
        );
        var directoryHandler = new EnsureDownloadDirectoryCommandHandler(fileSystem.Path, fileSystem.Directory);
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    key,
                    DownloadStatus.StorageError,
                    It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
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
        result.Errors.Single().Message.ShouldContain("not enough space");
        (
            await fileSystem.File.ReadAllBytesAsync(
                snapshot.FileName + snapshot.DownloadingFileExtension,
                CancellationToken
            )
        ).ShouldBe(before);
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
                x => x.OnStatusChangedAsync(key, DownloadStatus.Downloading, It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    public enum ResumeSpaceScenario
    {
        Partial,
        ShortArtifact,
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
