using Autofac.Features.Indexed;
using Microsoft.Extensions.Hosting;
using Quartz;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class DownloadJobUnitTests : BaseUnitTest<DownloadJob>
{
    private IJobExecutionContext SetupJobContext(DownloadTaskKey key)
    {
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L);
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
    public async Task ShouldRunOnlyOneClientPerServer_WhenReplacementFiresDuringHandoff()
    {
        // Arrange
        await SetupDatabase(39406, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });
        var db = IDbContext;
        var roots = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        new[] { roots[0], roots[1] }.SetRelationshipIds(libraries[0].PlexServerId, libraries[0].Id);
        new[] { roots[2] }.SetRelationshipIds(libraries[1].PlexServerId, libraries[1].Id);
        await db.SaveChangesAsync(CancellationToken);
        var first = roots[0].Children.Single().ToKey();
        var replacement = roots[1].Children.Single().ToKey();
        var other = roots[2].Children.Single().ToKey();
        replacement.PlexServerId.ShouldBe(first.PlexServerId);
        other.PlexServerId.ShouldNotBe(first.PlexServerId);
        var firstContext = SetupJobContext(first);
        var withdrawnContext = SetupJobContext(replacement);
        var nextContext = SetupJobContext(replacement);
        var otherContext = SetupJobContext(other);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var withdrawn = new CancellationTokenSource();
        var executor = Mock.Mock<ICommandExecutor>();
        foreach (var key in new[] { first, replacement, other })
        {
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Queued);
            executor
                .Setup(x =>
                    x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
                )
                .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
                .Verifiable(Times.Once());
        }
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(first, CancellationToken))
            .Returns(() =>
            {
                entered.SetResult();
                return finish.Task;
            })
            .Verifiable(Times.Once());
        client.Setup(x => x.Start(other, CancellationToken)).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        client.Setup(x => x.Start(replacement, CancellationToken)).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Exactly(3));
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Direct]).Returns(client.Object).Verifiable(Times.Exactly(3));
        DownloadJob CreateJob() =>
            Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        var running = CreateJob().Execute(firstContext, CancellationToken).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        Task next;
        try
        {
            var pending = CreateJob().Execute(withdrawnContext, withdrawn.Token).AsTask();
            pending.IsCompleted.ShouldBeFalse();
            await withdrawn.CancelAsync();
            await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            withdrawnContext.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
            next = CreateJob().Execute(nextContext, CancellationToken).AsTask();
            await CreateJob()
                .Execute(otherContext, CancellationToken)
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            next.IsCompleted.ShouldBeFalse();
            client.Verify(x => x.Start(replacement, It.IsAny<CancellationToken>()), Times.Never());
            client.Verify(x => x.Start(other, CancellationToken), Times.Once());
        }
        finally
        {
            finish.TrySetException(new IOException("Client interrupted"));
        }
        await Task.WhenAll(running, next).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        firstContext.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        BackgroundJobTerminalOutcome.From(nextContext, null).Status.ShouldBe(JobStatus.Completed);
        BackgroundJobTerminalOutcome.From(otherContext, null).Status.ShouldBe(JobStatus.Completed);
        foreach (var key in new[] { first, replacement, other })
            Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Exactly(2));
        executor.Verify();
        executor.VerifyNoOtherCalls();
        clients.Verify();
        client.Verify();
        client.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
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
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.SourceUnavailable,
                    CancellationToken.None,
                    It.Is<Result>(r => r.Errors.Single() == error)
                )
            )
            .ReturnsAsync((true, Result.Ok()))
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
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    expectedStatus,
                    CancellationToken.None,
                    It.Is<Result>(r => r.Errors.SequenceEqual(errors) && r.HasStatusCode(statusCode))
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.Result.Errors.SequenceEqual(errors)
                        && n.DownloadTask == key
                        && n.FailureStatus == expectedStatus
                        && !n.IsRetry
                    ),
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Exactly(2));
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Once());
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
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.ServerUnreachable,
                    CancellationToken.None,
                    startResult
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.Result.Errors.SequenceEqual(startResult.Errors)
                        && n.DownloadTask == downloadTask.ToKey()
                        && n.FailureStatus == DownloadStatus.ServerUnreachable
                        && !n.IsRetry
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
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
        var jobResult = context.Result.ShouldBeOfType<BackgroundJobResult>();
        jobResult.Status.ShouldBe(JobStatus.Failed);
        jobResult.ErrorSummary.ShouldBe(startResult.Errors[0].Message);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("start", DownloadStatus.DownloadClientError)]
    [Arguments("dispose", DownloadStatus.DownloadClientError)]
    [Arguments("notification", DownloadStatus.DownloadClientError)]
    [Arguments("stop", DownloadStatus.DownloadClientError)]
    [Arguments("returned", DownloadStatus.ServerUnreachable)]
    public async Task ShouldContinueWithWaitingFile_WhenActiveDownloadFails(
        string failurePoint,
        DownloadStatus expected
    )
    {
        // Arrange
        await SetupDatabase(39391, config => config.MovieDownloadTasksCount = 3);
        using var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var key = files[0].ToKey();
        var parent = files[0].ToParentKey();
        var waiting = files[1].ToKey();
        var moving = files[2].ToKey();
        waiting.PlexServerId.ShouldBe(key.PlexServerId);
        moving.PlexServerId.ShouldBe(key.PlexServerId);
        files[0].DownloadStatus = DownloadStatus.AutoPaused;
        files[1].DownloadStatus.ShouldBe(DownloadStatus.Queued);
        files[2].DownloadStatus = DownloadStatus.Moving;
        files[2].CurrentFileTransferBytesOffset = files[2].FileDataTransferred = 321;
        await db.SaveChangesAsync(CancellationToken);
        await db.DetermineDownloadStatus(key, CancellationToken);
        var context = SetupJobContext(key);
        var exception = new InvalidOperationException("Download client failed unexpectedly");
        var returnedFailure = Result.Fail(new ExceptionalError(exception));
        if (failurePoint == "returned")
            returnedFailure.Add503ServiceUnavailableError();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new Mock<TimeProvider>(MockBehavior.Strict);
        clock.Setup(x => x.GetUtcNow()).Returns(DateTimeOffset.UnixEpoch).Verifiable(Times.Exactly(3));
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
            .ReturnsAsync([])
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.StartDownloadTaskJob(key, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(waiting, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.IsServerDownloading(key.PlexServerId)).ReturnsAsync(true).Verifiable(Times.Once());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadResumedAsync(key.Id, key.Type, DownloadStatus.Downloading))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(key, CancellationToken))
            .Callback(() => entered.SetResult())
            .Returns(finish.Task)
            .Verifiable(Times.Once());
        if (failurePoint == "stop")
            client.Setup(x => x.StopAsync()).ReturnsAsync(returnedFailure).Verifiable(Times.Once());
        client
            .Setup(x => x.DisposeAsync())
            .Returns(() => failurePoint == "dispose" ? ValueTask.FromException(exception) : ValueTask.CompletedTask)
            .Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Direct]).Returns(client.Object).Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken))
            .Returns(() =>
                failurePoint == "notification"
                    ? Task.FromException(new IOException("Notification failed"))
                    : Task.CompletedTask
            )
            .Verifiable(Times.Once());
        publisher
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        ResultBase? captured = null;
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.Download))
            .Callback<ResultBase, TelemetryActivity>((result, _) => captured = result)
            .Verifiable(Times.Once());
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", clients.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher)
        );
        var queue = Mock.Create<DownloadQueue>(new NamedParameter("timeProvider", clock.Object));
        var first = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);
        first.IsSuccess.ShouldBeTrue();
        first.Errors.ShouldBeEmpty();
        first.Value.ShouldNotBeNull().ToKey().ShouldBe(key);

        // Act
        var running = sut.Execute(context, CancellationToken).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken);
            (await db.GetDownloadStatusAsync(parent)).ShouldBe(DownloadStatus.Downloading);
            var reset = await dispatcher.ResetProgressAsync(
                key,
                dispatcher.GetLifecycleRevision(key.Id),
                1000,
                CancellationToken
            );
            reset.IsSuccess.ShouldBeTrue();
            reset.Errors.ShouldBeEmpty();
            var progress = new DownloadTaskProgress
            {
                DataTotal = 1000,
                DataReceived = 250,
                Percentage = 25,
            };
            (await db.UpdateDownloadProgress(key, progress, null, CancellationToken)).ShouldBe(1);
            dispatcher.OnProgressUpdated(
                key,
                progress with
                {
                    LifecycleRevision = dispatcher.GetLifecycleRevision(key.Id),
                    DataReceived = 420,
                    Percentage = 42,
                    DownloadSpeed = 20,
                    TimeRemaining = 29,
                },
                new DirectDownloadSnapshot
                {
                    SaveProgress = 40,
                    Status = 2,
                    Urls = ["http://plex/file.mkv"],
                    TotalFileSize = 1000,
                    FileName = files[0].DownloadFilePath.RemoveReapTempSuffix(),
                    DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
                    IsSupportDownloadInRange = true,
                    Chunks =
                    [
                        new DirectDownloadSnapshotChunk
                        {
                            Id = "first",
                            Start = 0,
                            End = 999,
                            Position = 400,
                            MaxTryAgainOnFailure = 3,
                            Timeout = 1000,
                        },
                    ],
                }
            );
        }
        finally
        {
            if (failurePoint == "dispose")
                finish.TrySetResult(Result.Ok());
            else if (failurePoint == "stop")
                finish.TrySetResult(ResultExtensions.TaskIsCancelled("Client"));
            else if (failurePoint == "returned")
                finish.TrySetResult(returnedFailure);
            else
                finish.TrySetException(exception);
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        await Mock.Create<DownloadJobListener>().JobWasExecuted(context, null, CancellationToken);
        var next = await queue.CheckDownloadQueueServer(key.PlexServerId, CancellationToken);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        (job.Status, job.ErrorSummary).ShouldBe((JobStatus.Failed, exception.Message));
        var failure = captured.ShouldNotBeNull();
        failure.IsFailed.ShouldBeTrue();
        failure.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(exception);
        telemetry.Verify();
        telemetry.Verify(x => x.CompleteDownloadJob(It.IsAny<System.Diagnostics.Activity?>(), failure), Times.Once());
        publisher.Verify(
            x => x.PublishAsync(It.Is<SendNotificationResult>(e => e.Result == failure), CancellationToken),
            Times.Once()
        );
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        saved
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe([(key, expected), (waiting, DownloadStatus.Queued), (moving, DownloadStatus.Moving)]);
        (saved[0].ParentId, saved[0].DataReceived, saved[0].DataTotal, saved[0].Percentage).ShouldBe(
            (parent.Id, 420L, 1000L, 42m)
        );
        (saved[0].DownloadSpeed, saved[0].FileTransferSpeed, saved[0].TimeRemaining).ShouldBe((0L, 0L, 0));
        var checkpoint = saved[0].DirectDownloadSnapshot.ShouldNotBeNull();
        checkpoint.SaveProgress.ShouldBe(40);
        checkpoint.Chunks.Select(x => (x.Id, x.Start, x.End, x.Position)).ShouldBe([("first", 0L, 999L, 400L)]);
        (await after.GetDownloadStatusAsync(parent)).ShouldBe(expected);
        (saved[2].FileDataTransferred, saved[2].CurrentFileTransferBytesOffset).ShouldBe((321L, 321L));
        next.IsSuccess.ShouldBeTrue();
        next.Errors.ShouldBeEmpty();
        next.Value.ShouldNotBeNull().ToKey().ShouldBe(waiting);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
        client.Verify();
        client.VerifyNoOtherCalls();
        clients.Verify();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        clock.Verify();
    }

    [Test]
    public async Task ShouldKeepStopAndReleaseWorkerOnlyAfterReconciliation_WhenStopWinsTheFailureWrite()
    {
        // Arrange
        await SetupDatabase(39409, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var context = SetupJobContext(key);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource<IReaparrDbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("Download interrupted");
        var factory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        factory
            .Setup(x => x.CreateAsync())
            .Callback(() => writing.SetResult())
            .Returns(resume.Task)
            .Verifiable(Times.Once());
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>(
            new NamedParameter("dbContextFactory", factory.Object)
        );
        var admission = Mock.Container.Resolve<DownloadAdmission>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(key, CancellationToken))
            .Callback(() => entered.SetResult())
            .Returns(finish.Task)
            .Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Direct]).Returns(client.Object).Verifiable(Times.Once());
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", clients.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher)
        );

        // Act
        var running = sut.Execute(context, CancellationToken).AsTask();
        Task<IDisposable> replacement;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
            finish.SetException(failure);
            await writing.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            replacement = admission.EnterJobAsync(key.PlexServerId, CancellationToken).AsTask();
            replacement.IsCompleted.ShouldBeFalse();
            var stop = await db.ResetDownloadTaskProgress(key, DownloadStatus.Stopped, CancellationToken);
            stop.IsSuccess.ShouldBeTrue();
            stop.Errors.ShouldBeEmpty();
            await db.DetermineDownloadStatus(key, CancellationToken);
        }
        finally
        {
            finish.TrySetException(failure);
            resume.TrySetResult(IDbContext);
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        using var acquired = await replacement.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        (job.Status, job.ErrorSummary).ShouldBe((JobStatus.Failed, failure.Message));
        var saved = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe((key, DownloadStatus.Stopped, 0L));
        (await db.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(DownloadStatus.Stopped);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(0L);
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        factory.Verify();
        clients.Verify();
        client.Verify();
        client.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Paused, true)]
    [Arguments(DownloadStatus.Stopped, true)]
    [Arguments(DownloadStatus.Restarting, true)]
    [Arguments(DownloadStatus.Queued, true)]
    [Arguments(DownloadStatus.DownloadFinished, true)]
    [Arguments(DownloadStatus.Moving, true)]
    [Arguments(DownloadStatus.AutoPaused, false)]
    [Arguments(DownloadStatus.Stopped, false)]
    [Arguments(DownloadStatus.Restarting, false)]
    [Arguments(DownloadStatus.DownloadFinished, false)]
    public async Task ShouldNotReplaceNewerStateOrNotify_WhenClientFailsLate(DownloadStatus newer, bool throws)
    {
        // Arrange
        await SetupDatabase(39407, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var parent = file.ToParentKey();
        var context = SetupJobContext(key);
        var error = new InvalidOperationException("Late failure");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Dash))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(key, CancellationToken))
            .Callback(() => entered.SetResult())
            .Returns(finish.Task)
            .Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Dash]).Returns(client.Object).Verifiable(Times.Once());
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        var running = sut.Execute(context, CancellationToken).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
            (await db.SetDownloadStatus(key, newer, DownloadStatus.Downloading)).ShouldBe(1);
            await db.DetermineDownloadStatus(key, CancellationToken);
        }
        finally
        {
            if (throws)
                finish.TrySetException(error);
            else
                finish.TrySetResult(Result.Fail(new ExceptionalError(error)));
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        (job.Status, job.ErrorSummary).ShouldBe((JobStatus.Failed, error.Message));
        (await db.GetDownloadStatusAsync(key)).ShouldBe(newer);
        (await db.GetDownloadStatusAsync(parent)).ShouldBe(newer);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Exactly(2));
        executor.Verify();
        clients.Verify();
        client.Verify();
        client.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, true, DownloadStatus.Downloading)]
    [Arguments(true, false, DownloadStatus.Downloading)]
    [Arguments(false, true, DownloadStatus.Paused)]
    [Arguments(false, false, DownloadStatus.AutoPaused)]
    public async Task ShouldRespectInterruptionOwner_WhenActiveClientCancels(
        bool interrupted,
        bool throws,
        DownloadStatus expected
    )
    {
        // Arrange
        await SetupDatabase(39408, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var parent = file.ToParentKey();
        var context = SetupJobContext(key);
        using var jobCancellation = new CancellationTokenSource();
        var token = jobCancellation.Token;
        var cancellation = new OperationCanceledException("Client cancelled", token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), token))
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Dash))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(key, token))
            .Callback(() => entered.SetResult())
            .Returns(finish.Task)
            .Verifiable(Times.Once());
        if (!interrupted && !throws)
            client.Setup(x => x.StopAsync()).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Dash]).Returns(client.Object).Verifiable(Times.Once());
        var lifetime = Mock.Mock<IHostApplicationLifetime>();
        if (!interrupted)
            lifetime
                .SetupGet(x => x.ApplicationStopping)
                .Returns(new CancellationToken(expected == DownloadStatus.AutoPaused))
                .Verifiable(Times.Once());
        var notifications = Mock.Mock<INotificationIntegration>();
        if (expected == DownloadStatus.AutoPaused)
            notifications
                .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, expected))
                .ReturnsAsync(true)
                .Verifiable(Times.Once());
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", clients.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher)
        );

        // Act
        var running = sut.Execute(context, token).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
            await db.DetermineDownloadStatus(key, CancellationToken);
            dispatcher.OnProgressUpdated(
                key,
                new DownloadTaskProgress
                {
                    DataTotal = 1000,
                    DataReceived = 410,
                    Percentage = 41,
                }
            );
            if (interrupted)
                await jobCancellation.CancelAsync();
        }
        finally
        {
            if (throws)
                finish.TrySetException(cancellation);
            else
                finish.TrySetResult(Result.Fail(new ExceptionalError(cancellation)));
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        (job.Status, job.ErrorSummary).ShouldBe((JobStatus.Cancelled, cancellation.Message));
        var saved = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe(
            (key, expected, interrupted ? file.DataReceived : 410L)
        );
        (await db.GetDownloadStatusAsync(parent)).ShouldBe(expected);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(interrupted ? 0L : 1L);
        client.Verify();
        client.VerifyNoOtherCalls();
        clients.Verify();
        executor.Verify();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
        lifetime.Verify();
        lifetime.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, true, false)]
    [Arguments(false, true, false)]
    [Arguments(true, true, true)]
    [Arguments(true, false, true)]
    [Arguments(false, true, true)]
    public async Task ShouldHandOffOnlyVerifiedOutput_WhenClientFinishesDuringStartOrStop(
        bool verified,
        bool duringStop,
        bool disposalFails
    )
    {
        // Arrange
        await SetupDatabase(39410, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        var context = SetupJobContext(key);
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var clientEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientFinished = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalError = new IOException("Download client disposal failed");
        var admission = Mock.Container.Resolve<DownloadAdmission>();
        var clientType = duringStop ? PlexDownloadClientType.Dash : PlexDownloadClientType.Direct;
        var cancellation = ResultExtensions.TaskIsCancelled("DASH");
        var result = Result.Ok();
        if (verified)
            result.WithSuccess(new VerifiedDownload(file.FileName, 7654));
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(clientType))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        if (duringStop)
            client.Setup(x => x.Start(key, CancellationToken)).ReturnsAsync(cancellation).Verifiable(Times.Once());
        var completion = duringStop
            ? client.Setup(x => x.StopAsync())
            : client.Setup(x => x.Start(key, CancellationToken));
        completion.Callback(() => clientEntered.SetResult()).Returns(clientFinished.Task).Verifiable(Times.Once());
        client
            .Setup(x => x.DisposeAsync())
            .Callback(() => disposing.SetResult())
            .Returns(() => new ValueTask(disposed.Task))
            .Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[clientType]).Returns(client.Object).Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileQueue>();
        moves
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken, null))
            .ReturnsAsync(Result.Ok())
            .Verifiable(verified ? Times.Once() : Times.Never());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));
        var listener = Mock.Create<DownloadJobListener>();
        var telemetry = Mock.Mock<ITelemetry>();

        // Act
        var running = sut.Execute(context, CancellationToken).AsTask();
        Task<IDisposable> replacement;
        try
        {
            await clientEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await db.SetDownloadStatus(key, DownloadStatus.Downloading, DownloadStatus.Queued)).ShouldBe(1);
            var progress = new DownloadTaskProgress
            {
                DataTotal = 7654,
                DataReceived = 7654,
                Percentage = 100,
            };
            (await db.UpdateDownloadProgress(key, progress, null, CancellationToken)).ShouldBe(1);
            (await db.SetDownloadStatus(key, DownloadStatus.DownloadFinished, DownloadStatus.Downloading)).ShouldBe(1);
            await db.DetermineDownloadStatus(key, CancellationToken);
            clientFinished.SetResult(result);
            await disposing.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            replacement = admission.EnterJobAsync(key.PlexServerId, CancellationToken).AsTask();
            replacement.IsCompleted.ShouldBeFalse();
            running.IsCompleted.ShouldBeFalse();
            moves.VerifyNoOtherCalls();
            publisher.VerifyNoOtherCalls();
        }
        finally
        {
            clientFinished.TrySetResult(result);
            if (disposalFails)
                disposed.TrySetException(disposalError);
            else
                disposed.TrySetResult();
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        using var acquired = await replacement.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        await listener.JobWasExecuted(context, null, CancellationToken);

        // Assert
        var outcome = BackgroundJobTerminalOutcome.From(context, null);
        outcome.Status.ShouldBe(
            verified ? JobStatus.Completed
            : disposalFails ? JobStatus.Failed
            : JobStatus.Cancelled
        );
        outcome.ErrorSummary.ShouldBe(
            verified ? null
            : disposalFails ? disposalError.Message
            : cancellation.Errors.Single().Message
        );
        telemetry.Verify(
            x => x.CaptureException(disposalError, TelemetryActivity.Download),
            verified && disposalFails ? Times.Once() : Times.Never()
        );
        telemetry.Verify(
            x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.Download),
            verified ? Times.Never() : Times.Once()
        );
        if (verified)
            telemetry.Verify(
                x => x.CompleteDownloadJob(It.IsAny<System.Diagnostics.Activity?>(), result),
                Times.Once()
            );
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DataTotal).ShouldBe(
            (key, DownloadStatus.DownloadFinished, 7654L, 7654L)
        );
        (await after.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(DownloadStatus.DownloadFinished);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Exactly(2));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        executor.Verify();
        clients.Verify();
        client.Verify();
        client.VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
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
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.ServerUnreachable,
                    CancellationToken.None,
                    startResult
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(notificationException);
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CaptureErrors(
                    It.Is<ResultBase>(r =>
                        r.IsFailed
                        && r.Errors.OfType<ExceptionalError>()
                            .Any(e => ReferenceEquals(e.Exception, notificationException))
                    ),
                    TelemetryActivity.Download
                )
            )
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldCaptureDisposeExceptionAfterSuccessfulClientStartAtWorkerBoundary()
    {
        // Arrange
        await SetupDatabase(39389, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var context = SetupJobContext(downloadTask.ToKey());
        ExpectRecovery(downloadTask.ToKey());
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
                x.TryChangeStatusAsync(
                    downloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.ServerUnreachable,
                    CancellationToken.None,
                    startResult
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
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
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        var context = SetupJobContext(key);
        (await db.SetDownloadStatus(key, persistedStatus, DownloadStatus.Queued)).ShouldBe(1);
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
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.Result.Errors.SequenceEqual(startResult.Errors)
                        && n.DownloadTask == key
                        && n.FailureStatus == persistedStatus
                        && n.IsRetry
                    ),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var downloadClientMock = Mock.Mock<IPlexDownloadClient>();
        downloadClientMock
            .Setup(x => x.Start(key, CancellationToken.None))
            .Returns(async () =>
            {
                (await db.SetDownloadStatus(key, DownloadStatus.Downloading, persistedStatus)).ShouldBe(1);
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Exactly(2));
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
        downloadTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(3L).Verifiable(Times.Exactly(2));
        dispatcher
            .InSequence(sequence)
            .Setup(x => x.TryChangeStatusAsync(key, DownloadStatus.Queued, 3L, expected, CancellationToken.None, null))
            .ReturnsAsync((true, Result.Ok()))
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
        ExpectRecovery(testDownloadTask.ToKey());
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
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.Paused,
                    CancellationToken.None,
                    It.Is<Result>(r => r.HasError<DownloadDirectoryInvalidPathError>())
                )
            )
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.FailureStatus == DownloadStatus.Paused && n.DownloadTask == key
                    ),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        ExpectRecovery(key, 2);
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
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Queued,
                    3L,
                    DownloadStatus.StorageError,
                    CancellationToken.None,
                    It.Is<Result>(r => r.Has404NotFoundError())
                )
            )
            .ReturnsAsync((true, Result.Ok()))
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

    private void ExpectRecovery(DownloadTaskKey key, int count = 1) =>
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.DownloadTask == key && n.Result.IsSuccess && n.FailureStatus == null
                    ),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(count));

    [Test]
    public async Task ShouldDisposeDownloadClient_WhenJobExecutionCompletes()
    {
        // Arrange
        await SetupDatabase(39395, config =>
        {
            config.MovieDownloadTasksCount = 1;
        });

        var testDownloadTask = IDbContext.DownloadTaskMovieFile.First();
        ExpectRecovery(testDownloadTask.ToKey());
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
        testDownloadTask.DownloadStatus.ShouldBe(DownloadStatus.Queued);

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
                x.TryChangeStatusAsync(
                    testDownloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    It.IsAny<DownloadStatus>(),
                    CancellationToken.None,
                    startResult
                )
            )
            .ReturnsAsync((true, Result.Ok()))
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
                    x.TryChangeStatusAsync(
                        testDownloadTask.ToKey(),
                        DownloadStatus.Queued,
                        3L,
                        DownloadStatus.SourceUnavailable,
                        CancellationToken.None,
                        startResult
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
                x.TryChangeStatusAsync(
                    testDownloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    It.IsAny<DownloadStatus>(),
                    CancellationToken.None,
                    startResult
                )
            )
            .ReturnsAsync((true, Result.Ok()))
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
                    x.TryChangeStatusAsync(
                        testDownloadTask.ToKey(),
                        DownloadStatus.Queued,
                        3L,
                        DownloadStatus.AuthError,
                        CancellationToken.None,
                        startResult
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
                x.TryChangeStatusAsync(
                    testDownloadTask.ToKey(),
                    DownloadStatus.Queued,
                    3L,
                    It.IsAny<DownloadStatus>(),
                    CancellationToken.None,
                    startResult
                )
            )
            .ReturnsAsync((true, Result.Ok()))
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
                    x.TryChangeStatusAsync(
                        testDownloadTask.ToKey(),
                        DownloadStatus.Queued,
                        3L,
                        expectedStatus,
                        CancellationToken.None,
                        It.Is<Result>(result => ReferenceEquals(result, startResult))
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Verify(x => x.GetLifecycleRevision(key.Id), duringSelection ? Times.Once() : Times.Never());
        executor.VerifyNoOtherCalls();
        clients.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.Restarting)]
    public async Task ShouldRejectQueuedJobBeforeClientSelection_WhenFileIsNoLongerEligible(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(39401, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        (await db.SetDownloadStatus(key, status, DownloadStatus.Queued)).ShouldBe(1);
        var context = SetupJobContext(key);

        // Act
        await Sut.Execute(context, CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(status);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Paused, true)]
    [Arguments(DownloadStatus.Stopped, false)]
    [Arguments(DownloadStatus.Restarting, true)]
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
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Once());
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
    [Arguments("selection")]
    [Arguments("selectionFailure")]
    [Arguments("claim")]
    [Arguments("finish")]
    [Arguments("failure")]
    [Arguments("cancellation")]
    public async Task ShouldLeaveNewQueueEntryAlone_WhenPauseAndResumeSupersedeTheJob(string stage)
    {
        // Arrange
        await SetupDatabase(39411, config => config.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var context = SetupJobContext(key);
        var selecting = stage is "selection" or "selectionFailure";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = Result.Fail("Client preflight failed");
        var superseded = Result.Fail(new DownloadSupersededError());
        var cancelled = ResultExtensions.TaskIsCancelled("Download cancelled");
        using var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .Returns(async () =>
            {
                if (selecting)
                {
                    started.SetResult();
                    await release.Task.WaitAsync(CancellationToken);
                }
                return stage == "selectionFailure"
                    ? failure.ToResult<PlexDownloadClientType>()
                    : Result.Ok(PlexDownloadClientType.Dash);
            })
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        if (!selecting)
        {
            clients.Setup(x => x[PlexDownloadClientType.Dash]).Returns(client.Object).Verifiable(Times.Once());
            client
                .Setup(x => x.Start(key, CancellationToken))
                .Returns(async () =>
                {
                    started.SetResult();
                    await release.Task.WaitAsync(CancellationToken);
                    return stage switch
                    {
                        "failure" => failure,
                        "claim" => superseded,
                        _ => cancelled,
                    };
                })
                .Verifiable(Times.Once());
            if (stage is "finish" or "cancellation")
                client
                    .Setup(x => x.StopAsync())
                    .ReturnsAsync(stage == "finish" ? superseded : Result.Ok())
                    .Verifiable(Times.Once());
            client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        }
        if (stage == "cancellation")
            Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var sut = Mock.Create<DownloadJob>(
            new NamedParameter("plexDownloadClientFactory", clients.Object),
            new NamedParameter("downloadTaskUpdateDispatcher", dispatcher)
        );

        // Act
        var running = sut.Execute(context, CancellationToken).AsTask();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var pause = await dispatcher.TryChangeStatusAsync(
                key,
                DownloadStatus.Queued,
                0L,
                DownloadStatus.Paused,
                CancellationToken
            );
            (pause.Committed, pause.Outcome.IsSuccess).ShouldBe((true, true));
            var resume = await dispatcher.TryChangeStatusAsync(
                key,
                DownloadStatus.Paused,
                1L,
                DownloadStatus.Queued,
                CancellationToken
            );
            (resume.Committed, resume.Outcome.IsSuccess).ShouldBe((true, true));
        }
        finally
        {
            release.TrySetResult();
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
        var expected = stage switch
        {
            "failure" => failure,
            "cancellation" => cancelled,
            _ => superseded,
        };
        (job.Status, job.ErrorSummary).ShouldBe(
            (stage == "failure" ? JobStatus.Failed : JobStatus.Cancelled, expected.Errors.Single().Message)
        );
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived, saved.DataTotal).ShouldBe(
            (key, DownloadStatus.Queued, file.DataReceived, file.DataTotal)
        );
        (await after.GetDownloadStatusAsync(file.ToParentKey())).ShouldBe(DownloadStatus.Queued);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(2L);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        clients.Verify();
        clients.VerifyNoOtherCalls();
        client.Verify();
        client.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.Restarting)]
    public async Task ShouldNotStartClient_WhenControlActionWinsDuringClientResolution(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(39403, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var key = (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        var context = SetupJobContext(key);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var selection = new TaskCompletionSource<Result<PlexDownloadClientType>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .Callback(() => entered.SetResult())
            .Returns(selection.Task)
            .Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        var running = sut.Execute(context, CancellationToken).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            (await dbContext.SetDownloadStatus(key, status, DownloadStatus.Queued)).ShouldBe(1);
        }
        finally
        {
            selection.TrySetResult(Result.Ok(PlexDownloadClientType.Direct));
        }
        await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(status);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify(x => x.GetLifecycleRevision(key.Id), Times.Once());
        Mock.Mock<ICommandExecutor>().Verify();
        clients.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreserveIntegrityError_WhenDashClientRejectsManualRetryWithExistingPartial()
    {
        // Arrange
        await SetupDatabase(39410, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.IntegrityError)).ShouldBe(1);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var payload = new DownloadJobPayload(key).ToJobDataMap();
        var jobDetail = JobBuilder
            .Create<DownloadJob>()
            .WithIdentity(DownloadJob.GetJobKey(key.Id))
            .UsingJobData(payload)
            .Build();
        var contextMock = new Mock<IJobExecutionContext>();
        contextMock.SetupGet(x => x.JobDetail).Returns(jobDetail);
        contextMock.SetupGet(x => x.MergedJobDataMap).Returns(payload);
        contextMock.SetupGet(x => x.CancellationToken).Returns(CancellationToken.None);
        contextMock.SetupGet(x => x.FireInstanceId).Returns("download-job-test");
        contextMock.SetupProperty(x => x.Result);
        var failure = Result.Fail("Cannot start DASH while a partial download exists.");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Dash))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.Is<SendNotificationResult>(n => n.Result == failure), CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client.Setup(x => x.Start(key, CancellationToken)).ReturnsAsync(failure).Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Dash]).Returns(client.Object).Verifiable(Times.Once());
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        await sut.Execute(contextMock.Object, CancellationToken);

        // Assert
        contextMock.Object.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.IntegrityError);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        client.Verify();
        clients.Verify();
    }

    [Test]
    public async Task ShouldPublishNotificationAndKeepDownloadClientError_WhenDashRetryOutputFailsWithIoException()
    {
        // Arrange
        await SetupDatabase(39411, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.DownloadClientError)).ShouldBe(1);
        file = await db.DownloadTaskMovieFile.SingleAsync(x => x.Id == key.Id, CancellationToken);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsServerDownloading(key.PlexServerId))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var payload = new DownloadJobPayload(key).ToJobDataMap();
        var jobDetail = JobBuilder
            .Create<DownloadJob>()
            .WithIdentity(DownloadJob.GetJobKey(key.Id))
            .UsingJobData(payload)
            .Build();
        var contextMock = new Mock<IJobExecutionContext>();
        contextMock.SetupGet(x => x.JobDetail).Returns(jobDetail);
        contextMock.SetupGet(x => x.MergedJobDataMap).Returns(payload);
        contextMock.SetupGet(x => x.CancellationToken).Returns(CancellationToken.None);
        contextMock.SetupGet(x => x.FireInstanceId).Returns("download-job-test");
        contextMock.SetupProperty(x => x.Result);
        var failure = Result.Fail(new ExceptionalError(new IOException("DASH output file is empty")));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Dash))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.Is<SendNotificationResult>(n => n.Result == failure), CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client
            .Setup(x => x.Start(key, CancellationToken))
            .Returns(async () =>
            {
                var claim = await DownloadJob.BeginDownloadAsync(db, dispatcher, file, 0L);
                claim.IsSuccess.ShouldBeTrue();
                return await DownloadJob.EndDownloadAsync(
                    db,
                    dispatcher,
                    key,
                    DownloadStatus.Downloading,
                    claim.Value,
                    DownloadStatus.DownloadClientError,
                    failure
                );
            })
            .Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Dash]).Returns(client.Object).Verifiable(Times.Once());
        var sut = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));

        // Act
        await sut.Execute(contextMock.Object, CancellationToken);

        // Assert
        contextMock.Object.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.DownloadClientError);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(2L);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        client.Verify();
        clients.Verify();
    }

    [Test]
    public async Task ShouldReturnSuperseded_WhenEndDownloadRunsSameStatusAfterControlAction()
    {
        // Arrange
        await SetupDatabase(39412, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.StorageError)).ShouldBe(1);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var initialRevision = dispatcher.GetLifecycleRevision(key.Id);
        // Simulate a concurrent pause superseding the attempt before EndDownloadAsync runs.
        await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);

        // Act
        var result = await DownloadJob.EndDownloadAsync(
            db,
            dispatcher,
            key,
            DownloadStatus.StorageError,
            initialRevision,
            DownloadStatus.StorageError,
            Result.Fail("Disk full")
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.HasError<DownloadSupersededError>().ShouldBeTrue();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Paused);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldHandleReenteringDownloading_WhenBeginDownloadMatchesOrLosesRevision(bool superseded)
    {
        // Arrange
        await SetupDatabase(39413, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Downloading)).ShouldBe(1);
        file = await db.DownloadTaskMovieFile.SingleAsync(x => x.Id == key.Id, CancellationToken);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        if (superseded)
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.IsServerDownloading(key.PlexServerId))
                .ReturnsAsync(false)
                .Verifiable(Times.Once());
        var revision = dispatcher.GetLifecycleRevision(key.Id);
        if (superseded)
        {
            await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Paused, CancellationToken);
            await dispatcher.OnStatusChangedAsync(key, DownloadStatus.Downloading, CancellationToken);
        }

        // Act
        var result = await DownloadJob.BeginDownloadAsync(db, dispatcher, file, revision);

        // Assert
        if (superseded)
        {
            result.IsFailed.ShouldBeTrue();
            result.HasError<DownloadSupersededError>().ShouldBeTrue();
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.ShouldBe(revision);
        }
    }
}
