using System.ComponentModel;
using Downloader;
using Microsoft.Extensions.Hosting;
using DomainDownloadStatus = Reaparr.Domain.DownloadStatus;

namespace Reaparr.Application.UnitTests;

public class DirectPlexDownloadClientStopAsyncUnitTests : BaseUnitTest<DirectPlexDownloadClient>
{
    // -------------------------------------------------------------------------
    // Shared helpers
    // -------------------------------------------------------------------------

    private DirectPlexDownloadClient CreateSut(Mock<IDownloadService> downloadServiceMock)
    {
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        return Mock.Create<DirectPlexDownloadClient>(
            new NamedParameter(
                "downloadServiceFactory",
                (Func<DownloadConfiguration, IDownloadService>)(_ => downloadServiceMock.Object)
            )
        );
    }

    private void SetupCommandExecutor()
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<GetDirectDownloadUrlCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result.Ok(
                    new GetDirectDownloadUrlResult(
                        "https://plex.example/download.mp4",
                        new PlexServerToken("test-token", 1, "Test Account")
                    )
                )
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<ICommand<Result>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
    }

    private void SetupSpeedLimitMocks(string serverMachineIdentifier, int speedLimit = 1000)
    {
        // IDownloadManagerSettings.DownloadSegments is read in the SUT constructor
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(1);

        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimitObservable(serverMachineIdentifier))
            .Returns(Observable.Return(checked((long)speedLimit * 1024)));
    }

    private static (Mock<IDownloadService> Mock, Task Entered) BuildInProgressDownloadServiceMock()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mock = new Mock<IDownloadService>();
        mock.Setup(x => x.Clear()).Returns(Task.CompletedTask);
        mock.Setup(x => x.CancelTaskAsync())
            .Returns(() =>
            {
                stopped.TrySetResult();
                return Task.CompletedTask;
            });

        mock.Setup(x => x.DownloadFileTaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(
                async (_, _, cancellationToken) =>
                {
                    entered.TrySetResult();
                    await stopped.Task.WaitAsync(cancellationToken);

                    mock.Raise(
                        x => x.DownloadFileCompleted += null,
                        mock.Object,
                        new AsyncCompletedEventArgs(null, true, null)
                    );
                }
            );

        return (mock, entered.Task);
    }

    // -------------------------------------------------------------------------
    // Tests
    // -------------------------------------------------------------------------

    [Test]
    public async Task ShouldDispatchPausedStatus_AndReturnSuccess_WhenDownloadClientIsStopped()
    {
        // Arrange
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
        SetupCommandExecutor();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Downloading,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Paused,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var (downloadServiceMock, entered) = BuildInProgressDownloadServiceMock();

        // Act
        var sut = CreateSut(downloadServiceMock);
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);

        await entered.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var stopResult = await sut.StopAsync();
        var startResult = await startTask;

        // Assert
        startResult.IsSuccess.ShouldBeTrue();
        stopResult.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Downloading,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Paused,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                m =>
                    m.Send(
                        It.IsAny<GetDirectDownloadUrlCommand>(),
                        It.Is<CancellationToken>(token => token == CancellationToken)
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldDispatchPausedStatus_WhenDownloadIsCancelledByStop(bool serverPaused)
    {
        // Arrange
        await SetupDatabase(11110, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var expected = serverPaused ? DomainDownloadStatus.AutoPaused : DomainDownloadStatus.Paused;

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimitMocks(serverMachineIdentifier);
        SetupCommandExecutor();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Downloading,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    expected,
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var (downloadServiceMock, entered) = BuildInProgressDownloadServiceMock();

        // Act
        var sut = CreateSut(downloadServiceMock);
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);

        await entered.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        if (serverPaused)
            await dbContext.PlexServers.ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            );
        (await sut.StopAsync()).Errors.ShouldBeEmpty();
        (await startTask).Errors.ShouldBeEmpty();

        // Assert
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Downloading,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        expected,
                        CancellationToken.None
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                m =>
                    m.Send(
                        It.IsAny<GetDirectDownloadUrlCommand>(),
                        It.Is<CancellationToken>(token => token == CancellationToken)
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldReturnSuccessResult_WhenStopAsyncIsCalledTwice()
    {
        // Arrange
        await SetupDatabase(22220, config =>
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

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Downloading,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Paused,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var (downloadServiceMock, entered) = BuildInProgressDownloadServiceMock();

        var sut = CreateSut(downloadServiceMock);
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);
        await entered.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Act — stop twice
        var firstStop = await sut.StopAsync();
        await startTask;
        var secondStop = await sut.StopAsync();

        // Assert — both calls must succeed without throwing
        firstStop.IsSuccess.ShouldBeTrue();
        secondStop.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Downloading,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Paused,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                m =>
                    m.Send(
                        It.IsAny<GetDirectDownloadUrlCommand>(),
                        It.Is<CancellationToken>(token => token == CancellationToken)
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldCallCancelTaskAsync_WhenStopAsyncIsCalled()
    {
        // Arrange
        await SetupDatabase(33330, config =>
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

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Downloading,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                    DomainDownloadStatus.Paused,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var (downloadServiceMock, entered) = BuildInProgressDownloadServiceMock();

        var sut = CreateSut(downloadServiceMock);
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);
        await entered.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Act
        await sut.StopAsync();
        await startTask;

        downloadServiceMock.Verify(x => x.CancelTaskAsync(), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Downloading,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        DomainDownloadStatus.Paused,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                m =>
                    m.Send(
                        It.IsAny<GetDirectDownloadUrlCommand>(),
                        It.Is<CancellationToken>(token => token == CancellationToken)
                    ),
                Times.Once()
            );
    }
}
