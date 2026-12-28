using Autofac.Features.Indexed;
using Microsoft.Extensions.Hosting;
using Quartz;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class DownloadJobUnitTests : BaseUnitTest<DownloadJob>
{
    private static IJobExecutionContext SetupJobContext(DownloadTaskKey key)
    {
        var payload = new DownloadJobPayload(key).ToJobDataMap();
        var jobDetail = JobBuilder
            .Create<DownloadJob>()
            .WithIdentity(DownloadJob.GetJobKey(key.Id))
            .UsingJobData(payload)
            .Build();

        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail);
        context.SetupGet(x => x.MergedJobDataMap).Returns(payload);
        context.SetupGet(x => x.CancellationToken).Returns(CancellationToken.None);
        context.SetupGet(x => x.FireInstanceId).Returns("download-job-test");
        context.SetupProperty(x => x.Result);
        return context.Object;
    }

    [Test]
    public async Task ShouldRequireManualRetry_WhenPlexRejectsClientSelectionForTooManyStreams()
    {
        // Arrange
        await SetupDatabase(39401, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var context = SetupJobContext(key);
        var error = new PlexError("You have too many active streams.") { Code = 2007 };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken.None)
            )
            .ReturnsAsync(Result.Fail<PlexDownloadClientType>(error))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    key,
                    DownloadStatus.SourceUnavailable,
                    It.Is<Result>(r => r.Errors.Single() == error),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        job.Status.ShouldBe(JobStatus.Failed);
        job.ErrorSummary.ShouldBe(error.Message);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(404, DownloadStatus.SourceUnavailable)]
    [Arguments(400, DownloadStatus.SourceUnavailable)]
    [Arguments(408, DownloadStatus.ServerUnreachable)]
    [Arguments(502, DownloadStatus.ServerUnreachable)]
    [Arguments(503, DownloadStatus.ServerUnreachable)]
    [Arguments(HttpCodes.Status601PlexAuthenticationFailed, DownloadStatus.AuthError)]
    [Arguments(403, DownloadStatus.DownloadClientError)]
    public async Task ShouldSetExpectedStatus_WhenPlexClientSelectionFails(
        int statusCode,
        DownloadStatus expectedStatus
    )
    {
        // Arrange
        await SetupDatabase(39402, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken)).ToKey();
        var context = SetupJobContext(key);
        var failure = Result
            .Fail<PlexDownloadClientType>("Plex decision failed")
            .AddStatusCode((System.Net.HttpStatusCode)statusCode);
        var errors = failure.Errors;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken.None)
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    key,
                    expectedStatus,
                    It.Is<Result>(r => r.Errors.SequenceEqual(errors) && r.HasStatusCode(statusCode)),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.Errors.SequenceEqual(errors)),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        job.Status.ShouldBe(JobStatus.Failed);
        job.ErrorSummary.ShouldBe(errors[0].Message);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotReportConnectionFailure_WhenPlexClientSelectionIsCancelled()
    {
        // Arrange
        await SetupDatabase(39403, config => config.MovieDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var key = file.ToKey();
        var context = SetupJobContext(key);
        var cancelled = Result.Fail<PlexDownloadClientType>(new ExceptionalError(new TaskCanceledException()));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken.None)
            )
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
        Mock.Mock<ICommandExecutor>().Verify();
        clients.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSetFailedJobResult_WhenDownloadClientFails()
    {
        // Arrange
        await SetupDatabase(39393, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(downloadTask.ToKey());
        var startResult = Result.Fail("Download failed").Add503ServiceUnavailableError();
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(4);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.ServerUnreachable,
                    It.IsAny<Result>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask);
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(startResult);
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        var jobResult = context.Result.ShouldBeOfType<BackgroundJobResult>();
        jobResult.Status.ShouldBe(JobStatus.Failed);
        jobResult.ErrorSummary.ShouldBe(startResult.Errors[0].Message);
    }

    [Test]
    public async Task ShouldCaptureUnexpectedDownloadClientExceptionAtWorkerBoundary()
    {
        // Arrange
        await SetupDatabase(39391, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(downloadTask.ToKey());
        var exception = new InvalidOperationException("download client failed unexpectedly");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct));
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download))
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download), Times.Once());
    }

    [Test]
    public async Task ShouldCapturePostClientBoundaryException_WhenClientResultHandlingThrows()
    {
        // Arrange
        await SetupDatabase(39390, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(downloadTask.ToKey());
        var notificationException = new InvalidOperationException("download notification failed unexpectedly");
        var startResult = Result.Fail("Download failed").Add503ServiceUnavailableError();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.ServerUnreachable,
                    It.IsAny<Result>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask);
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(notificationException);
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download))
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(startResult);
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download), Times.Once());
    }

    [Test]
    public async Task ShouldCaptureDisposeExceptionAfterSuccessfulClientStartAtWorkerBoundary()
    {
        // Arrange
        await SetupDatabase(39389, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(downloadTask.ToKey());
        var disposeException = new InvalidOperationException("download client disposal failed unexpectedly");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct));
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download))
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        downloadClientMock
            .Setup(x => x.DisposeAsync())
            .Returns(() => new ValueTask(Task.FromException(disposeException)));
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download), Times.Once());
    }

    [Test]
    public async Task ShouldCaptureDisposeExceptionAfterFailedClientStartAtWorkerBoundary()
    {
        // Arrange
        await SetupDatabase(39388, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(downloadTask.ToKey());
        var disposeException = new InvalidOperationException("failed download client disposal failed unexpectedly");
        var startResult = Result.Fail("Download failed").Add503ServiceUnavailableError();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    DownloadStatus.ServerUnreachable,
                    It.IsAny<Result>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask);
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download))
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(startResult);
        downloadClientMock
            .Setup(x => x.DisposeAsync())
            .Returns(() => new ValueTask(Task.FromException(disposeException)));
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.Download), Times.Once());
    }

    [Test]
    [Arguments(PlexDownloadClientType.Direct, DownloadStatus.ServerUnreachable)]
    [Arguments(PlexDownloadClientType.Dash, DownloadStatus.DownloadClientError)]
    public async Task ShouldNotDispatchDuplicateFailureStatus_WhenDownloadClientAlreadyPersistedIt(
        PlexDownloadClientType clientType,
        DownloadStatus persistedStatus
    )
    {
        // Arrange
        await SetupDatabase(39392, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        var context = SetupJobContext(key);
        var startResult =
            clientType == PlexDownloadClientType.Dash
                ? Result.Fail(
                    new ExceptionalError(new IOException("DASH output file is empty; the download produced no data."))
                )
                : Result.Fail("Download failed").Add503ServiceUnavailableError();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), CancellationToken.None))
            .ReturnsAsync(Result.Ok(clientType));
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x => x.PublishAsync(new SendNotificationResult(startResult), CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(key, CancellationToken.None))
            .Returns(async () =>
            {
                (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
                (await db.SetDownloadStatus(key, persistedStatus, DownloadStatus.Downloading)).ShouldBe(1);
                return startResult;
            })
            .Verifiable(Times.Once());
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[clientType]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        job.Status.ShouldBe(JobStatus.Failed);
        job.ErrorSummary.ShouldBe(startResult.Errors[0].Message);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(persistedStatus);
        downloadClientMock.Verify();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldRequestPausedAfterStoppingDashClient_WhenClientStartIsCancelled(
        bool shutdown,
        bool serverPaused
    )
    {
        // Arrange
        await SetupDatabase(39394, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = downloadTask.ToKey();
        var context = SetupJobContext(key);
        var sequence = new MockSequence();
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(4);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<DeterminePlexDownloadClientCommand>(command => command.DownloadTaskKey == key),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Dash))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(key, CancellationToken.None))
            .ReturnsAsync(ResultExtensions.TaskIsCancelled(nameof(DownloadJob)))
            .Verifiable(Times.Once());
        client
            .InSequence(sequence)
            .Setup(x => x.StopAsync())
            .Returns(async () =>
            {
                if (serverPaused)
                    await IDbContext
                        .PlexServers.Where(x => x.Id == key.PlexServerId)
                        .ExecuteUpdateAsync(
                            p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
                            CancellationToken
                        );
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        Mock.Mock<IHostApplicationLifetime>()
            .SetupGet(x => x.ApplicationStopping)
            .Returns(new CancellationToken(shutdown));
        var expected = shutdown || serverPaused ? DownloadStatus.AutoPaused : DownloadStatus.Paused;
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .InSequence(sequence)
            .Setup(x => x.OnStatusChangedAsync(key, expected, CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        clients.Setup(x => x[PlexDownloadClientType.Dash]).Returns(client.Object).Verifiable(Times.Once());
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        Mock.Mock<ICommandExecutor>().Verify();
        client.Verify();
        clients.Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldSetDownloadAndDestinationPath_WhenDownloadTaskIsStarted()
    {
        // Arrange
        await SetupDatabase(39394, config =>
        {
            config.MovieDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var testDownloadTask = dbContext.DownloadTaskMovieFile.First();
        var expectedDestinationRootPath = testDownloadTask.DirectoryMeta.DestinationRootPath;
        await dbContext
            .DownloadTaskMovieFile.Where(x => x.Id == testDownloadTask.Id)
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(
                        task => task.DirectoryMeta,
                        testDownloadTask.DirectoryMeta with
                        {
                            DownloadRootPath = string.Empty,
                            MoveDestinationWasAbsent = true,
                        }
                    ),
                CancellationToken
            );
        Mock.Mock<IDownloadManagerSettings>().Setup(x => x.DownloadSegments).Returns(4);
        var context = SetupJobContext(testDownloadTask.ToKey());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());

        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);

        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        var downloadTaskResult = await dbContext.DownloadTaskMovieFile.FirstOrDefaultAsync(
            x => x.Id == testDownloadTask.Id,
            CancellationToken
        );
        downloadTaskResult.ShouldNotBeNull();

        var downloadFolder = await dbContext.GetDownloadFolder();
        var expectedDownloadRootPath = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        await dbContext.GetDefaultDestinationFolderPath(PlexMediaType.Movie);

        downloadTaskResult.DirectoryMeta.DownloadRootPath.ShouldBe(downloadFolder.DirectoryPath);
        downloadTaskResult.DirectoryMeta.DestinationRootPath.ShouldBe(expectedDestinationRootPath);
        downloadTaskResult.DirectoryMeta.MoveDestinationWasAbsent.ShouldBeFalse();
        downloadTaskResult.DownloadDirectory.ShouldContain(expectedDownloadRootPath);
        downloadTaskResult.DestinationDirectory.ShouldContain(downloadTaskResult.DirectoryMeta.MovieFolder);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        downloadClientMock.Verify(
            x => x.Start(It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        downloadClientMock.Verify(x => x.DisposeAsync(), Times.Once());
    }

    [Test]
    [Arguments(@"\\server")]
    [Arguments("C:relative")]
    public async Task ShouldPauseBeforeClientSelectionAndUseCorrectedFolderOnResume(string invalidRoot)
    {
        await SetupDatabase(39404, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var folder = await db.GetDownloadFolder();
        var metadata = file.DirectoryMeta with { DownloadRootPath = invalidRoot };
        await db
            .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(f => f.DirectoryMeta, metadata), CancellationToken);
        await db
            .FolderPaths.Where(x => x.Id == folder.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(f => f.DirectoryPath, invalidRoot), CancellationToken);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    key,
                    DownloadStatus.Paused,
                    It.Is<Result>(r => r.HasError<DownloadDirectoryInvalidPathError>()),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), CancellationToken.None))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct));
        var client = Mock.Mock<IPlexDownloadClient>();
        client.Setup(x => x.Start(key, CancellationToken.None)).ReturnsAsync(Result.Ok());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var index = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        index.Setup(x => x[PlexDownloadClientType.Direct]).Returns(client.Object);
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", index.Object));

        await sut.Execute(SetupJobContext(key));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        executor.Verify(
            x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        var corrected = Path.Combine(folder.DirectoryPath, "corrected");
        await db
            .FolderPaths.Where(x => x.Id == folder.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(f => f.DirectoryPath, corrected), CancellationToken);
        await db.SetDownloadStatus(key, DownloadStatus.Queued);
        await sut.Execute(SetupJobContext(key));
        var resumed = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        resumed.DirectoryMeta.DownloadRootPath.ShouldBe(corrected);
        resumed.DirectoryMeta.DestinationRootPath.ShouldBe(metadata.DestinationRootPath);
        client.Verify(x => x.Start(key, CancellationToken.None), Times.Once());

        // Further configuration changes must not redirect an existing, usable partial.
        await db
            .FolderPaths.Where(x => x.Id == folder.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(f => f.DirectoryPath, folder.DirectoryPath), CancellationToken);
        await db
            .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(f => f.DataReceived, 17L), CancellationToken);
        await sut.Execute(SetupJobContext(key));
        var pinned = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        pinned.DownloadFilePath.ShouldBe(resumed.DownloadFilePath);
        pinned.DataReceived.ShouldBe(17);
        client.Verify(x => x.Start(key, CancellationToken.None), Times.Exactly(2));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    public async Task ShouldReportStorageError_WhenNoDestinationFolderCanBeResolved()
    {
        // Arrange
        await SetupDatabase(39398, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = task.ToKey();
        await db
            .DownloadTaskMovieFile.Where(x => x.Id == task.Id)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(
                            x => x.DirectoryMeta,
                            task.DirectoryMeta with
                            {
                                DestinationRootPath = string.Empty,
                            }
                        )
                        .SetProperty(x => x.DestinationFolderPathId, (int?)null)
                        .SetProperty(x => x.DownloadStatus, DownloadStatus.Queued),
                CancellationToken
            );
        var fallback = await db.GetDefaultDestinationFolderPath(PlexMediaType.Movie);
        await db
            .PlexLibraries.Where(x => x.Id == task.PlexLibraryId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.DefaultDestinationId, (int?)null),
                CancellationToken
            );
        await db.FolderPaths.Where(x => x.Id == fallback.Id).ExecuteDeleteAsync(CancellationToken);
        var context = SetupJobContext(key);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.OnStatusChangedAsync(
                    key,
                    DownloadStatus.StorageError,
                    It.Is<Result>(r => r.Has404NotFoundError()),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        dispatcher.Verify();
        publisher.Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldDisposeDownloadClient_WhenJobExecutionCompletes()
    {
        // Arrange
        await SetupDatabase(39395, config =>
        {
            config.MovieDownloadTasksCount = 1;
        });

        var testDownloadTask = IDbContext.DownloadTaskMovieFile.First();
        using var capture = TestCorrelator.CreateContext();
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == testDownloadTask.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.DataReceived, 100L), CancellationToken);
        var context = SetupJobContext(testDownloadTask.ToKey());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());

        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok().WithSuccess(new VerifiedDownload("verified.mkv", 500L)))
            .Verifiable(Times.Once());
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[It.IsAny<PlexDownloadClientType>()]).Returns(downloadClientMock.Object);

        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        var summary = TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Single(e => e.Properties.ContainsKey("AverageSpeedBytesPerSecond"));
        summary.GetStringProperty("MediaFileName").ShouldBe("verified.mkv");
        summary.Properties["FileSizeBytes"].ShouldBeOfType<ScalarValue>().Value.ShouldBe(500L);
        var duration = summary
            .Properties["DurationMilliseconds"]
            .ShouldBeOfType<ScalarValue>()
            .Value.ShouldBeOfType<double>();
        var speed = summary
            .Properties["AverageSpeedBytesPerSecond"]
            .ShouldBeOfType<ScalarValue>()
            .Value.ShouldBeOfType<double>();
        (speed * duration / 1000).ShouldBe(400d, 0.001d);
        downloadClientMock.Verify();
        downloadClientMock.Verify(
            x => x.Start(It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldSetSourceUnavailableStatus_WhenClientStartFailsWithNotFound()
    {
        // Arrange
        await SetupDatabase(39396, config =>
        {
            config.MovieDownloadTasksCount = 1;
        });

        var testDownloadTask = IDbContext.DownloadTaskMovieFile.First();
        testDownloadTask.DownloadStatus = DownloadStatus.SourceUnavailable;
        await IDbContext.SaveChangesAsync(CancellationToken);

        var context = SetupJobContext(testDownloadTask.ToKey());

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var startResult = Result.Fail("Source is unavailable").Add404NotFoundError();
        var downloadClientMock = new Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(startResult)
            .Verifiable(Times.Once());
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<Result>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);

        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        using var capture = TestCorrelator.CreateContext();
        await sut.Execute(context);

        // Assert
        TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .ShouldNotContain(e => e.GetStringProperty("EventName") == "DownloadFinished");
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.IsAny<DownloadTaskKey>(),
                        DownloadStatus.SourceUnavailable,
                        It.IsAny<Result>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        downloadClientMock.Verify(
            x => x.Start(It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        downloadClientMock.Verify(x => x.DisposeAsync(), Times.Once());
    }

    [Test]
    public async Task ShouldSetAuthErrorStatus_WhenClientStartFailsWithoutAuthenticationToken()
    {
        // Arrange
        await SetupDatabase(39397, config =>
        {
            config.MovieDownloadTasksCount = 1;
        });

        var testDownloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(testDownloadTask.ToKey());

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var startResult = Result
            .Fail("Could not find any authenticationToken for PlexServer with id: 15")
            .AddPlex401UnauthorizedError();
        var downloadClientMock = new Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(startResult)
            .Verifiable(Times.Once());
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<Result>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);

        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        await sut.Execute(context);

        // Assert
        startResult.IsFailed.ShouldBeTrue();
        startResult.Errors.Count.ShouldBeGreaterThan(0);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id),
                        DownloadStatus.AuthError,
                        startResult,
                        CancellationToken.None
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        downloadClientMock.Verify(
            x => x.Start(It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        downloadClientMock.Verify(x => x.DisposeAsync(), Times.Once());
    }

    [Test]
    [Arguments("manifest400", DownloadStatus.SourceUnavailable)]
    [Arguments("streamLimit", DownloadStatus.SourceUnavailable)]
    [Arguments("dashTimeout", DownloadStatus.ServerUnreachable)]
    [Arguments("direct400", DownloadStatus.DownloadClientError)]
    [Arguments("generic", DownloadStatus.DownloadClientError)]
    [Arguments("http", DownloadStatus.ServerUnreachable)]
    [Arguments("transfer503", DownloadStatus.ServerUnreachable)]
    [Arguments("connection", DownloadStatus.ServerUnreachable)]
    [Arguments("disk", DownloadStatus.StorageError)]
    [Arguments("permission", DownloadStatus.Paused)]
    [Arguments("directory", DownloadStatus.Paused)]
    [Arguments("invalidPath", DownloadStatus.Paused)]
    [Arguments("space", DownloadStatus.StorageError)]
    [Arguments("probe401", DownloadStatus.AuthError)]
    [Arguments("pass", DownloadStatus.PlexPassRequired)]
    [Arguments("forbidden", DownloadStatus.DownloadClientError)]
    [Arguments("transfer401", DownloadStatus.AuthError)]
    public async Task ShouldSetExpectedStatus_WhenClientStartFails(string failureKind, DownloadStatus expectedStatus)
    {
        // Arrange
        await SetupDatabase(39397, config =>
        {
            config.MovieDownloadTasksCount = 1;
        });

        var testDownloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(testDownloadTask.ToKey());
        var clientType = failureKind is "manifest400" or "streamLimit" or "dashTimeout"
            ? PlexDownloadClientType.Dash
            : PlexDownloadClientType.Direct;

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(clientType))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var startResult = failureKind switch
        {
            "manifest400" or "direct400" => ResultExtensions.Create400BadRequestResult("Bad request"),
            "dashTimeout" => Result.Fail("DASH gateway timeout").Add504GatewayTimeoutError(),
            "streamLimit" => Result.Fail(new PlexError("Too many active streams") { Code = 2007 }),
            "http" => Result.Fail(
                new ExceptionalError(
                    new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.")
                )
            ),
            "transfer503" => Result.Fail(
                new ExceptionalError(
                    new HttpRequestException("Unavailable", null, System.Net.HttpStatusCode.ServiceUnavailable)
                )
            ),
            "connection" => Result.Fail(
                new ExceptionalError(new HttpRequestException(HttpRequestError.ConnectionError, "Connection failed"))
            ),
            "probe401" => Result.Fail("Unauthorized").Add401UnauthorizedError(),
            "pass" => Result.Fail(new PlexPassRequiredError()).Add403ForbiddenError(),
            "forbidden" => Result.Fail("Forbidden").Add403ForbiddenError(),
            "transfer401" => Result.Fail(
                new ExceptionalError(
                    new HttpRequestException("Unauthorized", null, System.Net.HttpStatusCode.Unauthorized)
                )
            ),
            "disk" => Result.Fail(new ExceptionalError(new IOException("Disk write failed."))),
            "permission" => Result.Fail(new ExceptionalError(new UnauthorizedAccessException())),
            "directory" => Result.Fail(new DownloadDirectoryAccessDeniedError("/downloads")),
            "invalidPath" => Result.Fail(new DownloadDirectoryInvalidPathError("C:relative")),
            "space" => Result.Fail(new DownloadDirectoryStorageError("/downloads", new Error("Disk full"))),
            _ => Result.Fail("Client failed to start"),
        };
        var downloadClientMock = new Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(startResult)
            .Verifiable(Times.Once());
        downloadClientMock.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<Result>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[clientType]).Returns(downloadClientMock.Object);

        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        using var logContext = TestCorrelator.CreateContext();
        await sut.Execute(context);

        // Assert
        if (clientType == PlexDownloadClientType.Dash)
        {
            TestCorrelator
                .GetLogEventsFromCurrentContext()
                .Where(x => x.Level == LogEventLevel.Error && x.RenderMessage().Contains(startResult.Errors[0].Message))
                .ShouldHaveSingleItem();
        }
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(
                x =>
                    x.OnStatusChangedAsync(
                        It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id),
                        expectedStatus,
                        It.Is<Result>(result => ReferenceEquals(result, startResult)),
                        CancellationToken.None
                    ),
                Times.Once()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        downloadClientMock.Verify(
            x => x.Start(It.Is<DownloadTaskKey>(key => key.Id == testDownloadTask.Id), It.IsAny<CancellationToken>()),
            Times.Once()
        );
        downloadClientMock.Verify(x => x.DisposeAsync(), Times.Once());
    }

    [Test]
    [Arguments(false, DownloadStatus.Queued)]
    [Arguments(true, DownloadStatus.Queued)]
    [Arguments(true, DownloadStatus.AutoPaused)]
    public async Task ShouldKeepFileEligibleWithoutStartingClient_WhenServerPauseWins(
        bool duringSelection,
        DownloadStatus initialStatus
    )
    {
        // Arrange
        await SetupDatabase(39405, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        await db.SetDownloadStatus(key, initialStatus);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(initialStatus);
        var context = SetupJobContext(key);
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        var executor = Mock.Mock<ICommandExecutor>();
        var selection = new DeterminePlexDownloadClientCommand(
            key,
            new TranscodeDecisionRequest(file.PlexApiRatingKey, file.PlexApiMediaId, file.PlexApiPartId)
        );
        Task<int> PauseAsync() =>
            db
                .PlexServers.Where(x => x.Id == file.PlexServerId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsDownloadsPausedByUser, true), CancellationToken);
        if (duringSelection)
            executor
                .Setup(x => x.Send(selection, CancellationToken.None))
                .Returns(async () =>
                {
                    (await PauseAsync()).ShouldBe(1);
                    return Result.Ok(PlexDownloadClientType.Direct);
                });
        else
            (await PauseAsync()).ShouldBe(1);
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        await sut.Execute(context);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        (await db.IsDownloadsPausedByUser(file.PlexServerId)).ShouldBeTrue();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(initialStatus);
        executor.Verify(x => x.Send(selection, CancellationToken.None), duringSelection ? Times.Once() : Times.Never());
        executor.VerifyNoOtherCalls();
        clients.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotStartClient_WhenQueuedJobReachesPausedTask()
    {
        // Arrange
        await SetupDatabase(39401, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        await dbContext.SetDownloadStatus(downloadTask.ToKey(), DownloadStatus.Paused);
        var context = SetupJobContext(downloadTask.ToKey());

        // Act
        await Sut.Execute(context);

        // Assert
        var result = context.Result.ShouldBeOfType<BackgroundJobResult>();
        result.Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldNotStartClient_WhenQueuedJobReachesStoppedTask()
    {
        // Arrange
        await SetupDatabase(39402, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        await dbContext.SetDownloadStatus(downloadTask.ToKey(), DownloadStatus.Stopped);
        var context = SetupJobContext(downloadTask.ToKey());

        // Act
        await Sut.Execute(context);

        // Assert
        var result = context.Result.ShouldBeOfType<BackgroundJobResult>();
        result.Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(DownloadStatus.Paused, true)]
    [Arguments(DownloadStatus.Stopped, false)]
    public async Task ShouldPreserveNewerStateWithoutNotification_WhenClientSelectionFailsAfterControlAction(
        DownloadStatus status,
        bool notFound
    )
    {
        // Arrange
        await SetupDatabase(39404, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Queued)).ShouldBe(1);
        var context = SetupJobContext(key);
        var failure = Result.Fail<PlexDownloadClientType>("Client selection failed");
        if (notFound)
            failure.Add404NotFoundError();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    new DeterminePlexDownloadClientCommand(
                        key,
                        new TranscodeDecisionRequest(file.PlexApiRatingKey, file.PlexApiMediaId, file.PlexApiPartId)
                    ),
                    CancellationToken.None
                )
            )
            .Returns(async () =>
            {
                using var competing = IDbContext;
                (await competing.SetDownloadStatus(key, status, DownloadStatus.Queued)).ShouldBe(1);
                return failure;
            })
            .Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        await sut.Execute(context);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        job.Status.ShouldBe(JobStatus.Failed);
        job.ErrorSummary.ShouldBe(failure.Errors[0].Message);
        (await db.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(status);
        executor.Verify();
        clients.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldNotStartClient_WhenTaskIsPausedDuringClientResolution()
    {
        // Arrange
        await SetupDatabase(39403, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var downloadTask = await dbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var context = SetupJobContext(downloadTask.ToKey());
        var clientResolutionStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var resumeClientResolution = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), CancellationToken.None))
            .Returns(async () =>
            {
                clientResolutionStarted.TrySetResult(true);
                await resumeClientResolution.Task;
                return Result.Ok(PlexDownloadClientType.Direct);
            })
            .Verifiable(Times.Once());
        var downloadClientMock = new Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(It.IsAny<DownloadTaskKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        var downloadClientIndexMock = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>();
        downloadClientIndexMock.Setup(x => x[PlexDownloadClientType.Direct]).Returns(downloadClientMock.Object);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", downloadClientIndexMock.Object)
        );

        // Act
        var executeTask = sut.Execute(context);
        await clientResolutionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await dbContext.SetDownloadStatus(downloadTask.ToKey(), DownloadStatus.Paused);
        resumeClientResolution.TrySetResult(true);
        await executeTask;

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ICommandExecutor>().Verify();
        downloadClientMock.Verify();
    }
}
