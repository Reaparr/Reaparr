using System.Diagnostics;
using System.Reactive.Subjects;
using Reaparr.External.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class DashPlexDownloadClientUnitTests : BaseUnitTest<DashPlexDownloadClient>
{
    private DashPlexDownloadClient CreateSut(Mock<IDashMpdCliWrapper> dashWrapperMock)
    {
        var outputFileInfoMock = new Mock<IFileInfo>();
        outputFileInfoMock.Setup(x => x.Exists).Returns(true);
        outputFileInfoMock.Setup(x => x.Length).Returns(0);

        var factory = Mock.Mock<IFileInfoFactory>();
        factory.Setup(x => x.New(It.IsAny<string>())).Returns(new Mock<IFileInfo>().Object);
        factory
            .Setup(x =>
                x.New(
                    It.Is<string>(path =>
                        !path.EndsWith(FilePathExtensions.TempDownloadFileSuffix, StringComparison.Ordinal)
                    )
                )
            )
            .Returns(outputFileInfoMock.Object);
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
            .Returns(Task.CompletedTask);

        return Mock.Create<DashPlexDownloadClient>(new NamedParameter("dashWrapper", dashWrapperMock.Object));
    }

    private void SetupDownloadClaim(DownloadTaskKey key)
    {
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L);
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
    }

    private void SetupCommandExecutor(Result<GetTranscodeUrlResult>? getUrlResult = null)
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                getUrlResult
                    ?? Result.Ok(
                        new GetTranscodeUrlResult
                        {
                            DownloadUrl = "https://plex.example/start.mpd",
                            TranscodedQuality = VideoQuality.SD,
                        }
                    )
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(m => m.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
    }

    private void SetupSpeedLimit(string serverMachineIdentifier, long speedLimitBytes = 12345)
    {
        Mock.Mock<IDownloadSpeedLimitProvider>()
            .Setup(x => x.GetEffectiveDownloadSpeedLimit(serverMachineIdentifier))
            .Returns(speedLimitBytes);
    }

    [Test]
    [Arguments(12345L, "12345", 0L, false, null, false)]
    [Arguments(0L, null, 999L, true, 7_654L, false)]
    [Arguments(0L, null, 12_000L, true, 5_000L, false)]
    [Arguments(0L, null, 999L, true, null, true)]
    [Arguments(0L, null, 999L, true, null, false, true)]
    public async Task ShouldReturnSuccessAndPersistActualOutputProgress_WhenProcessExitsZero(
        long speedLimitBytes,
        string? expectedLimitRate,
        long reportedTotalBytes,
        bool confirmed,
        long? previousLength,
        bool cancelBeforeRunnerReturns,
        bool longName = false
    )
    {
        // Arrange
        await SetupDatabase(12001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var title = longName ? new string('a', 240) : "Sample.Release";
        downloadTask.FileName = title + ".mp4";
        await dbContext.SaveChangesAsync(CancellationToken);
        var logicalName = title + ".WEB-DL.1608p.mkv";
        var physicalName = logicalName.ClampDownloadFileName(downloadTask.DownloadDirectory);
        (physicalName != logicalName).ShouldBe(longName);
        var expectedOutput = Path.Combine(downloadTask.DownloadDirectory, physicalName);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, speedLimitBytes);

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        DashMpdCliOptions? capturedOptions = null;
        DownloadTaskFileBase? attemptDownloadTask = null;
        long attemptEffectiveSpeedLimitBytes = 0;
        var terminalWriteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminalWriteRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completionOrder = new List<string>();
        var runnerExit = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var job = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns<DashMpdCliOptions>(options =>
            {
                capturedOptions = options;
                progressSubject.OnNext(
                    new DashDownloadProgress
                    {
                        DownloadedBytes = reportedTotalBytes / 2,
                        TotalBytes = reportedTotalBytes,
                        Percent = reportedTotalBytes == 0 ? 0 : 50,
                        DownloadSpeedInBytes = 1024,
                        Eta = 10,
                        RawOutput = "{}",
                    }
                );
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
                return cancelBeforeRunnerReturns ? runnerExit.Task : Task.FromResult(Result.Ok());
            });
        dashWrapperMock
            .Setup(x => x.StopAsync())
            .Callback(() =>
            {
                runnerExit.TrySetResult(Result.Ok());
                stopEntered.TrySetResult();
            })
            .ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        SetupCommandExecutor(
            Result.Ok(
                new GetTranscodeUrlResult
                {
                    DownloadUrl = "https://plex.example/start.mpd",
                    Manifest = new DashManifestInfo(
                        new DashRepresentation(3840, 1608, "hvc1", 18000000),
                        new DashRepresentation(null, null, "ac-3", 640000)
                    ),
                    VideoDecision = confirmed ? "Copy" : "unknown",
                    AudioDecision = confirmed ? "Transcode" : "unknown",
                }
            )
        );
        using var attempt = new Activity("DashDownloadAttempt");
        Mock.Mock<ITelemetry>()
            .Setup(x => x.StartDashDownloadAttempt(It.IsAny<DownloadTaskFileBase>(), It.IsAny<long>()))
            .Callback<DownloadTaskFileBase, long>(
                (task, speedLimit) =>
                {
                    attemptDownloadTask = task;
                    attemptEffectiveSpeedLimitBytes = speedLimit;
                }
            )
            .Returns(attempt);

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.DownloadFinished,
                    CancellationToken.None,
                    null
                )
            )
            .Returns(async () =>
            {
                completionOrder.Add("finished");
                terminalWriteEntered.TrySetResult();
                await terminalWriteRelease.Task;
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

        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()))
            .Returns(Task.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var preRunFileInfo = new Mock<IFileInfo>();
        preRunFileInfo.Setup(x => x.Exists).Returns(previousLength.HasValue);
        preRunFileInfo.Setup(x => x.Length).Returns(previousLength.GetValueOrDefault());
        preRunFileInfo.Setup(x => x.LastWriteTimeUtc).Returns(DateTime.UnixEpoch);

        var completedFileInfo = new Mock<IFileInfo>();
        completedFileInfo.Setup(x => x.Exists).Returns(true);
        completedFileInfo.Setup(x => x.Length).Returns(7_654L);
        completedFileInfo
            .Setup(x => x.LastWriteTimeUtc)
            .Returns(previousLength == 7_654L ? DateTime.UnixEpoch.AddMinutes(1) : DateTime.UnixEpoch);
        Mock.Mock<IFileInfoFactory>()
            .SetupSequence(x => x.New(expectedOutput))
            .Returns(preRunFileInfo.Object)
            .Returns(completedFileInfo.Object);

        DownloadTaskProgress? finalProgress = null;
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.PersistProgressAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<DownloadTaskKey, DownloadTaskProgress, DirectDownloadSnapshot?, CancellationToken>(
                (_, progress, _, _) =>
                {
                    finalProgress = progress;
                    completionOrder.Add("progress");
                }
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());

        // Act
        var startTask = sut.Start(downloadTask.ToKey(), job.Token);
        await terminalWriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        if (cancelBeforeRunnerReturns)
        {
            await job.CancelAsync();
            await stopEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        startTask.IsCompleted.ShouldBeFalse();
        using var competing = Mock
            .Container.Resolve<DownloadOutputPaths>()
            .TryReservePartial(downloadTask.DownloadFilePath);
        terminalWriteRelease.TrySetResult();
        var result = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        competing.ShouldBeNull();
        dashWrapperMock.Verify(x => x.StopAsync(), cancelBeforeRunnerReturns ? Times.Once() : Times.Never());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        capturedOptions.ShouldNotBeNull();
        capturedOptions.LimitRate.ShouldBe(expectedLimitRate);
        capturedOptions.Output.ShouldBe(expectedOutput);
        var details = await dbContext.DownloadTaskMovieFileLogs.SingleAsync(
            x => x.DownloadTaskFileId == downloadTask.Id && x.Message.StartsWith("DASH stream:"),
            CancellationToken
        );
        details.LogLevel.ShouldBe(confirmed ? NotificationLevel.Warning : NotificationLevel.Information);
        details.Message.ShouldContain("3840x1608, hvc1, 18000000 bps");
        details.Message.ShouldContain("Audio: ac-3, 640000 bps");
        details.Message.ShouldEndWith(
            confirmed ? "video copy, audio transcoding confirmed." : "video unknown, audio unknown."
        );
        attemptDownloadTask.ShouldNotBeNull();
        attemptDownloadTask!.FileName.ShouldBe(logicalName);
        var saved = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        saved.FileName.ShouldBe(logicalName);
        saved.DownloadFilePath.RemoveReapTempSuffix().ShouldBe(expectedOutput);
        var verified = result.Reasons.OfType<VerifiedDownload>().ShouldHaveSingleItem();
        verified.SizeBytes.ShouldBe(7_654L);
        verified.FileName.ShouldBe(physicalName);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.CompleteDownloadAttempt(
                        attempt,
                        It.Is<double?>(ms => reportedTotalBytes == 0 ? ms == null : ms >= 0),
                        reportedTotalBytes / 2,
                        It.Is<double>(ms => reportedTotalBytes == 0 ? ms == 0 : ms >= 0)
                    ),
                Times.Once()
            );
        attemptEffectiveSpeedLimitBytes.ShouldBe(speedLimitBytes);
        finalProgress.ShouldNotBeNull();
        finalProgress!.LifecycleRevision.ShouldBe(4L);
        finalProgress.DataTotal.ShouldBe(7_654L);
        finalProgress.DataReceived.ShouldBe(7_654L);
        finalProgress.Percentage.ShouldBe(100m);
        completionOrder.ShouldBe(["progress", "finished"]);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.PersistProgressAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadTaskProgress>(),
                        It.IsAny<DirectDownloadSnapshot?>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<IFileInfoFactory>().Verify(x => x.New(capturedOptions!.Output), Times.Exactly(2));

        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnsureDownloadDirectoryCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    [Arguments(null, null, false)]
    [Arguments(null, 0L, false)]
    [Arguments(null, 7_654L, true)]
    [Arguments(7_654L, 7_654L, false)]
    [Arguments(7_654L, null, true)]
    public async Task ShouldRejectUnverifiedOutput_WhenDashFileIsMissingUnreadableEmptyOrUnchanged(
        long? previousLength,
        long? outputLength,
        bool unreadable
    )
    {
        // Arrange
        await SetupDatabase(12012, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var machineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimit(machineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.DownloadClientError,
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed)
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());

        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var previous = new Mock<IFileInfo>();
        previous.Setup(x => x.Exists).Returns(previousLength.HasValue);
        var readError = new IOException("Cannot read DASH output length.");
        var preflightFailed = unreadable && previousLength.HasValue;
        if (preflightFailed)
            previous.Setup(x => x.Length).Throws(readError);
        else
            previous.Setup(x => x.Length).Returns(previousLength.GetValueOrDefault());
        var output = new Mock<IFileInfo>();
        output.Setup(x => x.Exists).Returns(outputLength.HasValue);
        if (unreadable && !preflightFailed)
            output.Setup(x => x.Length).Throws(readError);
        else
            output.Setup(x => x.Length).Returns(outputLength.GetValueOrDefault());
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

        // Act
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Reasons.OfType<VerifiedDownload>().ShouldBeEmpty();
        if (unreadable)
            result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(readError);
        dashWrapperMock.Verify(
            x => x.StartAsync(It.IsAny<DashMpdCliOptions>()),
            preflightFailed ? Times.Never() : Times.Once()
        );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DownloadStatus.Downloading,
                        4L,
                        DownloadStatus.DownloadClientError,
                        CancellationToken.None,
                        It.Is<Result>(r => r.Errors.Single() == result.Errors.Single())
                    ),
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
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReportOnlyActualWriteFailures_WhenFinalProgressDoesNotCommit(bool superseded)
    {
        // Arrange
        await SetupDatabase(12013, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var machineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimit(machineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.DownloadClientError,
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed)
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(superseded ? Times.Never() : Times.Once());

        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var preRunFileInfo = new Mock<IFileInfo>();
        preRunFileInfo.Setup(x => x.Exists).Returns(false);

        var completedFileInfo = new Mock<IFileInfo>();
        completedFileInfo.Setup(x => x.Exists).Returns(true);
        completedFileInfo.Setup(x => x.Length).Returns(7_654L);

        Mock.Mock<IFileInfoFactory>()
            .SetupSequence(x =>
                x.New(
                    It.Is<string>(path =>
                        !path.EndsWith(FilePathExtensions.TempDownloadFileSuffix, StringComparison.Ordinal)
                    )
                )
            )
            .Returns(preRunFileInfo.Object)
            .Returns(completedFileInfo.Object);
        var outcome = superseded ? Result.Ok() : Result.Fail("progress persistence failed");
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.PersistProgressAsync(
                    downloadTask.ToKey(),
                    It.Is<DownloadTaskProgress>(p =>
                        p.LifecycleRevision == 4L && p.DataReceived == 7_654L && p.DataTotal == 7_654L
                    ),
                    null,
                    CancellationToken.None
                )
            )
            .ReturnsAsync((false, outcome))
            .Verifiable(Times.Once());

        // Act
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(superseded);
        result.Errors.Count.ShouldBe(1);
        result.Successes.ShouldBeEmpty();
        if (superseded)
            result.Errors.Single().ShouldBeOfType<DownloadSupersededError>();
        else
            result.Errors.Single().ShouldBeSameAs(outcome.Errors.Single());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    [Arguments(true, false, "cancelled")]
    [Arguments(true, false, "failed")]
    [Arguments(false, false, "failed")]
    [Arguments(false, true, "cancelled")]
    [Arguments(false, true, "failed")]
    public async Task ShouldOnlyHandOffDashOutput_WhenFinishedWriteCommits(
        bool committed,
        bool failed,
        string runner = "success"
    )
    {
        // Arrange
        await SetupDatabase(12025, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var outcome = failed ? Result.Fail("Status persistence failed") : Result.Ok();
        var exit = runner switch
        {
            "cancelled" => ResultExtensions.TaskIsCancelled("Runner cancelled after exit"),
            "failed" => Result.Fail("Runner failed after exit"),
            _ => Result.Ok(),
        };
        using var completed = new Subject<DashDownloadCompletedEventArgs>();
        var reportCompletion = completed.OnNext;
        var wrapper = new Mock<IDashMpdCliWrapper>(MockBehavior.Strict);
        wrapper.SetupGet(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        wrapper.SetupGet(x => x.DownloadCompleted).Returns(completed);
        wrapper
            .Setup(x => x.StartAsync(It.Is<DashMpdCliOptions>(o => o.MpdUrl == "https://plex.example/start.mpd")))
            .Callback(() => reportCompletion(new DashDownloadCompletedEventArgs(false, 0, Result.Ok())))
            .ReturnsAsync(exit)
            .Verifiable(Times.Once());
        wrapper.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        SetupSpeedLimit(await IDbContext.GetPlexServerMachineIdentifierById(key.PlexServerId));
        SetupCommandExecutor();
        SetupDownloadClaim(key);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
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
            .ReturnsAsync((committed, outcome))
            .Verifiable(Times.Once());
        await using var sut = CreateSut(wrapper);
        var output = new Mock<IFileInfo>();
        output.SetupSequence(x => x.Exists).Returns(false).Returns(true);
        output.Setup(x => x.Length).Returns(7654L);
        Mock.Mock<IFileInfoFactory>()
            .Setup(x =>
                x.New(
                    It.Is<string>(path =>
                        !path.EndsWith(FilePathExtensions.TempDownloadFileSuffix, StringComparison.Ordinal)
                    )
                )
            )
            .Returns(output.Object);

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBe(committed);
        result.IsCancelled.ShouldBe(!committed && !failed);
        result.Errors.Count.ShouldBe(committed ? 0 : 1);
        if (committed)
            result.Successes.ShouldHaveSingleItem().ShouldBeOfType<VerifiedDownload>().SizeBytes.ShouldBe(7654L);
        else
        {
            result.Successes.ShouldBeEmpty();
            if (failed)
                result.Errors.Single().ShouldBeSameAs(outcome.Errors.Single());
            else
                result.HasError<DownloadSupersededError>().ShouldBeTrue();
        }
        dispatcher.Verify(
            x =>
                x.PersistProgressAsync(
                    key,
                    It.Is<DownloadTaskProgress>(p =>
                        p.DataReceived == 7654 && p.DataTotal == 7654 && p.Percentage == 100
                    ),
                    null,
                    CancellationToken.None
                ),
            Times.Once()
        );
        dispatcher.Verify();
        wrapper.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveNameAndSkipDash_WhenStopWinsDuringUrlResolution(bool requeued)
    {
        // Arrange
        await SetupDatabase(12026, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        file.FileName = "Example.Release.1080p.mp4";
        await db.SaveChangesAsync(CancellationToken);
        var resolving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolved = new TaskCompletionSource<Result<GetTranscodeUrlResult>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var wrapper = new Mock<IDashMpdCliWrapper>(MockBehavior.Strict);
        wrapper.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(It.Is<GetTranscodeUrlCommand>(c => c.DownloadTaskKey == key), CancellationToken))
            .Callback(() => resolving.SetResult())
            .Returns(resolved.Task)
            .Verifiable(Times.Once());
        commands
            .Setup(x =>
                x.Send(new EnsureDownloadDirectoryCommand(file.DownloadDirectory, file.DataTotal), CancellationToken)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IFileInfoFactory>().Setup(x => x.New(It.IsAny<string>())).Returns(new Mock<IFileInfo>().Object);
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        await using var client = Mock.Create<DashPlexDownloadClient>(
            new NamedParameter("dashWrapper", wrapper.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher)
        );

        // Act
        var running = client.Start(key, CancellationToken);
        try
        {
            await resolving.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.SetDownloadStatus(key, DownloadStatus.Stopped, DownloadStatus.Queued)).ShouldBe(1);
            if (requeued)
                await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Queued, CancellationToken);
        }
        finally
        {
            resolved.TrySetResult(
                Result.Ok(
                    new GetTranscodeUrlResult
                    {
                        DownloadUrl = "https://plex.example/start.mpd",
                        TranscodedQuality = VideoQuality.SD,
                    }
                )
            );
        }
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<DownloadSupersededError>()
            .Exception.ShouldBeOfType<OperationCanceledException>();
        var saved = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.Title, saved.FileName).ShouldBe(
            (key, requeued ? DownloadStatus.Queued : DownloadStatus.Stopped, file.Title, file.FileName)
        );
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(requeued ? 1L : 0L);
        wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Never());
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        commands.Verify();
        commands.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPersistActualOutputProgressBeforeDownloadFinishedStatus(bool deliveryFails)
    {
        // Arrange
        await SetupDatabase(12011, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var machineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        calendar
            .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        SetupDependencies(builder => builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>());
        SetupSpeedLimit(machineIdentifier, 0);
        SetupCommandExecutor();

        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(downloadTask.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var patches = new List<IReadOnlyCollection<DownloadPatchDTO>>();
        var failedDeliveries = 0;
        var finishedPatchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    It.IsAny<int>(),
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    It.IsAny<IReadOnlyCollection<Guid>?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, _, _) =>
                {
                    patches.Add(upserts);
                    if (
                        deliveryFails
                        && upserts.Any(x =>
                            x.Id == downloadTask.Id
                            && x.Status == DownloadStatus.Downloading
                            && x.DataReceived == 7_654L
                        )
                    )
                    {
                        failedDeliveries++;
                        throw new IOException("Progress delivery failed");
                    }
                    if (upserts.Any(x => x.Id == downloadTask.Id && x.Status == DownloadStatus.DownloadFinished))
                        finishedPatchEntered.TrySetResult();
                }
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.AtLeastOnce());

        var preRunFileInfo = new Mock<IFileInfo>();
        preRunFileInfo.Setup(x => x.Exists).Returns(false);

        var completedFileInfo = new Mock<IFileInfo>();
        completedFileInfo.Setup(x => x.Exists).Returns(true);
        completedFileInfo.Setup(x => x.Length).Returns(7_654L);

        Mock.Mock<IFileInfoFactory>().Setup(x => x.New(It.IsAny<string>())).Returns(preRunFileInfo.Object);
        Mock.Mock<IFileInfoFactory>()
            .SetupSequence(x =>
                x.New(
                    It.Is<string>(path =>
                        !path.EndsWith(FilePathExtensions.TempDownloadFileSuffix, StringComparison.Ordinal)
                    )
                )
            )
            .Returns(preRunFileInfo.Object)
            .Returns(completedFileInfo.Object);

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                progressSubject.OnNext(
                    new DashDownloadProgress
                    {
                        DownloadedBytes = 500,
                        TotalBytes = 999,
                        Percent = 50,
                        DownloadSpeedInBytes = 100,
                        Eta = 12,
                        RawOutput = "{}",
                    }
                );
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        await using var client = Mock.Create<DashPlexDownloadClient>(
            new NamedParameter("dashWrapper", dashWrapperMock.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher)
        );

        // Act — terminal progress publishes inline; keep the status reader out of that delivery.
        var result = await client.Start(downloadTask.ToKey(), CancellationToken);
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            await finishedPatchEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }

        // Assert
        failedDeliveries.ShouldBe(deliveryFails ? 1 : 0);
        result.Successes.ShouldHaveSingleItem().ShouldBeOfType<VerifiedDownload>().SizeBytes.ShouldBe(7_654L);
        dispatcher.GetLifecycleRevision(downloadTask.Id).ShouldBe(2L);
        dashWrapperMock.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Once());
        var persisted = await IDbContext.GetDownloadTaskFileAsync(downloadTask.ToKey(), CancellationToken);
        persisted.ShouldNotBeNull();
        persisted.DownloadStatus.ShouldBe(DownloadStatus.DownloadFinished);
        persisted.DataTotal.ShouldBe(7_654L);
        persisted.DataReceived.ShouldBe(7_654L);
        persisted.Percentage.ShouldBe(100m);

        var finishedPatch = patches
            .SelectMany(x => x)
            .Single(x => x.Id == downloadTask.Id && x.Status == DownloadStatus.DownloadFinished);
        finishedPatch.DataTotal.ShouldBe(7_654L);
        finishedPatch.DataReceived.ShouldBe(7_654L);
        // DownloadFinished starts the file-transfer phase, whose progress is still zero.
        finishedPatch.Percentage.ShouldBe(0m);
        var filePatches = patches.SelectMany(x => x).Where(x => x.Id == downloadTask.Id).ToList();
        var finalProgressIndex = filePatches.FindIndex(x =>
            x.Status == DownloadStatus.Downloading
            && x.DataTotal == 7_654L
            && x.DataReceived == 7_654L
            && x.Percentage == 100m
        );
        finalProgressIndex.ShouldBeGreaterThanOrEqualTo(0);
        filePatches.FindIndex(x => x.Status == DownloadStatus.DownloadFinished).ShouldBeGreaterThan(finalProgressIndex);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        calendar.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadHubService>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReturnEntityNotFoundError_WhenDownloadTaskKeyDoesNotExist()
    {
        await SetupDatabase(12002, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });

        SetupCommandExecutor();

        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());

        var sut = CreateSut(dashWrapperMock);
        var result = await sut.Start(key, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldContain(x => x.Message.Contains(nameof(DownloadTaskGeneric)));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Never());
    }

    [Test]
    [Arguments("existing")]
    [Arguments("saved")]
    [Arguments("saved-elsewhere")]
    [Arguments("original")]
    [Arguments("normalized")]
    [Arguments("duringRun")]
    public async Task ShouldPreserveBothFilesAndBlockHandoff_WhenDashConflictsWithAPartial(string conflict)
    {
        // Arrange
        await SetupDatabase(12027, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = task.ToKey();
        task.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var savedResume = conflict is "saved" or "saved-elsewhere";
        var duringRun = conflict == "duringRun";
        task.FileName = "Example.Release.1080p.mp4";
        var partial = conflict switch
        {
            "saved-elsewhere" => Path.Combine(task.DownloadDirectory, "previous.mp4.reaptemp"),
            "normalized" => Path.Combine(task.DownloadDirectory, "Example.Release.WEB-DL.480p.mkv.reaptemp"),
            _ => task.DownloadFilePath,
        };
        var plain = partial.RemoveReapTempSuffix();
        byte[] completedBytes = [11, 22, 33, 44];
        byte[] partialBytes = [11, 22, 0, 0];
        task.DataTotal = completedBytes.Length;
        task.DataReceived = savedResume || conflict == "original" ? 2 : 0;
        task.DirectDownloadSnapshot = savedResume
            ? new DirectDownloadSnapshot
            {
                SaveProgress = 50,
                Status = (int)Downloader.DownloadStatus.Stopped,
                Urls = ["https://plex.example/download.mp4"],
                TotalFileSize = 4,
                FileName = plain,
                DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
                IsSupportDownloadInRange = true,
                Chunks =
                [
                    new DirectDownloadSnapshotChunk
                    {
                        Id = "0",
                        Start = 0,
                        End = 3,
                        Position = 2,
                        MaxTryAgainOnFailure = 3,
                        Timeout = 1000,
                    },
                ],
            }
            : null;
        await db.SaveChangesAsync(CancellationToken);
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        SetupFileSystem();
        SetupDependencies(builder => builder.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>());
        var fs = Mock.Container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(task.DownloadDirectory);
        if (!duringRun)
        {
            await fs.File.WriteAllBytesAsync(partial, partialBytes, CancellationToken);
            await fs.File.WriteAllBytesAsync(plain, completedBytes, CancellationToken);
        }
        SetupCommandExecutor(
            Result.Ok(
                new GetTranscodeUrlResult
                {
                    DownloadUrl = "https://plex.example/start.mpd",
                    TranscodedQuality = VideoQuality.SD,
                    VideoDecision = savedResume || conflict is "original" or "normalized" ? "transcode" : "copy",
                    AudioDecision = "copy",
                }
            )
        );
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, DownloadStatus.IntegrityError))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        using var completion = new Subject<DashDownloadCompletedEventArgs>();
        var wrapper = new Mock<IDashMpdCliWrapper>(MockBehavior.Strict);
        wrapper.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        if (duringRun)
        {
            SetupSpeedLimit(await db.GetPlexServerMachineIdentifierById(key.PlexServerId));
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.IsServerDownloading(key.PlexServerId))
                .ReturnsAsync(false)
                .Verifiable(Times.Once());
            calendar
                .Setup(x => x.UpdateScheduledLimitsAsync(null, CancellationToken.None))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
            notifications
                .Setup(x => x.TrackDownloadStartedAsync(key.Id, key.Type))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
            wrapper.SetupGet(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
            wrapper.SetupGet(x => x.DownloadCompleted).Returns(completion);
            var reportCompletion = completion.OnNext;
            wrapper
                .Setup(x => x.StartAsync(It.Is<DashMpdCliOptions>(o => o.Output == plain)))
                .Returns(async () =>
                {
                    await fs.File.WriteAllBytesAsync(plain, completedBytes, CancellationToken);
                    await fs.File.WriteAllBytesAsync(partial, partialBytes, CancellationToken);
                    reportCompletion(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
                    return Result.Ok();
                })
                .Verifiable(Times.Once());
        }
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        var client = Mock.Create<DashPlexDownloadClient>(
            new NamedParameter("dashWrapper", wrapper.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher),
            new NamedParameter("fileInfoFactory", fs.FileInfo)
        );

        // Act
        Result result;
        await using (client)
            result = await client.Start(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain("partial");
        result.Successes.ShouldBeEmpty();
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DataTotal).ShouldBe(
            (key, DownloadStatus.IntegrityError, task.DataReceived, task.DataTotal)
        );
        (saved.Title, saved.FileName).ShouldBe((task.Title, task.FileName));
        JsonSerializer
            .Serialize(saved.DirectDownloadSnapshot)
            .ShouldBe(JsonSerializer.Serialize(task.DirectDownloadSnapshot));
        (await after.GetDownloadStatusAsync(task.ToParentKey())).ShouldBe(DownloadStatus.IntegrityError);
        (await fs.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(completedBytes);
        (await fs.File.ReadAllBytesAsync(partial, CancellationToken)).ShouldBe(partialBytes);
        using var released = Mock.Container.Resolve<DownloadOutputPaths>().TryReservePartial(partial);
        released.ShouldNotBeNull();
        wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), duringRun ? Times.Once() : Times.Never());
        wrapper.Verify();
        calendar.Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.SourceUnavailable)]
    [Arguments(DownloadStatus.Restarting)]
    public async Task ShouldRejectDashBeforeRenaming_WhenNormalizedOutputIsAnotherLibrarysDestination(
        DownloadStatus status
    )
    {
        await SetupDatabase(12024, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoDownloadTasksCount = 1;
            config.OtherVideoFileDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var owner = await db.DownloadTaskOtherVideoFiles.AsTracking().SingleAsync(CancellationToken);
        task.FileName = "Sample.Release.1080p.BluRay.x264.mp4";
        task.DownloadStatus = DownloadStatus.Queued;
        owner.DownloadStatus = status;
        owner.FileName = "Sample.Release.WEB-DL.480p.mkv";
        owner.DirectoryMeta.DestinationRootPath = Path.GetDirectoryName(task.DownloadDirectory)!;
        owner.DirectoryMeta.OtherVideoFolder = Path.GetFileName(task.DownloadDirectory);
        db.Entry(owner).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        owner.PlexLibraryId.ShouldNotBe(task.PlexLibraryId);
        (
            await db
                .PlexLibraries.Where(x => x.Id == owner.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        var key = task.ToKey();
        var path = Path.Combine(task.DownloadDirectory, owner.FileName);
        owner.DestinationFilePath.ShouldBe(path);
        byte[] bytes = [13, 21, 34];
        SetupFileSystem(fs => fs.AddFile(path, new MockFileData(bytes)));
        SetupCommandExecutor();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.StorageError,
                    CancellationToken.None,
                    It.IsAny<Result>()
                )
            )
            .ReturnsAsync((true, Result.Ok()));
        var wrapper = new Mock<IDashMpdCliWrapper>(MockBehavior.Strict);
        wrapper.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        await using var sut = CreateSut(wrapper);

        var result = await sut.Start(key, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeOfType<IOException>();
        dispatcher.Verify();
        dispatcher.Verify(
            x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.StorageError,
                    CancellationToken.None,
                    result
                ),
            Times.Once()
        );
        dispatcher.VerifyNoOtherCalls();
        wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Never());
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.FileName, saved.Title).ShouldBe((key, task.FileName, task.Title));
        var retained = await db.DownloadTaskOtherVideoFiles.AsNoTracking().SingleAsync(CancellationToken);
        (retained.ToKey(), retained.DownloadStatus, retained.DestinationFilePath).ShouldBe(
            (owner.ToKey(), status, path)
        );
        (await Mock.Container.Resolve<IFile>().ReadAllBytesAsync(path, CancellationToken)).ShouldBe(bytes);
    }

    [Test]
    [Arguments(true, DownloadStatus.Paused)]
    [Arguments(false, DownloadStatus.StorageError)]
    public async Task ShouldStopBeforeRenamingOrStartingDash_WhenDirectoryCreationFails(
        bool tooLong,
        DownloadStatus expected
    )
    {
        // Arrange
        await SetupDatabase(12023, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        var key = task.ToKey();
        task.DataTotal.ShouldBeGreaterThan(0);
        var directory = task.DownloadDirectory;
        Exception failure = tooLong ? new PathTooLongException() : new IOException("Volume unavailable");
        Mock.Mock<IDirectory>().Setup(x => x.CreateDirectory(directory)).Throws(failure);
        var handler = Mock.Create<EnsureDownloadDirectoryCommandHandler>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GetTranscodeUrlCommand>(c =>
                        c.DownloadTaskKey == key
                        && c.DecisionRequest.PlexApiRatingKey == task.PlexApiRatingKey
                        && c.DecisionRequest.PlexApiMediaId == task.PlexApiMediaId
                        && c.DecisionRequest.PlexApiPartId == task.PlexApiPartId
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetTranscodeUrlResult
                    {
                        DownloadUrl = "https://plex.example/start.mpd",
                        TranscodedQuality = VideoQuality.SD,
                    }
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
                    DownloadStatus.Queued,
                    3L,
                    expected,
                    CancellationToken.None,
                    It.IsAny<Result>()
                )
            )
            .ReturnsAsync((true, Result.Ok()));
        var wrapper = new Mock<IDashMpdCliWrapper>(MockBehavior.Strict);
        wrapper.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        await using var sut = CreateSut(wrapper);

        // Act
        var result = await sut.Start(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Message.ShouldContain(directory);
        if (tooLong)
            error.ShouldBeOfType<DownloadDirectoryInvalidPathError>();
        else
            error
                .ShouldBeOfType<DownloadDirectoryStorageError>()
                .Reasons.ShouldHaveSingleItem()
                .ShouldBeOfType<ExceptionalError>()
                .Exception.ShouldBeSameAs(failure);
        dispatcher.Verify();
        dispatcher.Verify(
            x => x.TryChangeStatusAsync(key, DownloadStatus.Queued, 3L, expected, CancellationToken.None, result),
            Times.Once()
        );
        dispatcher.VerifyNoOtherCalls();
        executor.Verify();
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(directory), Times.Once());
        wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Never());
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Never());
        var stored = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (stored.Id, stored.Title, stored.FileName, stored.DataReceived).ShouldBe(
            (task.Id, task.Title, task.FileName, task.DataReceived)
        );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldLeaveInterruptionStatusToJob_WhenDashIsCancelled(bool duringLookup)
    {
        // Arrange
        await SetupDatabase(12011, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var cancellation = ResultExtensions.TaskIsCancelled("DASH");
        SetupCommandExecutor(duringLookup ? cancellation.ToResult<GetTranscodeUrlResult>() : null);
        var wrapper = new Mock<IDashMpdCliWrapper>();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        using var completed = new Subject<DashDownloadCompletedEventArgs>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(3L)
            .Verifiable(Times.Exactly(duringLookup ? 1 : 2));
        if (!duringLookup)
        {
            SetupSpeedLimit(await IDbContext.GetPlexServerMachineIdentifierById(key.PlexServerId));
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
            wrapper.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
            wrapper.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
            wrapper.Setup(x => x.DownloadCompleted).Returns(completed.AsObservable());
            wrapper
                .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
                .Callback(() => entered.TrySetResult())
                .Returns(runner.Task);
        }
        var sut = CreateSut(wrapper);

        // Act
        var start = sut.Start(key, CancellationToken);
        if (!duringLookup)
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            completed.OnNext(new DashDownloadCompletedEventArgs(true, 1, cancellation));
            runner.SetResult(Result.Ok());
        }
        var result = await start.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(cancellation.Errors.Single());
        wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), duringLookup ? Times.Never() : Times.Once());
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("source", DownloadStatus.SourceUnavailable)]
    [Arguments("grant", DownloadStatus.AuthError)]
    [Arguments("json", DownloadStatus.Paused)]
    public async Task ShouldReturnFailedResult_WhenGetDashDownloadUrlFails(string kind, DownloadStatus expected)
    {
        await SetupDatabase(12003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);

        var failure = kind switch
        {
            "grant" => Result.Fail("No authorized Plex account").AddPlex401UnauthorizedError(),
            "json" => Result.Fail(new ExceptionalError(new JsonException("Invalid Plex decision"))),
            _ => Result.Fail("Could not get DASH URL"),
        };
        SetupCommandExecutor(failure.ToResult<GetTranscodeUrlResult>());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(downloadTask.Id)).Returns(3L).Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    expected,
                    CancellationToken.None,
                    It.Is<Result>(r => r.Errors.Single() == failure.Errors.Single())
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());

        var sut = CreateSut(dashWrapperMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.HasPlex401UnauthorizedError().ShouldBe(kind == "grant");
        result.Errors.Single().ShouldBeSameAs(failure.Errors.Single());
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        dashWrapperMock.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Never());
    }

    [Test]
    public async Task ShouldSetServerUnreachableStatus_WhenDashCompletesWithGatewayTimeoutError()
    {
        await SetupDatabase(12008, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    It.IsAny<DownloadStatus>(),
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed)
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

        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()))
            .Returns(Task.CompletedTask);

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();

        var networkErrorResult = Result.Fail("network error").Add504GatewayTimeoutError("network error");

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 1, networkErrorResult));
                return Task.FromResult(networkErrorResult);
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        using var logContext = TestCorrelator.CreateContext();
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.ShouldBeSameAs(networkErrorResult);
        result.GetStatusCode().ShouldBe(504);
        TestCorrelator.GetLogEventsFromCurrentContext().ShouldNotContain(x => x.Level == LogEventLevel.Error);

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DownloadStatus.Downloading,
                        4L,
                        DownloadStatus.ServerUnreachable,
                        CancellationToken.None,
                        result
                    ),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        dashWrapperMock.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(400)]
    [Arguments(404)]
    public async Task ShouldSetSourceUnavailableStatus_WhenDashRejectsTheSource(int statusCode)
    {
        // Arrange
        await SetupDatabase(12010, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    It.IsAny<DownloadStatus>(),
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed)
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

        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()))
            .Returns(Task.CompletedTask);

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();

        var rejection =
            statusCode == 400
                ? ResultExtensions.Create400BadRequestResult("DASH manifest rejected")
                : ResultExtensions.Create404NotFoundResult("DASH manifest missing");

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 1, rejection));
                return Task.FromResult(rejection);
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        using var logs = TestCorrelator.CreateContext();

        // Act
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);
        await sut.DisposeAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.GetStatusCode().ShouldBe(statusCode);
        TestCorrelator
            .GetLogEventsFromCurrentContext()
            .ShouldNotContain(x =>
                x.Level == LogEventLevel.Error && x.RenderMessage().Contains(rejection.Errors[0].Message)
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DownloadStatus.Downloading,
                        4L,
                        DownloadStatus.SourceUnavailable,
                        CancellationToken.None,
                        rejection
                    ),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldSetServerUnreachableStatus_WhenDashCompletesWithNetworkTimeoutError()
    {
        await SetupDatabase(12009, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    It.IsAny<DownloadStatus>(),
                    CancellationToken.None,
                    It.Is<Result>(r => r.IsFailed)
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

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();

        var networkTimeoutResult = Result.Fail("Download failed: network timeout: fetching DASH manifest timed out");

        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()))
            .Returns(Task.CompletedTask);

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 1, networkTimeoutResult));
                return Task.FromResult(networkTimeoutResult);
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        result.IsFailed.ShouldBeTrue();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        downloadTask.ToKey(),
                        DownloadStatus.Downloading,
                        4L,
                        DownloadStatus.ServerUnreachable,
                        CancellationToken.None,
                        result
                    ),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldDispatchProgressUpdate_WhenDashProgressEmits()
    {
        await SetupDatabase(12004, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                progressSubject.OnNext(
                    new DashDownloadProgress
                    {
                        Eta = 1,
                        Percent = 50,
                        DownloadedBytes = downloadTask.DataTotal / 2,
                        TotalBytes = downloadTask.DataTotal,
                        DownloadSpeedInBytes = 1024,
                        RawOutput = "{}",
                    }
                );

                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        result.IsSuccess.ShouldBeTrue();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.Is<DownloadTaskKey>(k => k.Id == downloadTask.Id),
                        It.Is<DownloadTaskProgress>(p =>
                            p.LifecycleRevision == 4L
                            && p.DataReceived == downloadTask.DataTotal / 2
                            && p.DownloadSpeed == 1024
                            && p.Percentage == 50
                            && p.TimeRemaining == 1
                        ),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldKeepDataTotalAtZero_WhenDashDoesNotReportTotalBytes()
    {
        await SetupDatabase(12007, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                progressSubject.OnNext(
                    new DashDownloadProgress
                    {
                        Eta = 42,
                        Percent = 12,
                        DownloadedBytes = 3_000,
                        TotalBytes = 0,
                        DownloadSpeedInBytes = 256,
                        RawOutput = "{}",
                    }
                );

                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        result.IsSuccess.ShouldBeTrue();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnProgressUpdated(
                        It.IsAny<DownloadTaskKey>(),
                        It.Is<DownloadTaskProgress>(p =>
                            p.DataTotal == 0 && p.Percentage == 12 && p.TimeRemaining == 42
                        ),
                        It.IsAny<DirectDownloadSnapshot?>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldNotMarkDownloadFinished_WhenProgressReaches100WithoutCompletionEvent()
    {
        await SetupDatabase(12005, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                progressSubject.OnNext(
                    new DashDownloadProgress
                    {
                        Eta = 0,
                        Percent = 100,
                        DownloadedBytes = downloadTask.DataTotal,
                        TotalBytes = downloadTask.DataTotal,
                        DownloadSpeedInBytes = 0,
                        RawOutput = "{}",
                    }
                );

                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        result.IsSuccess.ShouldBeTrue();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()), Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(DownloadTaskType.MovieData, "mp4", "unknown", "unknown", false)]
    [Arguments(DownloadTaskType.EpisodeData, "mp4", "copy", "transcode", false)]
    [Arguments(DownloadTaskType.MusicTrackData, "flac", "unknown", "unknown", false)]
    [Arguments(DownloadTaskType.PhotoAsset, "jpg", "unknown", "unknown", false)]
    [Arguments(DownloadTaskType.OtherVideoData, "avi", "transcode", "copy", false)]
    [Arguments(DownloadTaskType.MovieData, "mkv", "transcode", "transcode", false)]
    [Arguments(DownloadTaskType.MovieData, "mkv", "copy", "copy", true)]
    [Arguments(DownloadTaskType.EpisodeData, "mp4", "Copy", "Copy", true)]
    public async Task ShouldPreserveOriginalFileNameOnlyWhenBothStreamsAreCopied(
        DownloadTaskType taskType,
        string originalExtension,
        string videoDecision,
        string audioDecision,
        bool preserveName
    )
    {
        await SetupDatabase(12006, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 2;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
            config.MusicArtistDownloadTasksCount = 2;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
            config.PhotoFolderDownloadTasksCount = 2;
            config.PhotoImageDownloadTasksCount = 1;
            config.OtherVideoDownloadTasksCount = 2;
            config.OtherVideoFileDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        List<DownloadTaskFileBase> downloadTasks =
        [
            .. await dbContext.DownloadTaskMovieFile.ToListAsync(CancellationToken),
            .. await dbContext.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken),
            .. await dbContext.DownloadTaskMusicTrackFiles.ToListAsync(CancellationToken),
            .. await dbContext.DownloadTaskPhotoImageFiles.ToListAsync(CancellationToken),
            .. await dbContext.DownloadTaskOtherVideoFiles.ToListAsync(CancellationToken),
        ];
        var downloadTask = downloadTasks.First(x => x.DownloadTaskType == taskType);
        var originalName = $"Sample.Release.1080p.BluRay.x264.{originalExtension}";
        downloadTask.FileName = originalName;
        downloadTask.Title = "Original title";
        dbContext.Entry(downloadTask).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = downloadTask.ToKey();
        var serverMachineIdentifier = await dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);

        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor(
            Result.Ok(
                new GetTranscodeUrlResult
                {
                    DownloadUrl = "https://plex.example/start.mpd",
                    TranscodedQuality = VideoQuality.SD,
                    VideoDecision = videoDecision,
                    AudioDecision = audioDecision,
                    Manifest =
                        taskType == DownloadTaskType.MovieData && originalExtension == "mkv"
                            ? new DashManifestInfo(new DashRepresentation(1920, 1080, "avc1", null), null)
                            : null,
                }
            )
        );

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnProgressUpdated(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadTaskProgress>(),
                    It.IsAny<DirectDownloadSnapshot?>()
                )
            );

        var progressSubject = new Subject<DashDownloadProgress>();
        var outputSubject = new Subject<string>();
        DashMpdCliOptions? capturedOptions = null;

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(progressSubject.AsObservable());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(outputSubject.AsObservable());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(Observable.Empty<DashDownloadCompletedEventArgs>());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns<DashMpdCliOptions>(options =>
            {
                capturedOptions = options;
                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);

        var result = await sut.Start(key, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        capturedOptions.ShouldNotBeNull();

        result.Errors.Count.ShouldBe(0);
        var expectedName =
            preserveName ? originalName
            : originalExtension == "mkv" ? "Sample.Release.WEB-DL.1080p.mkv"
            : "Sample.Release.WEB-DL.480p.mkv";
        var expectedFinalPath = Path.Combine(downloadTask.DownloadDirectory, expectedName);
        capturedOptions.Output.ShouldBe(expectedFinalPath);

        var persistedTask = await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken);
        persistedTask.ShouldNotBeNull();
        persistedTask.FileName.ShouldBe(expectedName);
        persistedTask.Title.ShouldBe(preserveName ? "Original title" : expectedName);
        persistedTask.DownloadFilePath.RemoveReapTempSuffix().ShouldBe(expectedFinalPath);
        persistedTask.DestinationFilePath.ShouldBe(Path.Combine(downloadTask.DestinationDirectory, expectedName));

        foreach (var control in downloadTasks.Where(x => x.Id != key.Id || x.DownloadTaskType != taskType))
        {
            var persistedControl = await IDbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken);
            persistedControl.ShouldNotBeNull();
            persistedControl.FileName.ShouldBe(control.FileName);
            persistedControl.Title.ShouldBe(control.Title);
        }
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<GetTranscodeUrlResult>>>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(
                x => x.SendRefreshNotificationAsync(It.IsAny<RefreshDataType>()),
                preserveName ? Times.Never() : Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldStopDashProcessAndReturnCancelled_WhenCallerCancelsDuringStart()
    {
        // Arrange
        await SetupDatabase(12010, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();
        var dashStartEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerStopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerStopRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();

        SetupDownloadClaim(downloadTask.ToKey());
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
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                dashStartEntered.TrySetResult();
                return new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously).Task;
            });
        dashWrapperMock
            .Setup(x => x.StopAsync())
            .Returns(async () =>
            {
                runnerStopEntered.TrySetResult();
                await runnerStopRelease.Task;
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        using var cancellationTokenSource = new CancellationTokenSource();
        var sut = CreateSut(dashWrapperMock);

        // Act
        var startTask = sut.Start(downloadTask.ToKey(), cancellationTokenSource.Token);
        await dashStartEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellationTokenSource.CancelAsync();
        await runnerStopEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        startTask.IsCompleted.ShouldBeFalse();
        runnerStopRelease.TrySetResult();
        var result = await startTask.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        result.IsCancelled.ShouldBeTrue();
        dashWrapperMock.Verify();
        completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.TryChangeStatusAsync(
                        It.IsAny<DownloadTaskKey>(),
                        It.IsAny<DownloadStatus>(),
                        It.IsAny<long>(),
                        DownloadStatus.DownloadFinished,
                        It.IsAny<CancellationToken>(),
                        It.IsAny<Result?>()
                    ),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldPauseDownload_WhenDashCompletionReportsStorageAccessDenied()
    {
        // Arrange
        await SetupDatabase(30456, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var serverMachineIdentifier = await IDbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        SetupSpeedLimit(serverMachineIdentifier, 0);
        SetupCommandExecutor();
        var completionSubject = new Subject<DashDownloadCompletedEventArgs>();
        var accessDeniedFailure = Result.Fail(
            new ExceptionalError(new IOException("Write failed", new UnauthorizedAccessException("Permission denied")))
        );

        SetupDownloadClaim(downloadTask.ToKey());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Downloading,
                    4L,
                    DownloadStatus.Paused,
                    CancellationToken.None,
                    accessDeniedFailure
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());

        var dashWrapperMock = new Mock<IDashMpdCliWrapper>();
        dashWrapperMock.Setup(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        dashWrapperMock.Setup(x => x.StandardOutput).Returns(Observable.Empty<string>());
        dashWrapperMock.Setup(x => x.DownloadCompleted).Returns(completionSubject.AsObservable());
        dashWrapperMock
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns(() =>
            {
                completionSubject.OnNext(new DashDownloadCompletedEventArgs(false, 1, accessDeniedFailure));
                return Task.FromResult(Result.Ok());
            });
        dashWrapperMock.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok());
        dashWrapperMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var sut = CreateSut(dashWrapperMock);

        // Act
        var result = await sut.Start(downloadTask.ToKey(), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }
}
