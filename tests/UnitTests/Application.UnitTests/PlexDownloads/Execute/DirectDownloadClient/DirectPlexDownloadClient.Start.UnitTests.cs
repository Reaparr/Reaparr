using System.ComponentModel;
using System.Diagnostics;
using System.Reactive.Concurrency;
using Downloader;
using Microsoft.Extensions.Hosting;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using DomainDownloadStatus = Reaparr.Domain.DownloadStatus;
using HttpStatusCode = System.Net.HttpStatusCode;

namespace Reaparr.Application.UnitTests;

public class DirectPlexDownloadClientStartUnitTests : BaseUnitTest<DirectPlexDownloadClient>
{
    public enum CompletionFailureKind
    {
        Timeout,
        NetworkTimeoutMessage,
        TimedOutMessage,
        Storage,
        UnauthorizedStorage,
        WrappedUnauthorizedStorage,
        HttpRequest,
        HttpServiceUnavailable,
        HttpConnectionFailure,
        HttpUnauthorized,
        HttpIoException,
        IncompleteDownload,
        StorageException,
        Argument,
        NotSupported,
        Format,
        Unknown,
    }

    public enum DirectFailureKind
    {
        HttpRequest,
        HttpUnauthorized,
        Storage,
        IncompleteDownload,
        Unknown,
    }

    // -------------------------------------------------------------------------
    // Shared helpers
    // -------------------------------------------------------------------------

    private static DownloadPackage MakeDownloadPackage(long totalBytes = 10 * 1024) =>
        new()
        {
            TotalFileSize = totalBytes,
            Status = Downloader.DownloadStatus.Completed,
            FileName = "test.mp4",
            Urls = ["http://plex/test.mp4"],
        };

    /// <summary>
    /// Creates a mock IDownloadService whose DownloadFileTaskAsync(url, path, ct) raises a single
    /// DownloadProgressChanged event and then a successful DownloadFileCompleted event.
    /// The Package property and UserState on the completed event are both populated so that
    /// the production DownloadFileCompleted handler does not throw a NullReferenceException.
    /// </summary>
    private static void SetupVerifiedFile(
        Mock<IFile> fileMock,
        Mock<IFileInfoFactory> fileInfoFactoryMock,
        string path,
        long size
    )
    {
        var fileInfoMock = new Mock<IFileInfo>();
        fileInfoMock.Setup(x => x.Length).Returns(size);

        fileMock.Setup(x => x.Exists(path)).Returns(true);
        fileMock
            .Setup(x => x.ReadAllBytes(path))
            .Throws(new InvalidOperationException("File length verification must not read the file contents."));
        fileInfoFactoryMock.Setup(x => x.New(It.IsAny<string>())).Returns(fileInfoMock.Object);
    }

    private Mock<IDownloadService> BuildSuccessDownloadServiceMock(
        long totalBytes = 10 * 1024,
        Mock<IFile>? fileMock = null,
        Mock<IFileInfoFactory>? fileInfoFactoryMock = null
    )
    {
        var package = MakeDownloadPackage(totalBytes);
        fileMock ??= new Mock<IFile>();
        fileInfoFactoryMock ??= new Mock<IFileInfoFactory>();
        var mock = new Mock<IDownloadService>();
        mock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        mock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        mock.Setup(x => x.Package).Returns(package);

        mock.Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, fileInfoFactoryMock, targetPath, totalBytes);

                    mock.Raise(
                        x => x.DownloadProgressChanged += null,
                        mock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = totalBytes,
                            ReceivedBytesSize = totalBytes,
                            BytesPerSecondSpeed = 1024,
                        }
                    );
                    mock.Raise(
                        x => x.DownloadFileCompleted += null,
                        mock.Object,
                        // UserState must be a DownloadPackage — the production handler casts it
                        new AsyncCompletedEventArgs(null, false, package)
                    );
                    return Task.CompletedTask;
                }
            );

        return mock;
    }

    private DirectPlexDownloadClient CreateSut(
        Mock<IDownloadService> downloadServiceMock,
        Mock<IFile>? fileMock = null,
        Mock<IFileInfoFactory>? fileInfoFactoryMock = null
    )
    {
        fileMock ??= new Mock<IFile>();
        fileInfoFactoryMock ??= Mock.Mock<IFileInfoFactory>();
        return Mock.Create<DirectPlexDownloadClient>(
            new TypedParameter(typeof(IFile), fileMock.Object),
            new TypedParameter(typeof(IFileInfoFactory), fileInfoFactoryMock.Object),
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloadServiceMock.Object)
            )
        );
    }

    private void SetupDownloadClaim()
    {
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(It.IsAny<Guid>())).Returns(3L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DomainDownloadStatus.Queued,
                    3L,
                    DomainDownloadStatus.Downloading,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
    }

    private IDownloadTaskUpdateDispatcher SetupRetryDispatcher(DownloadTaskKey key)
    {
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        return Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
    }

    private void SetupSuccessfulDownload()
    {
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
    }

    private void SetupCommandExecutor()
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<ICommand<Result>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/file.mkv",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            );
    }

    private void SetupSpeedLimitMocks(string serverMachineIdentifier, int speedLimit = 1000)
    {
        // IDownloadManagerSettings.DownloadSegments is read in the SUT constructor
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);

        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(serverMachineIdentifier))
            .Returns(Observable.Return(checked((long)speedLimit * 1024)));
    }

    // -------------------------------------------------------------------------
    // Tests
    // -------------------------------------------------------------------------

    [Test]
    public async Task ShouldReturnSuccessResult_WhenSetupAndStartedSuccessfully()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(82345, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(0);

        SetupCommandExecutor();
        var attemptNumber = 0;
        var configuredSegments = 0;
        var attemptSegments = 0;
        long effectiveSpeedLimitBytes = 0;
        DownloadTaskFileBase? attemptDownloadTask = null;
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.StartDirectDownloadAttempt(
                    It.IsAny<DownloadTaskFileBase>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<long>()
                )
            )
            .Callback<DownloadTaskFileBase, int, int, int, long>(
                (task, attempt, configured, segments, speedLimit) =>
                {
                    attemptDownloadTask = task;
                    attemptNumber = attempt;
                    configuredSegments = configured;
                    attemptSegments = segments;
                    effectiveSpeedLimitBytes = speedLimit;
                }
            )
            .Returns((Activity?)null);

        // Act
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var sut = CreateSut(
            BuildSuccessDownloadServiceMock(downloadTask.DataTotal, fileMock, fileInfoFactoryMock),
            fileMock,
            fileInfoFactoryMock
        );

        var startResult = await sut.Start(downloadTask.ToKey(), CancellationToken);
        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        startResult
            .Reasons.OfType<VerifiedDownload>()
            .ShouldHaveSingleItem()
            .SizeBytes.ShouldBe(downloadTask.DataTotal);
        attemptDownloadTask.ShouldNotBeNull();
        attemptDownloadTask!.Id.ShouldBe(downloadTask.Id);
        attemptNumber.ShouldBe(1);
        attemptSegments.ShouldBe(1);
        configuredSegments.ShouldBe(0);
        effectiveSpeedLimitBytes.ShouldBe(1000L * 1024);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<CancellationToken>(),
                        It.IsNotNull<Result>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldEnsureDownloadDirectoryExists_WhenStartingDownload()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(82346, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        EnsureDownloadDirectoryCommand? ensureDirectoryCommand = null;

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<ICommand<Result>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        Mock.Mock<ICommandExecutor>()
            .Setup(m =>
                m.Send(
                    It.Is<ICommand<Result>>(cmd => cmd is EnsureDownloadDirectoryCommand),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<ICommand<Result>, CancellationToken>(
                (command, _) => ensureDirectoryCommand = (EnsureDownloadDirectoryCommand)command
            )
            .ReturnsAsync(Result.Ok());

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/file.mkv",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            );

        // Act
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var sut = CreateSut(
            BuildSuccessDownloadServiceMock(downloadTask.DataTotal, fileMock, fileInfoFactoryMock),
            fileMock,
            fileInfoFactoryMock
        );
        var startResult = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        ensureDirectoryCommand.ShouldNotBeNull();
        ensureDirectoryCommand!.Directory.ShouldBe(downloadTask.DownloadDirectory);
        ensureDirectoryCommand.FileSize.ShouldBe(downloadTask.DataTotal);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(12)]
    [Arguments(247)]
    public async Task ShouldStartDownloaderWithFinalPath_WhenTempExtensionIsConfigured(int nameLength)
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(82347, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        downloadTask.FileName = new string('a', nameLength - 4) + ".mkv";
        await dbContext.SaveChangesAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var fileMock = new Mock<IFile>();
        var package = MakeDownloadPackage(downloadTask.DataTotal);
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(package);

        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);

                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, package)
                    );
                    return Task.CompletedTask;
                }
            );

        var sut = CreateSut(downloadServiceMock, fileMock);

        // Act
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        result.Errors.Count.ShouldBe(0);
        var expectedFinalPath = downloadTask.DownloadFilePath.RemoveReapTempSuffix();
        Path.GetFileName(downloadTask.DownloadFilePath).Length.ShouldBeLessThanOrEqualTo(255);
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), expectedFinalPath, It.IsAny<CancellationToken>()),
            Times.Once
        );
        downloadServiceMock.Verify(
            x =>
                x.DownloadFileTaskAsync(
                    It.IsAny<string>(),
                    downloadTask.DownloadFilePath,
                    It.IsAny<CancellationToken>()
                ),
            Times.Never
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public void ShouldDisableDownloaderDiskSizePrecheck_WhenCreatingDownloadService()
    {
        // Arrange
        DownloadConfiguration? capturedConfig = null;
        var downloadServiceMock = new Mock<IDownloadService>();

        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);

        // Act
        _ = Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(
                    config =>
                    {
                        capturedConfig = config;
                        return downloadServiceMock.Object;
                    }
                )
            )
        );

        // Assert
        capturedConfig.ShouldNotBeNull();
        capturedConfig!.CheckDiskSizeBeforeDownload.ShouldBeFalse();
    }

    [Test]
    public async Task ShouldReturnEntityNotFoundError_WhenDownloadTaskKeyDoesNotExist()
    {
        // Arrange
        await SetupDatabase(11111, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });

        var nonExistentKey = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };

        // IDownloadManagerSettings.DownloadSegments is read in the SUT constructor
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);

        SetupCommandExecutor();

        // Act
        var sut = CreateSut(BuildSuccessDownloadServiceMock());
        var result = await sut.Start(nonExistentKey, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldContain(e => e.Message.Contains(nameof(DownloadTaskGeneric)));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenGetDownloadUrlFailsDueToNoServerConnections()
    {
        // Arrange
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );

        await SetupDatabase(22222, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);

        // Remove all server connections so GetDownloadUrl cannot choose a connection
        var connections = await dbContext.PlexServerConnections.ToListAsync(CancellationToken);
        dbContext.PlexServerConnections.RemoveRange(connections);
        await dbContext.SaveChangesAsync(CancellationToken);

        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail<GetDirectDownloadUrlResult>("No available Plex server connection"));

        // Act
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var sut = CreateSut(
            BuildSuccessDownloadServiceMock(downloadTask.DataTotal, fileMock, fileInfoFactoryMock),
            fileMock,
            fileInfoFactoryMock
        );
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("No available Plex server connection");
        (await IDbContext.GetDownloadStatusAsync(downloadTask.ToKey())).ShouldBe(DomainDownloadStatus.Error);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("full", DomainDownloadStatus.StorageError)]
    [Arguments("denied", DomainDownloadStatus.Paused)]
    [Arguments("invalid", DomainDownloadStatus.Paused)]
    [Arguments("too-long", DomainDownloadStatus.Paused)]
    public async Task ShouldPersistStorageFailureStatus_WhenDirectoryPreparationFails(
        string reason,
        DomainDownloadStatus expected
    )
    {
        // Arrange
        await SetupDatabase(33333, config => config.MovieDownloadTasksCount = 1);
        var task = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = task.ToKey();
        task.DataTotal.ShouldBeGreaterThan(0);
        var directory = task.DownloadDirectory;
        var create = Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory));
        var failure = new IOException("Disk full");
        if (reason == "denied")
            create.Throws<UnauthorizedAccessException>();
        else if (reason == "invalid")
            create.Throws<ArgumentException>();
        else if (reason == "too-long")
            create.Throws<PathTooLongException>();
        else
            create.Throws(failure);
        var handler = Mock.Create<EnsureDownloadDirectoryCommandHandler>();
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    new GetDirectDownloadUrlCommand(task.PlexServerId, task.PlexLibraryId, task.FileLocationUrl),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/file.mkv",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(directory, task.DataTotal), CancellationToken))
            .Returns(
                (EnsureDownloadDirectoryCommand command, CancellationToken ct) => handler.ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DomainDownloadStatus.Queued,
                    3L,
                    expected,
                    CancellationToken.None,
                    It.IsAny<Result>()
                )
            )
            .ReturnsAsync((true, Result.Ok()));
        var downloader = new Mock<IDownloadService>(MockBehavior.Strict);
        downloader.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        await using var sut = CreateSut(downloader);

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Message.ShouldContain(directory);
        if (reason == "full")
            error
                .ShouldBeOfType<DownloadDirectoryStorageError>()
                .Reasons.ShouldHaveSingleItem()
                .ShouldBeOfType<ExceptionalError>()
                .Exception.ShouldBeSameAs(failure);
        else if (reason == "denied")
            error.ShouldBeOfType<DownloadDirectoryAccessDeniedError>();
        else
            error.ShouldBeOfType<DownloadDirectoryInvalidPathError>();
        dispatcher.Verify();
        dispatcher.Verify(
            x => x.TryChangeStatusAsync(key, DomainDownloadStatus.Queued, 3L, expected, CancellationToken.None, result),
            Times.Once()
        );
        dispatcher.VerifyNoOtherCalls();
        executor.Verify();
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        downloader.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldTransitionThroughDownloadingStatus_WhenDownloadStartedEventFires()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(44444, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        SetupCommandExecutor();

        var fileMock = new Mock<IFile>();
        var dlPackage = MakeDownloadPackage(downloadTask.DataTotal);
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(dlPackage);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                async (_, targetPath, cancellationToken) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);

                    // DownloadStarted fires before DownloadProgressChanged in a real download
                    downloadServiceMock.Raise(
                        x => x.DownloadStarted += null,
                        downloadServiceMock.Object,
                        new DownloadStartedEventArgs("test.mkv", 10 * 1024)
                    );

                    // Allow async subscription handlers a moment to process
                    await Task.Delay(100, cancellationToken);
                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = 10 * 1024,
                            ReceivedBytesSize = 10 * 1024,
                            BytesPerSecondSpeed = 1024,
                        }
                    );
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, dlPackage)
                    );
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock);
        var startResult = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldSetDownloadingStatus_BeforeInvokingDownloadFileTaskAsync()
    {
        // Arrange
        var downloadingStatusWasSetBeforeDownloadStarted = false;

        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DomainDownloadStatus.Queued,
                    3L,
                    DomainDownloadStatus.Downloading,
                    CancellationToken.None,
                    null
                )
            )
            .Callback(() => downloadingStatusWasSetBeforeDownloadStarted = true)
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(84337, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var package = MakeDownloadPackage(downloadTask.DataTotal);
        var fileMock = new Mock<IFile>();
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    downloadingStatusWasSetBeforeDownloadStarted.ShouldBeTrue();
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, package)
                    );
                    return Task.CompletedTask;
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock);
        var startResult = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Queued,
                        3L,
                        DomainDownloadStatus.Downloading,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldApplySpeedLimitFromObservable_WhenSpeedLimitObservableEmitsValue()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(55555, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long> { [serverMachineIdentifier] = 1000L * 1024 }
        );

        // IDownloadManagerSettings.DownloadSegments is read in the SUT constructor
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);

        DownloadConfiguration? capturedConfig = null;

        var fileMock = new Mock<IFile>();
        var speedPackage = MakeDownloadPackage(downloadTask.DataTotal);
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(speedPackage);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                async (_, targetPath, cancellationToken) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);
                    capturedConfig.ShouldNotBeNull();
                    capturedConfig.MaximumBytesPerSecond.ShouldBe(1000L * 1024);
                    speedLimits.SetScheduledDownloadSpeedLimits(
                        new Dictionary<string, long> { [serverMachineIdentifier] = 2000L * 1024 }
                    );
                    capturedConfig.MaximumBytesPerSecond.ShouldBe(2000L * 1024);

                    await Task.Delay(50, cancellationToken); // allow observable subscriptions to run
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, speedPackage)
                    );
                }
            );

        SetupCommandExecutor();

        var sut = Mock.Create<DirectPlexDownloadClient>(
            new TypedParameter(typeof(IFile), fileMock.Object),
            new NamedParameter("speedLimits", speedLimits),
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(
                    config =>
                    {
                        capturedConfig = config;
                        return downloadServiceMock.Object;
                    }
                )
            )
        );

        // Act
        await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert — last emitted speed limit (2000 KB/s) is written to the configuration
        capturedConfig.ShouldNotBeNull();
        capturedConfig!.MaximumBytesPerSecond.ShouldBe(2000L * 1024);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(1, true)]
    [Arguments(0, false)]
    public async Task ShouldOnlyCallResumeOverload_WhenDirectDownloadSnapshotContainsChunks(
        int snapshotChunkCount,
        bool shouldResume
    )
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(66666, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);

        // Seed a resume snapshot — simulates a previously paused download
        var snapshot = new DirectDownloadSnapshot
        {
            SaveProgress = 0.5,
            Status = (int)Downloader.DownloadStatus.Running,
            Urls = ["http://old-plex-url/file.mkv"],
            TotalFileSize = downloadTask.DataTotal,
            FileName = downloadTask.FileName,
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            Chunks = Enumerable
                .Range(0, snapshotChunkCount)
                .Select(_ => new DirectDownloadSnapshotChunk
                {
                    Id = "resume",
                    Start = 0,
                    End = downloadTask.DataTotal - 1,
                    Position = downloadTask.DataTotal / 2,
                    MaxTryAgainOnFailure = 3,
                    Timeout = 1000,
                })
                .ToList(),
            IsSupportDownloadInRange = true,
        };

        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == downloadTask.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.DirectDownloadSnapshot, snapshot), CancellationToken);

        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        DownloadPackage? capturedPackage = null;
        var fileMock = new Mock<IFile>();
        var resumePackage = MakeDownloadPackage(downloadTask.DataTotal);
        var attempt = new Activity("DirectDownloadAttempt");
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.StartDirectDownloadAttempt(
                    It.Is<DownloadTaskFileBase>(task => task.Id == downloadTask.Id),
                    1,
                    1,
                    1,
                    1000L * 1024
                )
            )
            .Returns(attempt)
            .Verifiable(Times.Once());

        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(resumePackage);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, resumePackage)
                    );
                    return Task.CompletedTask;
                }
            );
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()))
            .Returns<DownloadPackage, CancellationToken>(
                (pkg, _) =>
                {
                    capturedPackage = pkg;
                    SetupVerifiedFile(
                        fileMock,
                        Mock.Mock<IFileInfoFactory>(),
                        downloadTask.DownloadFilePath.RemoveReapTempSuffix(),
                        downloadTask.DataTotal
                    );
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        // UserState must be a DownloadPackage — the production handler casts and dereferences it
                        new AsyncCompletedEventArgs(null, false, resumePackage)
                    );
                    return Task.FromResult(Stream.Null);
                }
            );
        if (shouldResume)
            SetupVerifiedFile(
                fileMock,
                Mock.Mock<IFileInfoFactory>(),
                snapshot.FileName + snapshot.DownloadingFileExtension,
                downloadTask.DataTotal
            );

        SetupCommandExecutor();

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        result.Errors.Count.ShouldBe(0);
        var savedBytes = shouldResume ? downloadTask.DataTotal / 2 : 0;
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.CompleteDownloadAttempt(attempt, null, downloadTask.DataTotal - savedBytes, 0),
                Times.Once()
            );

        // A snapshot without chunks cannot be resumed by Downloader because it calculates zero concurrent tasks.
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            shouldResume ? Times.Once() : Times.Never()
        );
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            shouldResume ? Times.Never() : Times.Once()
        );

        if (shouldResume)
        {
            // The stale URL from the snapshot must be replaced with the fresh authenticated URL
            capturedPackage.ShouldNotBeNull();
            capturedPackage.Urls.ShouldBe(["http://plex/file.mkv"]);
            capturedPackage.Chunks.Single().Position.ShouldBe(downloadTask.DataTotal / 2);
        }
        else
        {
            capturedPackage.ShouldBeNull();
        }

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldPersistProgressSnapshot_WhenDownloadProgressChanges()
    {
        // Arrange
        SetupSuccessfulDownload();
        var attempt = new Activity("DirectDownloadAttempt");
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.StartDirectDownloadAttempt(
                    It.IsAny<DownloadTaskFileBase>(),
                    1,
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<long>()
                )
            )
            .Returns(attempt);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(77777, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        var scheduler = new HistoricalScheduler();
        var fileMock = new Mock<IFile>();
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);

        // Package must return a valid object for ToSnapshot() called during progress handling.
        var fakePackage = new DownloadPackage
        {
            TotalFileSize = downloadTask.DataTotal,
            FileName = downloadTask.FileName,
            Urls = ["http://plex/file.mkv"],
        };
        downloadServiceMock.Setup(x => x.Package).Returns(fakePackage);

        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);
                    fakePackage.Chunks =
                    [
                        new Chunk(0, downloadTask.DataTotal - 1) { Position = downloadTask.DataTotal },
                    ];
                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = downloadTask.DataTotal,
                            ReceivedBytesSize = downloadTask.DataTotal / 4,
                        }
                    );
                    scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
                    fakePackage.Chunks[0].Position = downloadTask.DataTotal / 2;

                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = downloadTask.DataTotal,
                            ReceivedBytesSize = downloadTask.DataTotal / 2,
                            BytesPerSecondSpeed = 1024,
                        }
                    );

                    scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
                    fakePackage.ClearChunks();
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, fakePackage)
                    );
                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = downloadTask.DataTotal,
                            ReceivedBytesSize = downloadTask.DataTotal,
                        }
                    );
                    return Task.CompletedTask;
                }
            );

        SetupCommandExecutor();

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock);
        sut.ProgressScheduler = scheduler;
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.CompleteDownloadAttempt(
                        attempt,
                        It.Is<double?>(ms => ms >= 0),
                        downloadTask.DataTotal,
                        It.Is<double>(ms => ms >= 0)
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        downloadTask.ToKey(),
                        It.Is<DownloadTaskProgress>(progress => progress.DataReceived == downloadTask.DataTotal / 4),
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.Is<DownloadTaskKey>(key => key == downloadTask.ToKey()),
                        It.Is<DownloadTaskProgress>(progress => progress.DataReceived == downloadTask.DataTotal / 2),
                        It.Is<DirectDownloadSnapshot?>(snapshot => snapshot != null)
                    ),
                Times.AtLeastOnce()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldPersistDownloadFinishedStatusInDatabase_WhenDownloadCompletesSuccessfully()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(88888, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        SetupCommandExecutor();

        // Act
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var sut = CreateSut(
            BuildSuccessDownloadServiceMock(downloadTask.DataTotal, fileMock, fileInfoFactoryMock),
            fileMock,
            fileInfoFactoryMock
        );
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldOnlyReturnVerifiedOutput_WhenFinishedWriteCommits(bool committed, bool failed)
    {
        // Arrange
        await SetupDatabase(88893, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus.ShouldBe(DomainDownloadStatus.Queued);
        var files = new Mock<IFile>();
        var info = new Mock<IFileInfoFactory>();
        var service = BuildSuccessDownloadServiceMock(file.DataTotal, files, info);
        var outcome = failed
            ? Result.Fail(new ExceptionalError(new TaskCanceledException("Status persistence cancelled")))
            : Result.Ok();
        SetupSpeedLimitMocks(await IDbContext.GetPlexServerMachineIdentifierById(key.PlexServerId));
        SetupCommandExecutor();
        SetupDownloadClaim();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.OnProgressUpdated(
                    key,
                    It.Is<DownloadTaskProgress>(p => p.DataReceived == file.DataTotal && p.Percentage == 100),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            )
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((committed, outcome))
            .Verifiable(Times.Once());
        await using var sut = CreateSut(service, files, info);
        sut.ProgressScheduler = new HistoricalScheduler();

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBe(committed);
        result.Errors.Count.ShouldBe(committed ? 0 : 1);
        result.IsCancelled.ShouldBe(!committed);
        if (committed)
        {
            var verified = result.Successes.ShouldHaveSingleItem().ShouldBeOfType<VerifiedDownload>();
            (verified.FileName, verified.SizeBytes).ShouldBe((file.FileName, file.DataTotal));
        }
        else
        {
            result.Successes.ShouldBeEmpty();
            if (failed)
                result.ShouldBeSameAs(outcome);
            else
                result.HasError<DownloadSupersededError>().ShouldBeTrue();
        }
        service.Verify(
            x =>
                x.DownloadFileTaskAsync(
                    "http://plex/file.mkv",
                    file.DownloadFilePath.RemoveReapTempSuffix(),
                    CancellationToken
                ),
            Times.Once()
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotStartDownloader_WhenClaimIsSupersededOrFails(bool failed)
    {
        // Arrange
        await SetupDatabase(88894, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus.ShouldBe(DomainDownloadStatus.Queued);
        var service = new Mock<IDownloadService>(MockBehavior.Strict);
        service.As<IAsyncDisposable>().Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var outcome = failed ? Result.Fail("Write failed") : Result.Ok();
        SetupSpeedLimitMocks(await IDbContext.GetPlexServerMachineIdentifierById(key.PlexServerId));
        SetupCommandExecutor();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(8L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DomainDownloadStatus.Queued,
                    8L,
                    DomainDownloadStatus.Downloading,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((false, outcome))
            .Verifiable(Times.Once());
        await using var sut = CreateSut(service);

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(!failed);
        result.Errors.Count.ShouldBe(1);
        if (failed)
            result.Errors.Single().ShouldBeSameAs(outcome.Errors.Single());
        else
            result.HasError<DownloadSupersededError>().ShouldBeTrue();
        service.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        service.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldWaitForCompletionStatusPersistence_WhenCompletionEventHandlerIsAsync()
    {
        // Arrange
        await SetupDatabase(88891, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var completionHandlerStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var allowCompletionPersistence = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .Returns(async () =>
            {
                completionHandlerStarted.TrySetResult(true);
                await allowCompletionPersistence.Task;
                return (true, Result.Ok());
            })
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        var package = MakeDownloadPackage(downloadTask.DataTotal);
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, fileInfoFactoryMock, targetPath, downloadTask.DataTotal);
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, package)
                    );
                    return Task.CompletedTask;
                }
            );

        var sut = CreateSut(downloadServiceMock, fileMock, fileInfoFactoryMock);

        // Act
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);
        await completionHandlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        startTask.IsCompleted.ShouldBeFalse();

        allowCompletionPersistence.TrySetResult(true);
        var result = await startTask;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldIgnoreLateProgressAfterCompletion_AndKeepVerifiedFinalProgress()
    {
        // Arrange
        await SetupDatabase(88892, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var progressUpdates = new List<(DownloadTaskProgress Progress, DirectDownloadSnapshot? Snapshot)>();
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            )
            .Callback<DownloadTaskKey, DownloadTaskProgress, DirectDownloadSnapshot?>(
                (_, progress, snapshot) => progressUpdates.Add((progress, snapshot))
            );

        var completionPackage = MakeDownloadPackage(downloadTask.DataTotal);
        var stalePackage = MakeDownloadPackage(downloadTask.DataTotal);
        stalePackage.SaveProgress = 45;
        var fileMock = new Mock<IFile>();
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(stalePackage);
        var scheduler = new HistoricalScheduler();
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);
                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = downloadTask.DataTotal,
                            ReceivedBytesSize = downloadTask.DataTotal / 2,
                            BytesPerSecondSpeed = 1024,
                        }
                    );
                    scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, completionPackage)
                    );
                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = downloadTask.DataTotal,
                            ReceivedBytesSize = downloadTask.DataTotal / 4,
                            BytesPerSecondSpeed = 1024,
                        }
                    );
                    scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
                    return Task.CompletedTask;
                }
            );

        var sut = CreateSut(downloadServiceMock, fileMock);
        sut.ProgressScheduler = scheduler;

        // Act
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        progressUpdates
            .Select(x => x.Progress.DataReceived)
            .ShouldBe([downloadTask.DataTotal / 2, downloadTask.DataTotal]);
        progressUpdates.Select(x => x.Progress.LifecycleRevision).ShouldBe([4L, 4L]);
        progressUpdates[^1].Progress.Percentage.ShouldBe(100);
        progressUpdates[^1].Progress.TimeRemaining.ShouldBe(0);
        progressUpdates[^1].Snapshot?.FileName.ShouldBe(completionPackage.FileName);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldPersistVerifiedFileSize_WhenCompletionEventHasZeroReceivedBytes()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(88889, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var completionPackage = MakeDownloadPackage(downloadTask.DataTotal);
        var fileMock = new Mock<IFile>();

        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(completionPackage);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, Mock.Mock<IFileInfoFactory>(), targetPath, downloadTask.DataTotal);

                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, completionPackage)
                    );
                    return Task.CompletedTask;
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        // The completion handler verifies the actual file before forwarding complete progress.
        // Verify the dispatcher received the verified file length — not the raw zero from the event.
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.IsAny<DownloadTaskKey>(),
                        It.Is<DownloadTaskProgress>(p =>
                            p.DataReceived == downloadTask.DataTotal && p.Percentage == 100 && p.TimeRemaining == 0
                        ),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(-1024, true)]
    [Arguments(1024, true)]
    [Arguments(-1024, false)]
    [Arguments(1024, false)]
    public async Task ShouldReportTransferSize_WhenCompletedFileDiffersFromSeededMetadata(
        long sizeDifference,
        bool raiseCompletionEvent
    )
    {
        // Arrange
        await SetupDatabase(88890, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var seededMetadataSize = downloadTask.DataTotal;
        var verifiedFileSize = seededMetadataSize + sizeDifference;
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var completionPackage = MakeDownloadPackage(verifiedFileSize);
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var downloadServiceMock = new Mock<IDownloadService>();

        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(completionPackage);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, fileInfoFactoryMock, targetPath, verifiedFileSize);

                    if (raiseCompletionEvent)
                        downloadServiceMock.Raise(
                            x => x.DownloadFileCompleted += null,
                            downloadServiceMock.Object,
                            new AsyncCompletedEventArgs(null, false, completionPackage)
                        );
                    return Task.CompletedTask;
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock, fileInfoFactoryMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var verified = result.Reasons.OfType<VerifiedDownload>().ShouldHaveSingleItem();
        (verified.FileName, verified.SizeBytes).ShouldBe((downloadTask.FileName, verifiedFileSize));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<CancellationToken>(),
                        It.IsNotNull<Result>()
                    ),
                Times.Never()
            );

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.Is<DownloadTaskKey>(key => key == downloadTask.ToKey()),
                        It.Is<DownloadTaskProgress>(p =>
                            p.DataTotal == verifiedFileSize
                            && p.DataReceived == verifiedFileSize
                            && p.Percentage == 100
                            && p.TimeRemaining == 0
                        ),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Test]
    [Arguments(DomainDownloadStatus.ServerUnreachable, "status 500 (InternalServerError)")]
    [Arguments(DomainDownloadStatus.PlexPassRequired, "Remote Watch Pass or Plex Pass")]
    public async Task ShouldReturnFailedResultAndPersistClientErrorLog_WhenGetDirectDownloadUrlFails(
        DomainDownloadStatus expectedStatus,
        string expectedMessage
    )
    {
        // Arrange
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );

        await SetupDatabase(99992, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                expectedStatus == DomainDownloadStatus.PlexPassRequired
                    ? Result.Fail<GetDirectDownloadUrlResult>(new PlexPassRequiredError()).Add403ForbiddenError()
                    : Result
                        .Fail<GetDirectDownloadUrlResult>(
                            "Plex download URL probe failed with status 500 (InternalServerError)"
                        )
                        .Add500InternalServerError()
            );

        // Act
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var sut = CreateSut(
            BuildSuccessDownloadServiceMock(downloadTask.DataTotal, fileMock, fileInfoFactoryMock),
            fileMock,
            fileInfoFactoryMock
        );
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );

        var logs = await dbContext
            .DownloadTaskMovieFileLogs.Where(x => x.DownloadTaskFileId == downloadTask.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);

        logs.ShouldContain(x =>
            x.LogLevel == NotificationLevel.Error
            && x.Status == expectedStatus
            && x.Message.Contains(expectedMessage, StringComparison.Ordinal)
        );
    }

    [Test]
    public async Task ShouldSetSourceUnavailableStatus_WhenGetDirectDownloadUrlFailsWithNotFound()
    {
        // Arrange
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );

        await SetupDatabase(99994, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result
                    .Fail<GetDirectDownloadUrlResult>("Plex download URL probe failed with status 404 (NotFound)")
                    .Add404NotFoundError()
            );

        // Act
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var sut = CreateSut(
            BuildSuccessDownloadServiceMock(downloadTask.DataTotal, fileMock, fileInfoFactoryMock),
            fileMock,
            fileInfoFactoryMock
        );
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        (await IDbContext.GetDownloadStatusAsync(downloadTask.ToKey())).ShouldBe(
            DomainDownloadStatus.SourceUnavailable
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );

        var logs = await dbContext
            .DownloadTaskMovieFileLogs.Where(x => x.DownloadTaskFileId == downloadTask.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);

        logs.ShouldContain(x =>
            x.LogLevel == NotificationLevel.Error
            && x.Status == DomainDownloadStatus.SourceUnavailable
            && x.Message.Contains("status 404 (NotFound)", StringComparison.Ordinal)
        );
    }

    [Test]
    [Arguments(-1, true)]
    [Arguments(1, true)]
    [Arguments(-1, false)]
    public async Task ShouldRejectCompletedEvent_WhenFileLengthDoesNotMatchExpectedSize(
        long sizeDifference,
        bool hasTransferSize
    )
    {
        // Arrange
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.Error,
                    CancellationToken.None,
                    It.IsAny<Result>()
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(99995, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var expectedSize = hasTransferSize ? downloadTask.DataTotal / 2 : downloadTask.DataTotal;
        var package = MakeDownloadPackage(hasTransferSize ? expectedSize : 0);
        var incompleteSize = expectedSize + sizeDifference;
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, fileInfoFactoryMock, targetPath, incompleteSize);

                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, package)
                    );

                    return Task.CompletedTask;
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock, fileInfoFactoryMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ToString().ShouldContain("file is incomplete");
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.Error,
                        CancellationToken.None,
                        It.Is<Result?>(error =>
                            error != null && error.ToString().Contains("file is incomplete", StringComparison.Ordinal)
                        )
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.IsAny<DownloadTaskKey>(),
                        It.Is<DownloadTaskProgress>(progress => progress.Percentage == 100),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(false, false, false, Downloader.DownloadStatus.Completed)]
    [Arguments(true, true, false, Downloader.DownloadStatus.Completed)]
    [Arguments(true, true, true, Downloader.DownloadStatus.Completed)]
    [Arguments(false, true, false, Downloader.DownloadStatus.Failed)]
    [Arguments(true, false, false, Downloader.DownloadStatus.Stopped)]
    [Arguments(true, false, false, Downloader.DownloadStatus.Running)]
    public async Task ShouldRejectCompletion_WhenArtifactsAreAmbiguousMissingOrUnconfirmed(
        bool completedExists,
        bool partialExists,
        bool raiseCompletion,
        Downloader.DownloadStatus status
    )
    {
        // Arrange
        await SetupDatabase(99985, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var fileMock = new Mock<IFile>();
        var downloadServiceMock = new Mock<IDownloadService>();

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.Error,
                    CancellationToken.None,
                    It.IsAny<Result>()
                )
            )
            .ReturnsAsync((true, Result.Ok()));
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        var package = MakeDownloadPackage(downloadTask.DataTotal);
        package.Status = status;
        package.SaveProgress = 100;
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (raiseCompletion)
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, false, package)
                    );
                return Task.CompletedTask;
            });
        if (completedExists)
            SetupVerifiedFile(
                fileMock,
                Mock.Mock<IFileInfoFactory>(),
                downloadTask.DownloadFilePath.RemoveReapTempSuffix(),
                downloadTask.DataTotal
            );
        if (partialExists)
            SetupVerifiedFile(
                fileMock,
                Mock.Mock<IFileInfoFactory>(),
                downloadTask.DownloadFilePath,
                downloadTask.DataTotal
            );

        // Act
        var result = await CreateSut(downloadServiceMock, fileMock).Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Reasons.OfType<VerifiedDownload>().ShouldBeEmpty();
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
        fileMock.Verify(x => x.Delete(It.IsAny<string>()), Times.Never());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.Error,
                        CancellationToken.None,
                        result
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldProcessOnlyFirstCompletionEvent_WhenDownloaderRaisesDuplicateCompletion()
    {
        // Arrange
        await SetupDatabase(99984, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var downloadServiceMock = new Mock<IDownloadService>();
        var package = MakeDownloadPackage(downloadTask.DataTotal);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, fileInfoFactoryMock, targetPath, downloadTask.DataTotal);
                    var completion = new AsyncCompletedEventArgs(null, false, package);
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        completion
                    );
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        completion
                    );
                    return Task.CompletedTask;
                }
            );

        // Act
        var result = await CreateSut(downloadServiceMock, fileMock, fileInfoFactoryMock)
            .Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.IsAny<DownloadTaskKey>(),
                        It.Is<DownloadTaskProgress>(p => p.Percentage == 100),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldSetDownloadFinished_WhenProgressReaches100AndCompletionEventIsMissingButFileIsVerified()
    {
        // Arrange
        SetupSuccessfulDownload();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(99990, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var package = MakeDownloadPackage(downloadTask.DataTotal);
        var scheduler = new HistoricalScheduler();

        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, targetPath, _) =>
                {
                    SetupVerifiedFile(fileMock, fileInfoFactoryMock, targetPath, downloadTask.DataTotal);

                    downloadServiceMock.Raise(
                        x => x.DownloadProgressChanged += null,
                        downloadServiceMock.Object,
                        new DownloadProgressChangedEventArgs("Main")
                        {
                            TotalBytesToReceive = downloadTask.DataTotal,
                            ReceivedBytesSize = downloadTask.DataTotal,
                            BytesPerSecondSpeed = 1024,
                        }
                    );

                    scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
                    return Task.CompletedTask;
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock, fileInfoFactoryMock);
        sut.ProgressScheduler = scheduler;
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DomainDownloadStatus.Downloading,
                        4L,
                        DomainDownloadStatus.DownloadFinished,
                        CancellationToken.None,
                        null
                    ),
                Times.Once()
            );

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.IsAny<DownloadTaskKey>(),
                        It.Is<DownloadTaskProgress>(p =>
                            p.Percentage == 100 && p.DataReceived == downloadTask.DataTotal
                        ),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.AtLeastOnce()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(CompletionFailureKind.Timeout, DomainDownloadStatus.ServerUnreachable)]
    [Arguments(CompletionFailureKind.NetworkTimeoutMessage, DomainDownloadStatus.ServerUnreachable)]
    [Arguments(CompletionFailureKind.TimedOutMessage, DomainDownloadStatus.ServerUnreachable)]
    [Arguments(CompletionFailureKind.Storage, DomainDownloadStatus.StorageError)]
    [Arguments(CompletionFailureKind.UnauthorizedStorage, DomainDownloadStatus.Paused)]
    [Arguments(CompletionFailureKind.WrappedUnauthorizedStorage, DomainDownloadStatus.Paused)]
    [Arguments(CompletionFailureKind.HttpRequest, DomainDownloadStatus.Error)]
    [Arguments(CompletionFailureKind.HttpServiceUnavailable, DomainDownloadStatus.ServerUnreachable)]
    [Arguments(CompletionFailureKind.HttpConnectionFailure, DomainDownloadStatus.ServerUnreachable)]
    [Arguments(CompletionFailureKind.HttpUnauthorized, DomainDownloadStatus.AuthError)]
    [Arguments(CompletionFailureKind.HttpIoException, DomainDownloadStatus.ServerUnreachable)]
    [Arguments(CompletionFailureKind.IncompleteDownload, DomainDownloadStatus.Error)]
    [Arguments(CompletionFailureKind.StorageException, DomainDownloadStatus.StorageError)]
    [Arguments(CompletionFailureKind.Argument, DomainDownloadStatus.Error)]
    [Arguments(CompletionFailureKind.NotSupported, DomainDownloadStatus.Error)]
    [Arguments(CompletionFailureKind.Format, DomainDownloadStatus.Error)]
    [Arguments(CompletionFailureKind.Unknown, DomainDownloadStatus.Error)]
    public async Task ShouldSetExpectedStatus_WhenCompletionCallbackReportsError(
        CompletionFailureKind failureKind,
        DomainDownloadStatus expectedStatus
    )
    {
        // Arrange
        await SetupDatabase(99988, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var selectedAccount = await IDbContext.GetPlexServerTokenAsync(downloadTask.PlexServerId, CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var downloadServiceMock = new Mock<IDownloadService>();
        Exception exception = failureKind switch
        {
            CompletionFailureKind.Timeout => new TimeoutException("Plex request timed out."),
            CompletionFailureKind.NetworkTimeoutMessage => new InvalidOperationException(
                "Network timeout while reading."
            ),
            CompletionFailureKind.TimedOutMessage => new InvalidOperationException("The request timed out."),
            CompletionFailureKind.Storage => new IOException("Disk write failed."),
            CompletionFailureKind.UnauthorizedStorage => new UnauthorizedAccessException("Access denied."),
            CompletionFailureKind.WrappedUnauthorizedStorage => new Downloader.Exceptions.StorageException(
                "Writing to the storage failed: Access denied.",
                new UnauthorizedAccessException("Access denied.")
            ),
            CompletionFailureKind.HttpRequest => new HttpRequestException("Connection reset."),
            CompletionFailureKind.HttpServiceUnavailable => new HttpRequestException(
                "Unavailable",
                null,
                HttpStatusCode.ServiceUnavailable
            ),
            CompletionFailureKind.HttpConnectionFailure => new HttpRequestException(
                "Connection failed",
                new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)
            ),
            CompletionFailureKind.HttpUnauthorized => new HttpRequestException(
                "Unauthorized",
                null,
                HttpStatusCode.Unauthorized
            ),
            CompletionFailureKind.HttpIoException => new HttpIOException(
                HttpRequestError.ResponseEnded,
                "The response ended prematurely."
            ),
            CompletionFailureKind.IncompleteDownload => new Downloader.Exceptions.IncompleteDownloadException(
                "The download of chunk 0 ended prematurely: received 4096 of 10240 bytes."
            ),
            CompletionFailureKind.StorageException => new Downloader.Exceptions.StorageException(
                "Writing to the storage failed: There is not enough space on the disk."
            ),
            CompletionFailureKind.Argument => new ArgumentException(
                "Invalid downloader argument.",
                nameof(failureKind)
            ),
            CompletionFailureKind.NotSupported => new NotSupportedException("Unsupported operation."),
            CompletionFailureKind.Format => new FormatException("Malformed response."),
            _ => new InvalidOperationException("Unexpected downloader failure."),
        };

        if (failureKind == CompletionFailureKind.HttpUnauthorized)
            Mock.Mock<IEventPublisher>()
                .Setup(x =>
                    x.PublishAsync(
                        It.Is<PlexAccountInvalidatedNotification>(notification =>
                            notification.PlexAccountId == selectedAccount.Value.PlexAccountId
                            && notification.PlexAccountDisplayName == selectedAccount.Value.PlexAccountDisplayName
                        ),
                        Mode.WaitForAll,
                        CancellationToken
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), CancellationToken))
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/file.mkv",
                        new PlexServerToken(
                            selectedAccount.Value.AuthToken,
                            selectedAccount.Value.PlexAccountId,
                            selectedAccount.Value.PlexAccountDisplayName
                        )
                    )
                )
            );
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    expectedStatus,
                    CancellationToken.None,
                    It.Is<Result>(errorResult =>
                        errorResult.IsFailed
                        && errorResult.Errors.Count == 1
                        && errorResult.Errors.OfType<ExceptionalError>().Single().Exception == exception
                    )
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        var package = MakeDownloadPackage();
        package.Urls = ["https://plex.test/file?token=private-package-token"];
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                downloadServiceMock.Raise(
                    x => x.DownloadFileCompleted += null,
                    downloadServiceMock.Object,
                    new AsyncCompletedEventArgs(exception, false, package)
                );
                return Task.CompletedTask;
            });

        // Act
        using var capture = TestCorrelator.CreateContext();
        var sut = CreateSut(downloadServiceMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ToString().ShouldContain(exception.Message);
        var failure = TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Single(e => e.Properties.ContainsKey("SupportsRanges"));
        failure.Level.ShouldBe(LogEventLevel.Warning);
        failure.Properties["TotalBytes"].ShouldBeOfType<ScalarValue>().Value.ShouldBe(package.TotalFileSize);
        failure.GetStringProperty("FailureType").ShouldBe(exception.GetType().Name);
        failure.Properties.ShouldNotContainKey("DownloadProgress");
        failure.RenderMessage().ShouldNotContain("private-package-token");
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        if (failureKind == CompletionFailureKind.HttpUnauthorized)
            Mock.Mock<IEventPublisher>().Verify();
        else
            Mock.Mock<IEventPublisher>()
                .Verify(
                    x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<Mode>(), It.IsAny<CancellationToken>()),
                    Times.Never()
                );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once()
        );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldMarkSourceUnavailable_WhenTransferReturnsNotFound(bool callback)
    {
        // Arrange
        await SetupDatabase(99987, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        SetupSpeedLimitMocks(await IDbContext.GetPlexServerMachineIdentifierById(file.PlexServerId));
        SetupCommandExecutor();
        var downloader = new Mock<IDownloadService>();
        var error = new HttpRequestException("Not Found", null, HttpStatusCode.NotFound);
        downloader.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloader.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloader
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (!callback)
                    return Task.FromException(error);
                downloader.Raise(
                    x => x.DownloadFileCompleted += null,
                    downloader.Object,
                    new AsyncCompletedEventArgs(error, false, MakeDownloadPackage())
                );
                return Task.CompletedTask;
            })
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        SetupDownloadClaim();
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    file.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.SourceUnavailable,
                    CancellationToken.None,
                    It.Is<Result>(failure => failure.Has404NotFoundError())
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());

        // Act
        var result = await CreateSut(downloader).Start(file.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
        downloader.Verify();
        dispatcher.Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DirectFailureKind.HttpUnauthorized)]
    [Arguments(DirectFailureKind.Storage)]
    [Arguments(DirectFailureKind.IncompleteDownload)]
    [Arguments(DirectFailureKind.Unknown)]
    public async Task ShouldFailWithoutRetry_WhenDownloaderThrowsNonTransientException(DirectFailureKind failureKind)
    {
        // Arrange
        await SetupDatabase(99986, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var selectedAccount = await IDbContext.GetPlexServerTokenAsync(downloadTask.PlexServerId, CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var downloadServiceMock = new Mock<IDownloadService>();
        Exception exception = failureKind switch
        {
            DirectFailureKind.HttpUnauthorized => new HttpRequestException(
                "Unauthorized",
                null,
                HttpStatusCode.Unauthorized
            ),
            DirectFailureKind.HttpRequest => new HttpRequestException("Connection reset."),
            DirectFailureKind.Storage => new IOException("Read failed."),
            DirectFailureKind.IncompleteDownload => new Downloader.Exceptions.IncompleteDownloadException(
                "The download of chunk 0 ended prematurely: received 4096 of 10240 bytes."
            ),
            _ => new InvalidOperationException("Unexpected direct failure."),
        };

        SetupSpeedLimitMocks(serverMachineIdentifier);
        if (failureKind == DirectFailureKind.HttpUnauthorized)
            Mock.Mock<IEventPublisher>()
                .Setup(x =>
                    x.PublishAsync(
                        It.Is<PlexAccountInvalidatedNotification>(notification =>
                            notification.PlexAccountId == selectedAccount.Value.PlexAccountId
                            && notification.PlexAccountDisplayName == selectedAccount.Value.PlexAccountDisplayName
                        ),
                        Mode.WaitForAll,
                        CancellationToken
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        SetupCommandExecutor();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), CancellationToken))
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "http://plex/file.mkv",
                        new PlexServerToken(
                            selectedAccount.Value.AuthToken,
                            selectedAccount.Value.PlexAccountId,
                            selectedAccount.Value.PlexAccountDisplayName
                        )
                    )
                )
            );
        SetupDownloadClaim();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        // Act
        var sut = CreateSut(downloadServiceMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.OfType<ExceptionalError>().ShouldContain(x => ReferenceEquals(x.Exception, exception));
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        if (failureKind == DirectFailureKind.HttpUnauthorized)
            Mock.Mock<IEventPublisher>().Verify();
        else
            Mock.Mock<IEventPublisher>()
                .Verify(
                    x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<Mode>(), It.IsAny<CancellationToken>()),
                    Times.Never()
                );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.ServerUnreachable,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldRejectUnconfirmedOffsets_WhenCompletionCallbackReportsIncompleteTransfer()
    {
        // Arrange
        await SetupDatabase(99991, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var downloadServiceMock = new Mock<IDownloadService>();
        const long totalBytes = 10 * 1024;
        var package = MakeDownloadPackage();
        package.Status = Downloader.DownloadStatus.Failed;
        package.Chunks = [new Chunk(0, totalBytes - 1) { Position = totalBytes / 2 }];
        package.SaveProgress = 50;
        var exception = new Downloader.Exceptions.IncompleteDownloadException(
            "The download of chunk 0 ended prematurely: received 5120 of 10240 bytes."
        );

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.Error,
                    CancellationToken.None,
                    It.Is<Result>(errorResult =>
                        errorResult.IsFailed
                        && errorResult.Errors.OfType<ExceptionalError>().Single().Exception == exception
                    )
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                downloadServiceMock.Raise(
                    x => x.DownloadFileCompleted += null,
                    downloadServiceMock.Object,
                    new AsyncCompletedEventArgs(exception, false, package)
                );
                return Task.CompletedTask;
            });

        // Act
        var sut = CreateSut(downloadServiceMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ToString().ShouldContain(exception.Message);
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.PersistProgressAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadTaskProgress>(),
                        It.IsAny<DirectDownloadSnapshot?>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldRejectCompletion_WhenExpectedFileSizeIsUnknown()
    {
        // Arrange
        await SetupDatabase(99992, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.AsTracking().FirstAsync(CancellationToken);
        downloadTask.DataTotal = 0;
        await dbContext.SaveChangesAsync(CancellationToken);

        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var downloadServiceMock = new Mock<IDownloadService>();
        var package = MakeDownloadPackage(0);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    DomainDownloadStatus.Error,
                    CancellationToken.None,
                    It.Is<Result>(errorResult =>
                        errorResult.IsFailed
                        && errorResult.Reasons.Any(error => error.Message.Contains("expected file size is unknown"))
                    )
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                downloadServiceMock.Raise(
                    x => x.DownloadFileCompleted += null,
                    downloadServiceMock.Object,
                    new AsyncCompletedEventArgs(null, false, package)
                );
                return Task.CompletedTask;
            });

        // Act
        var sut = CreateSut(downloadServiceMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Reasons.Any(error => error.Message.Contains("expected file size is unknown")).ShouldBeTrue();
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    public async Task ShouldSetDownloadFinished_WhenTransportRetryRecovers(bool confirmed, bool changedFile)
    {
        // Arrange
        await SetupDatabase(99987, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var fileMock = new Mock<IFile>();
        var fileInfoFactoryMock = new Mock<IFileInfoFactory>();
        var downloadServiceMock = new Mock<IDownloadService>();
        var key = downloadTask.ToKey();
        downloadTask.DownloadStatus.ShouldBe(DomainDownloadStatus.Queued);
        downloadTask.DirectDownloadSnapshot.ShouldBeNull();
        var dispatcher = SetupRetryDispatcher(key);
        var scheduler = new HistoricalScheduler();
        var package = MakeDownloadPackage(downloadTask.DataTotal);
        var written = downloadTask.DataTotal * 3 / 5;
        var shouldResume = confirmed && !changedFile;
        package.ETag = "original";
        package.FileName = downloadTask.DownloadFilePath.RemoveReapTempSuffix();
        package.DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix;
        package.SaveProgress = 60;
        package.Status = Downloader.DownloadStatus.Running;
        package.Chunks = [new Chunk(0, downloadTask.DataTotal - 1) { Position = written }];
        SetupVerifiedFile(fileMock, fileInfoFactoryMock, downloadTask.DownloadFilePath, downloadTask.DataTotal);
        var resumedPackages = new List<DownloadPackage>();
        var freshUrls = new List<string>();

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        var secondary = await IDbContext.PlexAccounts.OrderBy(x => x.Id).LastAsync(CancellationToken);
        await IDbContext
            .PlexAccounts.Where(x => x.Id == secondary.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsMain, false), CancellationToken);
        await IDbContext.PlexAccountServers.ExecuteUpdateAsync(
            update =>
                update.SetProperty(x => x.AuthToken, x => x.PlexAccountId == secondary.Id ? "secondary" : "owner"),
            CancellationToken
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .Returns<ICommand<Result<GetDirectDownloadUrlResult>>, CancellationToken>(
                async (request, ct) =>
                {
                    var command = request.ShouldBeOfType<GetDirectDownloadUrlCommand>();
                    var url = await IDbContext.GetDownloadUrl(
                        command.PlexServerId,
                        command.PlexLibraryId,
                        command.FileLocationUrl,
                        ct
                    );
                    return url.Map(x => new GetDirectDownloadUrlResult(x.DownloadUrl, x.plexServerToken));
                }
            )
            .Verifiable(Times.Exactly(2));
        void Report(long bytes)
        {
            downloadServiceMock.Raise(
                x => x.DownloadProgressChanged += null,
                downloadServiceMock.Object,
                new DownloadProgressChangedEventArgs("Main")
                {
                    TotalBytesToReceive = downloadTask.DataTotal,
                    ReceivedBytesSize = bytes,
                }
            );
            scheduler.AdvanceBy(TimeSpan.FromMilliseconds(300));
        }
        void Finish()
        {
            fileMock.Setup(x => x.Exists(downloadTask.DownloadFilePath)).Returns(false);
            SetupVerifiedFile(fileMock, fileInfoFactoryMock, package.FileName, downloadTask.DataTotal);
            downloadServiceMock.Raise(
                x => x.DownloadFileCompleted += null,
                downloadServiceMock.Object,
                new AsyncCompletedEventArgs(null, false, MakeDownloadPackage(downloadTask.DataTotal))
            );
        }
        downloadServiceMock.Setup(x => x.Package).Returns(package);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()))
            .Returns<DownloadPackage, CancellationToken>(
                (resumePackage, _) =>
                {
                    resumedPackages.Add(resumePackage);
                    Finish();
                    return Task.FromResult(Stream.Null);
                }
            )
            .Verifiable(shouldResume ? Times.Once() : Times.Never());
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), package.FileName, CancellationToken))
            .Returns<string, string, CancellationToken>(
                (url, _, _) =>
                {
                    freshUrls.Add(url);
                    if (freshUrls.Count == 2)
                    {
                        // The string overload recreates the partial but reuses the service's package.
                        package.Chunks.ShouldBeNull();
                        Finish();
                        return Task.CompletedTask;
                    }
                    if (confirmed)
                        Report(written);
                    if (changedFile)
                        package.ETag = "replacement";
                    package.Chunks[0].Position = downloadTask.DataTotal * 9 / 10;
                    package.SaveProgress = 70;
                    Report(downloadTask.DataTotal * 7 / 10);
                    package.Status = Downloader.DownloadStatus.Failed;
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(
                            new TaskCanceledException("Temporary transport cancellation."),
                            false,
                            package
                        )
                    );
                    return Task.CompletedTask;
                }
            )
            .Verifiable(shouldResume ? Times.Once() : Times.Exactly(2));
        await using var sut = CreateSut(downloadServiceMock, fileMock, fileInfoFactoryMock);
        var clock = new RetryClock();
        sut.RetryTimeProvider = clock;
        sut.ProgressScheduler = scheduler;

        // Act
        var startTask = sut.Start(key, CancellationToken);
        var timer = await clock.NextTimerAsync(CancellationToken);
        timer.DueTime.ShouldBe(TimeSpan.FromSeconds(3));
        var removed = await IDbContext
            .PlexAccountLibraries.Where(x =>
                x.PlexLibraryId == downloadTask.PlexLibraryId && x.PlexAccountId == secondary.Id
            )
            .ExecuteDeleteAsync(CancellationToken);
        removed.ShouldBe(1);
        timer.Advance(TimeSpan.FromMilliseconds(2999));
        freshUrls.Count.ShouldBe(1);
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        timer.Advance(TimeSpan.FromMilliseconds(1));
        var result = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result
            .Successes.ShouldHaveSingleItem()
            .ShouldBeOfType<VerifiedDownload>()
            .SizeBytes.ShouldBe(downloadTask.DataTotal);
        downloadServiceMock.Verify();
        freshUrls[0].ShouldContain("X-Plex-Token=secondary");
        if (shouldResume)
        {
            var resume = resumedPackages.ShouldHaveSingleItem();
            resume.ETag.ShouldBe("original");
            resume.SaveProgress.ShouldBe(60);
            resume.Chunks.ShouldHaveSingleItem().Position.ShouldBe(written);
            resume.Urls.ShouldHaveSingleItem().ShouldContain("X-Plex-Token=owner");
        }
        else
        {
            resumedPackages.ShouldBeEmpty();
            freshUrls[1].ShouldContain("X-Plex-Token=owner");
        }
        var saved = (await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.Percentage).ShouldBe(
            (key, DomainDownloadStatus.DownloadFinished, downloadTask.DataTotal, 100m)
        );
        (await IDbContext.GetDownloadStatusAsync(downloadTask.ToParentKey())).ShouldBe(
            DomainDownloadStatus.DownloadFinished
        );
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(2L);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()),
                Times.Exactly(2)
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldSetServerUnreachable_WhenTransportRetryIsExhausted(bool cancelled, bool throws)
    {
        // Arrange
        await SetupDatabase(99989, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var key = downloadTask.ToKey();
        downloadTask.DownloadStatus.ShouldBe(DomainDownloadStatus.Queued);
        var dispatcher = SetupRetryDispatcher(key);
        var terminalTransportException = new TaskCanceledException("Transport connection cancelled.");
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var downloadServiceMock = new Mock<IDownloadService>(MockBehavior.Strict);
        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();
        var package = MakeDownloadPackage(downloadTask.DataTotal);
        package.Status = cancelled ? Downloader.DownloadStatus.Stopped : Downloader.DownloadStatus.Failed;
        downloadServiceMock.SetupGet(x => x.Package).Returns(package).Verifiable(Times.Exactly(2));
        downloadServiceMock
            .SetupGet(x => x.IsCancelled)
            .Returns(false)
            .Verifiable(cancelled ? Times.Exactly(3) : Times.Never());
        var transfers = 0;
        downloadServiceMock
            .Setup(x =>
                x.DownloadFileTaskAsync(
                    "http://plex/file.mkv",
                    downloadTask.DownloadFilePath.RemoveReapTempSuffix(),
                    CancellationToken
                )
            )
            .Returns(() =>
            {
                var failure =
                    ++transfers == 3 ? terminalTransportException : new TaskCanceledException("Retryable timeout");
                if (throws)
                    return Task.FromException(failure);
                downloadServiceMock.Raise(
                    x => x.DownloadFileCompleted += null,
                    downloadServiceMock.Object,
                    new AsyncCompletedEventArgs(failure, cancelled, package)
                );
                return Task.CompletedTask;
            })
            .Verifiable(Times.Exactly(3));
        await using var sut = CreateSut(downloadServiceMock);
        var clock = new RetryClock();
        sut.RetryTimeProvider = clock;

        // Act
        var startTask = sut.Start(key, CancellationToken);
        for (var retry = 0; retry < 2; retry++)
        {
            var timer = await clock.NextTimerAsync(CancellationToken);
            timer.DueTime.ShouldBe(TimeSpan.FromSeconds(3));
            timer.Advance(TimeSpan.FromSeconds(3));
        }

        var result = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.IsServerUnreachable().ShouldBeTrue();
        result.Has503ServiceUnavailableError().ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeOfType<IOException>()
            .InnerException.ShouldBeSameAs(terminalTransportException);
        result.Successes.ShouldBeEmpty();
        downloadServiceMock.Verify();
        downloadServiceMock.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        new GetDirectDownloadUrlCommand(
                            key.PlexServerId,
                            key.PlexLibraryId,
                            downloadTask.FileLocationUrl
                        ),
                        CancellationToken
                    ),
                Times.Exactly(3)
            );
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(2L);
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldBe(DomainDownloadStatus.ServerUnreachable);
        (await IDbContext.GetDownloadStatusAsync(downloadTask.ToParentKey())).ShouldBe(
            DomainDownloadStatus.ServerUnreachable
        );
        var failures = await IDbContext
            .DownloadTaskMovieFileLogs.Where(x =>
                x.DownloadTaskFileId == key.Id && x.Status == DomainDownloadStatus.ServerUnreachable
            )
            .OrderBy(x => x.Id)
            .Select(x => x.Message)
            .ToListAsync(CancellationToken);
        failures.Count.ShouldBe(2);
        failures[1].ShouldContain(terminalTransportException.Message);
    }

    [Test]
    [Arguments("pause")]
    [Arguments("requeue")]
    [Arguments("disabled")]
    [Arguments("deleted")]
    public async Task ShouldNotStartAnotherWriter_WhenOwnershipChangesDuringRetryProbe(string change)
    {
        // Arrange
        await SetupDatabase(99996, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        file.DownloadStatus.ShouldBe(DomainDownloadStatus.Queued);
        var key = file.ToKey();
        var dispatcher = SetupRetryDispatcher(key);
        var clock = new RetryClock();
        var probing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var url = new GetDirectDownloadUrlCommand(key.PlexServerId, key.PlexLibraryId, file.FileLocationUrl);
        var requests = 0;
        SetupSpeedLimitMocks(await db.GetPlexServerMachineIdentifierById(key.PlexServerId));
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(url, CancellationToken))
            .Returns(async () =>
            {
                if (++requests == 2)
                {
                    probing.SetResult();
                    await release.Task.WaitAsync(CancellationToken);
                }
                return Result.Ok(
                    new GetDirectDownloadUrlResult("http://plex/file.mkv", new PlexServerToken("token", 1, "Test"))
                );
            })
            .Verifiable(Times.Exactly(2));
        commands
            .Setup(x =>
                x.Send(new EnsureDownloadDirectoryCommand(file.DownloadDirectory, file.DataTotal), CancellationToken)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        if (change == "disabled")
            Mock.Mock<INotificationIntegration>()
                .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, DomainDownloadStatus.AutoPaused))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
        var service = new Mock<IDownloadService>(MockBehavior.Strict);
        service
            .Setup(x =>
                x.DownloadFileTaskAsync(
                    "http://plex/file.mkv",
                    file.DownloadFilePath.RemoveReapTempSuffix(),
                    CancellationToken
                )
            )
            .ThrowsAsync(new TaskCanceledException("Connection cancelled"))
            .Verifiable(Times.Once());
        await using var sut = CreateSut(service);
        sut.RetryTimeProvider = clock;

        // Act
        var pending = sut.Start(key, CancellationToken);
        try
        {
            var delay = await clock.NextTimerAsync(CancellationToken);
            delay.Advance(delay.DueTime);
            await probing.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DomainDownloadStatus.Downloading);
            if (change == "deleted")
                (
                    await db.DownloadTaskMovieFile.Where(x => x.Id == key.Id).ExecuteDeleteAsync(CancellationToken)
                ).ShouldBe(1);
            else if (change == "disabled")
                (
                    await db
                        .PlexLibraries.Where(x => x.Id == key.PlexLibraryId)
                        .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
                ).ShouldBe(1);
            else
            {
                await dispatcher.OnStatusChangedAsync(key, DomainDownloadStatus.Paused, CancellationToken);
                if (change == "requeue")
                    await dispatcher.OnStatusChangedAsync(key, DomainDownloadStatus.Queued, CancellationToken);
            }
        }
        finally
        {
            release.TrySetResult();
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.Successes.OfType<VerifiedDownload>().ShouldBeEmpty();
        if (change == "disabled")
        {
            result.IsCancelled.ShouldBeTrue();
            result.IsFailed.ShouldBeTrue();
            result.Errors.Count.ShouldBe(1);
            result.HasError<DownloadSupersededError>().ShouldBeFalse();
            (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldBeNull();
        }
        else
        {
            result.IsCancelled.ShouldBeTrue();
            result.IsFailed.ShouldBeTrue();
            result.Errors.ShouldHaveSingleItem().ShouldBeOfType<DownloadSupersededError>();
        }
        DomainDownloadStatus? expected = change switch
        {
            "pause" => DomainDownloadStatus.Paused,
            "requeue" => DomainDownloadStatus.Queued,
            "disabled" => DomainDownloadStatus.AutoPaused,
            _ => null,
        };
        (await db.GetDownloadStatusAsync(key)).ShouldBe(expected);
        if (expected is not null)
            (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        service.Verify();
        service.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        service.VerifyGet(x => x.Package, Times.Never());
        commands.Verify();
        commands.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPropagateRetryProbeFailure_WithoutRetryingOrInvalidatingPreviousAccount(bool cancelled)
    {
        // Arrange
        await SetupDatabase(99997, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        file.DownloadStatus.ShouldBe(DomainDownloadStatus.Queued);
        var key = file.ToKey();
        var dispatcher = SetupRetryDispatcher(key);
        SetupSpeedLimitMocks(await IDbContext.GetPlexServerMachineIdentifierById(key.PlexServerId));
        var clock = new RetryClock();
        var error = new ExceptionalError(
            cancelled
                ? new TaskCanceledException("URL resolution cancelled")
                : new HttpRequestException("Account rejected", null, HttpStatusCode.Unauthorized)
        );
        var expected = cancelled ? DomainDownloadStatus.Downloading : DomainDownloadStatus.AuthError;
        if (!cancelled)
            Mock.Mock<INotificationIntegration>()
                .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, DomainDownloadStatus.AuthError))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
        var url = new GetDirectDownloadUrlCommand(key.PlexServerId, key.PlexLibraryId, file.FileLocationUrl);
        var commands = Mock.Mock<ICommandExecutor>();
        var requests = 0;
        commands
            .Setup(x => x.Send(url, CancellationToken))
            .ReturnsAsync(() =>
                ++requests == 1
                    ? Result.Ok(
                        new GetDirectDownloadUrlResult("http://plex/file.mkv", new PlexServerToken("token", 1, "Test"))
                    )
                    : Result.Fail<GetDirectDownloadUrlResult>(error)
            )
            .Verifiable(Times.Exactly(2));
        commands
            .Setup(x =>
                x.Send(new EnsureDownloadDirectoryCommand(file.DownloadDirectory, file.DataTotal), CancellationToken)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var service = new Mock<IDownloadService>(MockBehavior.Strict);
        service
            .Setup(x =>
                x.DownloadFileTaskAsync(
                    "http://plex/file.mkv",
                    file.DownloadFilePath.RemoveReapTempSuffix(),
                    CancellationToken
                )
            )
            .ThrowsAsync(new TaskCanceledException("Connection cancelled"))
            .Verifiable(Times.Once());
        await using var sut = CreateSut(service);
        sut.RetryTimeProvider = clock;

        // Act
        var pending = sut.Start(key, CancellationToken);
        var delay = await clock.NextTimerAsync(CancellationToken);
        delay.Advance(delay.DueTime);
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(error);
        result.Has503ServiceUnavailableError().ShouldBeFalse();
        result.Successes.ShouldBeEmpty();
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(cancelled ? 1L : 2L);
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldBe(expected);
        (await IDbContext.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(expected);
        service.Verify();
        service.Verify(
            x => x.DownloadFileTaskAsync(It.IsAny<DownloadPackage>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        commands.Verify();
        commands.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("throw")]
    [Arguments("callback")]
    [Arguments("backoff")]
    public async Task ShouldReturnCancelledResult_WhenCallerCancelsTransfer(string timing)
    {
        // Arrange
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(99990, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        using var cancellationTokenSource = new CancellationTokenSource();
        var cancellationToken = cancellationTokenSource.Token;
        var cancel = cancellationTokenSource.CancelAsync;
        var downloadServiceMock = new Mock<IDownloadService>(MockBehavior.Strict);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), cancellationToken))
            .Returns<string, string, CancellationToken>(
                async (_, _, token) =>
                {
                    if (timing == "backoff")
                        throw new TaskCanceledException("Transport interrupted");
                    await cancel();
                    if (timing == "throw")
                        await Task.FromCanceled(token);
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(new TaskCanceledException(), true, null)
                    );
                }
            )
            .Verifiable(Times.Once());
        await using var sut = CreateSut(downloadServiceMock);
        var clock = new RetryClock();
        sut.RetryTimeProvider = clock;

        // Act
        var pending = sut.Start(downloadTask.ToKey(), cancellationToken);
        if (timing == "backoff")
        {
            var delay = await clock.NextTimerAsync(CancellationToken);
            delay.DueTime.ShouldBe(TimeSpan.FromSeconds(3));
            await cancellationTokenSource.CancelAsync();
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has503ServiceUnavailableError().ShouldBeFalse();
        downloadServiceMock.Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), cancellationToken), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DomainDownloadStatus>(),
                        It.IsAny<long>(),
                        DomainDownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSetPausedStatus_WhenDownloadFileCompletedEventIsCancelled(bool shutdown)
    {
        // Arrange
        SetupDownloadClaim();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        await SetupDatabase(99991, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);

        SetupCommandExecutor();

        Mock.Mock<IHostApplicationLifetime>()
            .SetupGet(x => x.ApplicationStopping)
            .Returns(new CancellationToken(shutdown));
        var expected = shutdown ? DomainDownloadStatus.AutoPaused : DomainDownloadStatus.Paused;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DomainDownloadStatus.Downloading,
                    4L,
                    expected,
                    CancellationToken.None,
                    null
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        // DownloadFileCompleted with Cancelled=true simulates an explicit cancellation/pause
        var fileMock = new Mock<IFile>();
        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        downloadServiceMock.Setup(x => x.CancelTaskAsync()).Returns(Task.CompletedTask);
        downloadServiceMock
            .Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                (_, _, _) =>
                {
                    downloadServiceMock.Raise(
                        x => x.DownloadFileCompleted += null,
                        downloadServiceMock.Object,
                        new AsyncCompletedEventArgs(null, true, null) // Cancelled = true
                    );
                    return Task.CompletedTask;
                }
            );

        // Act
        var sut = CreateSut(downloadServiceMock, fileMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }
}
