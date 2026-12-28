using System.Collections.Concurrent;
using System.Diagnostics;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class InspectPlexServerJobUnitTests : BaseUnitTest<InspectPlexServerJob>
{
    private static IJobExecutionContext SetupJobContext(
        List<int> plexServerIds,
        CancellationToken cancellationToken = default
    ) => SetupJobContext(new InspectPlexServerJobPayload(plexServerIds), cancellationToken);

    private static IJobExecutionContext SetupJobContext(
        InspectPlexServerJobPayload payload,
        CancellationToken cancellationToken = default
    )
    {
        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.JobDataMap).Returns(payload.ToJobDataMap());
        jobDetail.SetupGet(x => x.Key).Returns(InspectPlexServerJob.GetJobKey(0));

        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);
        context.SetupGet(x => x.MergedJobDataMap).Returns(payload.ToJobDataMap());
        context.SetupGet(x => x.CancellationToken).Returns(cancellationToken);
        context.SetupGet(x => x.FireInstanceId).Returns("server-inspection-test");
        context.SetupProperty(x => x.Result);
        return context.Object;
    }

    private void SetupBeginJob()
    {
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.BeginJob(
                    TelemetryActivity.ServerInspection,
                    It.IsAny<(ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId)>()
                )
            )
            .Returns((IDisposable?)null)
            .Verifiable(Times.Once());
    }

    [Test]
    public async Task ShouldFinishAfterRefreshingAccessWithoutQueueing_WhenAllLibrariesAreDisabled()
    {
        // Arrange
        await SetupDatabase(90006, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });
        using var db = IDbContext;
        var id = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        (
            await db
                .PlexLibraries.Where(x => x.PlexServerId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBeGreaterThan(0);
        var context = SetupJobContext(new List<int> { id });
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(cmd => cmd.PlexServerId == id),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<RefreshLibraryAccessCommand>(cmd => cmd.PlexServerId == id), CancellationToken.None)
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary })
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        SetupBeginJob();

        // Act
        await Sut.Execute(context);

        // Assert
        context.Result.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldInspectServersInParallel_WhenMultipleServersAreQueued()
    {
        // Arrange
        await SetupDatabase(90001, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerIds = await dbContext
            .PlexServers.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        var startedServerIds = new ConcurrentDictionary<int, byte>();
        var bothConnectionChecksStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConnectionChecks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = SetupJobContext(plexServerIds);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command => command.Timeout == 5),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns<CheckAllConnectionsStatusByPlexServerCommand, CancellationToken>(
                async (command, cancellationToken) =>
                {
                    startedServerIds.TryAdd(command.PlexServerId, 0);
                    if (startedServerIds.Count == plexServerIds.Count)
                        bothConnectionChecksStarted.SetResult();

                    await releaseConnectionChecks.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                    return Result.Ok(new List<PlexServerStatus>());
                }
            )
            .Verifiable(Times.Exactly(plexServerIds.Count));

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { OfflineServers = [], Reports = [] }))
            .Verifiable(Times.Exactly(plexServerIds.Count));

        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary })
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(plexServerIds.Count));

        SetupBeginJob();
        // Act
        var executeTask = Sut.Execute(context);
        await bothConnectionChecksStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        executeTask.IsCompleted.ShouldBeFalse();
        releaseConnectionChecks.SetResult();
        await executeTask;

        // Assert
        startedServerIds.Keys.OrderBy(x => x).ShouldBe(plexServerIds);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command => command.Timeout == 5),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Exactly(plexServerIds.Count)
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()),
                Times.Exactly(plexServerIds.Count)
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());

        Mock.Mock<INotificationHubService>()
            .Verify(
                x =>
                    x.SendRefreshNotificationAsync(
                        It.Is<List<RefreshDataType>>(types =>
                            types.SequenceEqual(new[] { RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary })
                        )
                    ),
                Times.Exactly(plexServerIds.Count)
            );
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldContinueInspectingRemainingServers_WhenOneServerConnectionCheckFails()
    {
        // Arrange
        await SetupDatabase(90002, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerIds = await dbContext
            .PlexServers.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        var failedServerId = plexServerIds.First();
        var successfulServerId = plexServerIds.Last();
        var context = SetupJobContext(plexServerIds);
        var accountId = await dbContext.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var server = await dbContext
            .PlexServers.AsTracking()
            .SingleAsync(x => x.Id == failedServerId, CancellationToken);
        server.IsEnabled = false;
        await dbContext.SaveChangesAsync(CancellationToken);
        var failure = ResultExtensions.ServerIsDisabled(
            server.Name,
            failedServerId,
            nameof(CheckAllConnectionsStatusByPlexServerCommand)
        );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(new CheckAllConnectionsStatusByPlexServerCommand(failedServerId, 5), CancellationToken.None)
            )
            .ReturnsAsync(failure.ToResult<List<PlexServerStatus>>())
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(new CheckAllConnectionsStatusByPlexServerCommand(successfulServerId, 5), CancellationToken.None)
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new RefreshLibraryAccessCommand(accountId, successfulServerId), CancellationToken.None))
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { OfflineServers = [], Reports = [] }))
            .Verifiable(Times.Once());
        RefreshDataType[] refresh = [RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary];
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(It.Is<List<RefreshDataType>>(types => types.SequenceEqual(refresh)))
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        ResultBase? failedInspection = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ServerInspectionFinished(failedServerId, It.IsAny<ResultBase>()))
            .Callback<int, ResultBase>((_, result) => failedInspection = result)
            .Verifiable(Times.Once());

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        var terminal = context.Result.ShouldBeOfType<BackgroundJobResult>();
        terminal.Status.ShouldBe(JobStatus.Failed);
        terminal.ErrorSummary.ShouldBe(failure.Errors.Single().Message);
        failedInspection.ShouldNotBeNull().Errors.ShouldBe(failure.Errors);
        failedInspection
            .Errors.Single()
            .Metadata[ResultExtensions.StatusCodeName]
            .ShouldBe(StatusCodes.Status409Conflict);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldContainUnexpectedConnectionCheckExceptionAndMarkJobFailed()
    {
        // Arrange
        const int plexServerId = 90003;
        var context = SetupJobContext(new List<int> { plexServerId });
        var exception = new InvalidOperationException("connection check failed");
        var capturedResult = (ResultBase?)null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId && command.Timeout == 5
                    ),
                    CancellationToken.None
                )
            )
            .ThrowsAsync(exception)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CaptureErrors(
                    It.Is<ResultBase>(result =>
                        result.IsFailed
                        && result.Errors.Count == 1
                        && result.HasError<ExceptionalError>(error => ReferenceEquals(error.Exception, exception))
                    ),
                    TelemetryActivity.ServerInspection
                )
            )
            .Callback<ResultBase, TelemetryActivity>((result, _) => capturedResult = result)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Setup(x => x.ServerInspectionStarted(plexServerId)).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ServerInspectionFinished(
                    plexServerId,
                    It.Is<ResultBase>(result =>
                        result.IsFailed
                        && result.Errors.Count == 1
                        && result
                            .Errors.OfType<ExceptionalError>()
                            .Any(error => ReferenceEquals(error.Exception, exception))
                    )
                )
            )
            .Verifiable(Times.Once());

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        var terminalResult = context.Result.ShouldBeOfType<BackgroundJobResult>();
        terminalResult.Status.ShouldBe(JobStatus.Failed);
        terminalResult.ErrorSummary.ShouldBe(exception.Message);
        capturedResult.ShouldNotBeNull().IsCancelled.ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldCancel_WhenConnectionCheckObservesCallerCancellation()
    {
        // Arrange
        const int plexServerId = 90004;
        var cancellationSource = new CancellationTokenSource();
        var cancellationToken = cancellationSource.Token;
        await cancellationSource.CancelAsync();
        var context = SetupJobContext(new List<int> { plexServerId }, cancellationToken);
        var cancellation = new OperationCanceledException(cancellationToken);
        var capturedResult = (ResultBase?)null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId && command.Timeout == 5
                    ),
                    cancellationToken
                )
            )
            .ThrowsAsync(cancellation)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Setup(x => x.ServerInspectionStarted(plexServerId)).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ServerInspectionFinished(
                    plexServerId,
                    It.Is<ResultBase>(result =>
                        result.Errors.Count == 1
                        && result
                            .Errors.OfType<ExceptionalError>()
                            .Any(error => ReferenceEquals(error.Exception, cancellation))
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CaptureErrors(
                    It.Is<ResultBase>(result =>
                        result.Errors.Count == 1
                        && result.HasError<ExceptionalError>(error => ReferenceEquals(error.Exception, cancellation))
                    ),
                    TelemetryActivity.ServerInspection
                )
            )
            .Callback<ResultBase, TelemetryActivity>((result, _) => capturedResult = result)
            .Verifiable(Times.Once());

        SetupBeginJob();
        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        capturedResult.ShouldNotBeNull().IsCancelled.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureException(It.IsAny<Exception>(), It.IsAny<TelemetryActivity>()), Times.Never());
        cancellationSource.Dispose();
    }

    [Test]
    public async Task ShouldFinishInspectionAndCaptureOriginalError_WhenNotificationFails()
    {
        // Arrange
        await SetupDatabase(90005, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var plexServerId = await dbContext.PlexServers.Select(server => server.Id).SingleAsync(CancellationToken);
        var plexAccountId = await dbContext.PlexAccounts.Select(account => account.Id).SingleAsync(CancellationToken);
        var context = SetupJobContext(new List<int> { plexServerId });
        var exception = new IOException("Inspection notification failed");
        var capturedResult = (ResultBase?)null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId && command.Timeout == 5
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(command =>
                        command.PlexServerId == plexServerId && command.PlexAccountId == plexAccountId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary })
                    )
                )
            )
            .ThrowsAsync(exception)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Setup(x => x.ServerInspectionStarted(plexServerId)).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ServerInspectionFinished(
                    plexServerId,
                    It.Is<ResultBase>(result =>
                        result.IsFailed
                        && result.Errors.Count == 1
                        && result
                            .Errors.OfType<ExceptionalError>()
                            .Any(error => ReferenceEquals(error.Exception, exception))
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CaptureErrors(
                    It.Is<ResultBase>(result =>
                        result.IsFailed
                        && result.Errors.Count == 1
                        && result.HasError<ExceptionalError>(error => ReferenceEquals(error.Exception, exception))
                    ),
                    TelemetryActivity.ServerInspection
                )
            )
            .Callback<ResultBase, TelemetryActivity>((result, _) => capturedResult = result)
            .Verifiable(Times.Once());

        SetupBeginJob();
        // Act
        await Sut.Execute(context);

        // Assert
        var terminalResult = context.Result.ShouldBeOfType<BackgroundJobResult>();
        terminalResult.Status.ShouldBe(JobStatus.Failed);
        terminalResult.ErrorSummary.ShouldBe(exception.Message);
        capturedResult.ShouldNotBeNull().IsCancelled.ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldRefreshEveryEnabledTokenBearingAccount_WhenProbeSucceeds()
    {
        // Arrange
        await SetupDatabase(90007, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
        });
        var dbContext = IDbContext;
        var plexServerId = await dbContext.PlexServers.Select(server => server.Id).SingleAsync(CancellationToken);
        var accountIds = await dbContext
            .PlexAccounts.OrderBy(account => account.Id)
            .Select(account => account.Id)
            .ToListAsync(CancellationToken);
        accountIds.Count.ShouldBe(2);
        var context = SetupJobContext([plexServerId]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(command =>
                        command.PlexServerId == plexServerId && accountIds.Contains(command.PlexAccountId)
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(Times.Exactly(accountIds.Count));
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary })
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        SetupBeginJob();

        // Act
        await Sut.Execute(context);

        // Assert
        context.Result.ShouldBeNull();
        foreach (var accountId in accountIds)
            Mock.Mock<ICommandExecutor>()
                .Verify(
                    x =>
                        x.Send(
                            It.Is<RefreshLibraryAccessCommand>(command =>
                                command.PlexAccountId == accountId && command.PlexServerId == plexServerId
                            ),
                            CancellationToken.None
                        ),
                    Times.Once()
                );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldContinueReconcilingOtherAccounts_WhenOneAccountRefreshFails()
    {
        // Arrange
        await SetupDatabase(90008, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
        });
        var dbContext = IDbContext;
        var plexServerId = await dbContext.PlexServers.Select(server => server.Id).SingleAsync(CancellationToken);
        var accountIds = await dbContext
            .PlexAccounts.OrderBy(account => account.Id)
            .Select(account => account.Id)
            .ToListAsync(CancellationToken);
        var context = SetupJobContext([plexServerId]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(command =>
                        command.PlexAccountId == accountIds[0] && command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Fail<PlexLibraryAccessRefreshResponse>("refresh failed"))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(command =>
                        command.PlexAccountId == accountIds[1] && command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        SetupBeginJob();

        // Act
        await Sut.Execute(context);

        // Assert
        var terminalResult = context.Result.ShouldBeOfType<BackgroundJobResult>();
        terminalResult.Status.ShouldBe(JobStatus.Failed);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldStopReconcilingAndSkipNotification_WhenAccountRefreshIsCancelled(bool earlierFailure)
    {
        // Arrange
        await SetupDatabase(90009, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = earlierFailure ? 3 : 2;
        });
        var dbContext = IDbContext;
        var plexServerId = await dbContext.PlexServers.Select(server => server.Id).SingleAsync(CancellationToken);
        var accountIds = await dbContext
            .PlexAccounts.OrderBy(account => account.Id)
            .Select(account => account.Id)
            .ToListAsync(CancellationToken);
        var context = SetupJobContext([plexServerId]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        var failure = new Error("First account failed");
        var cancelled = ResultExtensions.TaskIsCancelled(nameof(RefreshLibraryAccessCommand));
        var executor = Mock.Mock<ICommandExecutor>();
        if (earlierFailure)
            executor
                .Setup(x =>
                    x.Send(new RefreshLibraryAccessCommand(accountIds[0], plexServerId), CancellationToken.None)
                )
                .ReturnsAsync(Result.Fail<PlexLibraryAccessRefreshResponse>(failure))
                .Verifiable(Times.Once());
        var cancelledId = accountIds[earlierFailure ? 1 : 0];
        executor
            .Setup(x => x.Send(new RefreshLibraryAccessCommand(cancelledId, plexServerId), CancellationToken.None))
            .ReturnsAsync(cancelled.ToResult<PlexLibraryAccessRefreshResponse>())
            .Verifiable(Times.Once());
        ResultBase? captured = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.ServerInspection))
            .Callback<ResultBase, TelemetryActivity>((result, _) => captured = result)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());
        SetupBeginJob();

        // Act
        await Sut.Execute(context);

        // Assert
        var terminal = context.Result.ShouldBeOfType<BackgroundJobResult>();
        terminal.Status.ShouldBe(JobStatus.Cancelled);
        terminal.ErrorSummary.ShouldBe(cancelled.Errors.Single().Message);
        captured.ShouldNotBeNull().IsCancelled.ShouldBeTrue();
        IError[] expected = earlierFailure ? [failure, cancelled.Errors.Single()] : [cancelled.Errors.Single()];
        captured.Errors.ShouldBe(expected);
        Mock.Mock<ITelemetry>().Verify(x => x.ServerInspectionFinished(plexServerId, captured), Times.Once());
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldNotifyAfterProbeWithoutRefreshingAccounts_WhenNoAccountsHaveAccess()
    {
        // Arrange
        await SetupDatabase(90011, config => config.PlexServerCount = 1);
        var dbContext = IDbContext;
        var plexServerId = await dbContext.PlexServers.Select(server => server.Id).SingleAsync(CancellationToken);
        var context = SetupJobContext([plexServerId]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        SetupBeginJob();

        // Act
        await Sut.Execute(context);

        // Assert
        context.Result.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldNotifyAfterProbeWithoutRefreshingAccounts_WhenNoEnabledTokenBearingAccountsHaveAccess()
    {
        // Arrange
        await SetupDatabase(90010, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var dbContext = IDbContext;
        var plexServerId = await dbContext.PlexServers.Select(server => server.Id).SingleAsync(CancellationToken);
        (
            await dbContext.PlexAccountServers.ExecuteUpdateAsync(
                update => update.SetProperty(link => link.AuthToken, string.Empty),
                CancellationToken
            )
        ).ShouldBe(1);
        var context = SetupJobContext([plexServerId]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                        command.PlexServerId == plexServerId
                    ),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexServerStatus>()))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary })
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        SetupBeginJob();

        // Act
        await Sut.Execute(context);

        // Assert
        context.Result.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }
}
