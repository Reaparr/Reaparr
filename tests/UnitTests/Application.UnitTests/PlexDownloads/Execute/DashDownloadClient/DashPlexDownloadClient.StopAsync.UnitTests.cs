using System.Reactive.Subjects;
using Reaparr.External.Contracts;

namespace Reaparr.Application.UnitTests;

public class DashPlexDownloadClientStopAsyncUnitTests : BaseUnitTest<DashPlexDownloadClient>
{
    private DashPlexDownloadClient CreateSut(Mock<IDashMpdCliWrapper> dashWrapperMock)
    {
        var directoryMock = new Mock<IDirectory>();
        directoryMock.Setup(x => x.CreateDirectory(It.IsAny<string>()));
        var previous = new Mock<IFileInfo>();
        previous.Setup(x => x.Exists).Returns(false);
        var output = new Mock<IFileInfo>();
        output.Setup(x => x.Exists).Returns(true);
        output.Setup(x => x.Length).Returns(7_654L);
        Mock.Mock<IFileInfoFactory>().Setup(x => x.New(It.IsAny<string>())).Returns(previous.Object);
        Mock.Mock<IFileInfoFactory>()
            .SetupSequence(x =>
                x.New(
                    It.Is<string>(path =>
                        !path.EndsWith(FilePathExtensions.TempDownloadFileSuffix, StringComparison.Ordinal)
                    )
                )
            )
            .Returns(previous.Object)
            .Returns(output.Object);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.PersistProgressAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync((true, Result.Ok()));
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        return Mock.Create<DashPlexDownloadClient>(
            new NamedParameter("dashWrapper", dashWrapperMock.Object),
            new NamedParameter("directory", directoryMock.Object)
        );
    }

    private void SetupCommandExecutor()
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result.Ok(
                    new GetTranscodeUrlResult
                    {
                        DownloadUrl = "https://plex.example/start.mpd",
                        TranscodedQuality = VideoQuality.SD,
                    }
                )
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<ICommand<Result>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
    }

    private void SetupSpeedLimit(string serverMachineIdentifier)
    {
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimit(serverMachineIdentifier))
            .Returns(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldWaitForRunnerWithoutDestructiveStatus_WhenStopAsyncIsCalled(bool stopFails)
    {
        // Arrange
        var runnerResult = stopFails ? Result.Fail("Runner failed to stop") : Result.Ok();
        var runnerStopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerStopRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await SetupDatabase(13001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier);
        SetupCommandExecutor();
        var key = downloadTask.ToKey();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Exactly(2));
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

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());
        dashWrapperMock.Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>())).ReturnsAsync(Result.Ok());
        dashWrapperMock
            .Setup(x => x.StopAsync())
            .Returns(async () =>
            {
                runnerStopEntered.TrySetResult();
                await runnerStopRelease.Task.WaitAsync(CancellationToken);
                return runnerResult;
            });
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        await using var sut = CreateSut(dashWrapperMock);
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);

        // Act
        Task<Result> stopTask;
        try
        {
            await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            stopTask = sut.StopAsync();
            await runnerStopEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            stopTask.IsCompleted.ShouldBeFalse();
            runnerStopRelease.TrySetResult();
            var stopResult = await stopTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var startResult = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

            // Assert
            stopResult.IsSuccess.ShouldBe(!stopFails);
            stopResult.Errors.Count.ShouldBe(stopFails ? 1 : 0);
            if (stopFails)
                stopResult.Errors.Single().ShouldBeSameAs(runnerResult.Errors.Single());
            startResult.IsSuccess.ShouldBeTrue();
            startResult.Errors.ShouldBeEmpty();
            dispatcher.Verify();
            dispatcher.VerifyNoOtherCalls();
            Mock.Mock<INotificationHubService>()
                .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
            dashWrapperMock.VerifyGet(x => x.DownloadCompleted, Times.Once());
            dashWrapperMock.Verify(x => x.StopAsync(), Times.Once());
            Mock.Mock<ICommandExecutor>()
                .Verify(
                    x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                    Times.Once()
                );
        }
        finally
        {
            runnerStopRelease.TrySetResult();
        }
    }

    [Test]
    [Arguments("cancelled")]
    [Arguments("failed")]
    [Arguments("threw")]
    public async Task ShouldPreserveVerifiedTerminalWork_WhenRunnerStopFailsOrIsCancelled(string stopOutcome)
    {
        // Arrange
        await SetupDatabase(13004, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimit(serverMachineIdentifier);
        SetupCommandExecutor();

        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        var terminalWorkEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminalWorkRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerStopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var statusOrder = new List<DownloadStatus>();

        var key = downloadTask.ToKey();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Exactly(2));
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
            .Callback(() => statusOrder.Add(DownloadStatus.Downloading))
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .Returns(async () =>
            {
                statusOrder.Add(DownloadStatus.DownloadFinished);
                terminalWorkEntered.TrySetResult();
                await terminalWorkRelease.Task.WaitAsync(CancellationToken);
                return (true, Result.Ok());
            })
            .Verifiable(Times.Once());

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>())).ReturnsAsync(Result.Ok());
        dashWrapperMock
            .Setup(x => x.StopAsync())
            .Callback(() => runnerStopEntered.TrySetResult())
            .Returns(() =>
                stopOutcome switch
                {
                    "failed" => Task.FromResult(Result.Fail("Runner failed after exit")),
                    "threw" => Task.FromException<Result>(new IOException("Runner cleanup failed")),
                    _ => Task.FromResult(ResultExtensions.TaskIsCancelled(nameof(IDashMpdCliWrapper))),
                }
            );
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        await using var sut = CreateSut(dashWrapperMock);
        var startResult = await sut.Start(downloadTask.ToKey(), CancellationToken);
        startResult.IsSuccess.ShouldBeTrue();

        // Act
        completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
        await terminalWorkEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var stopTask = sut.StopAsync();

        try
        {
            await runnerStopEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            stopTask.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            terminalWorkRelease.TrySetResult();
        }
        var stopResult = await stopTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.PersistProgressAsync(
                        downloadTask.ToKey(),
                        It.Is<DownloadTaskProgress>(p =>
                            p.LifecycleRevision == 4L
                            && p.DataTotal == 7_654L
                            && p.DataReceived == 7_654L
                            && p.Percentage == 100m
                        ),
                        null,
                        CancellationToken.None
                    ),
                Times.Once()
            );

        stopResult.IsSuccess.ShouldBeTrue();
        stopResult.Errors.Count.ShouldBe(0);
        statusOrder.ShouldBe([DownloadStatus.Downloading, DownloadStatus.DownloadFinished]);
        stopResult.Successes.ShouldHaveSingleItem().ShouldBeOfType<VerifiedDownload>().SizeBytes.ShouldBe(7_654L);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        dashWrapperMock.Verify(x => x.StopAsync(), Times.Once());
    }

    [Test]
    public async Task ShouldReturnSuccess_WhenStopAsyncIsCalledTwice()
    {
        await SetupDatabase(13002, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier);
        SetupCommandExecutor();
        var key = downloadTask.ToKey();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Exactly(2));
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

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());
        dashWrapperMock.Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>())).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);
        await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        var firstStop = await sut.StopAsync();
        var secondStop = await sut.StopAsync();
        await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        firstStop.IsSuccess.ShouldBeTrue();
        secondStop.IsSuccess.ShouldBeTrue();
        firstStop.Errors.ShouldBeEmpty();
        secondStop.Errors.ShouldBeEmpty();

        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        dashWrapperMock.VerifyGet(x => x.DownloadCompleted, Times.Once());
        dashWrapperMock.Verify(x => x.StopAsync(), Times.Exactly(2));
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldAwaitRunnerAndTerminalWorkBeforeDisposeAsync(bool disposeFails)
    {
        // Arrange
        await SetupDatabase(13003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimit(serverMachineIdentifier);
        SetupCommandExecutor();

        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        var terminalWriteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminalWriteRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerDisposeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerDisposeRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalError = new IOException("DASH runner disposal failed");
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();

        var key = downloadTask.ToKey();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Exactly(2));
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
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .Returns(async () =>
            {
                terminalWriteEntered.TrySetResult();
                await terminalWriteRelease.Task.WaitAsync(CancellationToken);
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

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>())).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock
            .Setup(x => x.DisposeAsync())
            .Returns(() =>
            {
                runnerDisposeEntered.TrySetResult();
                return disposeFails ? ValueTask.FromException(disposalError) : new ValueTask(runnerDisposeRelease.Task);
            });

        var sut = CreateSut(dashWrapperMock);
        try
        {
            var startTask = sut.Start(downloadTask.ToKey(), CancellationToken);
            var startResult = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            startResult.IsSuccess.ShouldBeTrue();
            completionSubject.HasObservers.ShouldBeTrue();
            dashWrapperMock.VerifyGet(x => x.DownloadCompleted, Times.Once());
            completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
            await terminalWriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

            var saved = (await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
            // Act
            var disposeTask = sut.DisposeAsync().AsTask();
            await runnerDisposeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            disposeTask.IsCompleted.ShouldBeFalse();
            runnerDisposeRelease.TrySetResult();
            disposeTask.IsCompleted.ShouldBeFalse();
            outputs.TryReservePartial(saved.DownloadFilePath).ShouldBeNull();
            terminalWriteRelease.TrySetResult();

            // Assert
            if (disposeFails)
            {
                var error = await Should.ThrowAsync<IOException>(() =>
                    disposeTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken)
                );
                error.ShouldBeSameAs(disposalError);
            }
            else
                await disposeTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            using var released = outputs.TryReservePartial(saved.DownloadFilePath);
            released.ShouldNotBeNull();
            dispatcher.Verify();
            dashWrapperMock.Verify(x => x.DisposeAsync(), Times.Once());
        }
        finally
        {
            completionSubject.OnCompleted();
            runnerDisposeRelease.TrySetResult();
            terminalWriteRelease.TrySetResult();
        }
    }
}
