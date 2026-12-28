namespace Reaparr.Application.UnitTests;

public class CheckConnectionStatusByIdCommandUnitTests : BaseCommandUnitTest<CheckConnectionStatusByIdCommand>
{
    [Test]
    [Arguments(PlexServerDeletionState.Pending)]
    [Arguments(PlexServerDeletionState.Deleting)]
    [Arguments(PlexServerDeletionState.Failed)]
    public async Task ShouldSkipProbeAndProgress_WhenServerHasLeftTheActiveCatalog(PlexServerDeletionState state)
    {
        await SetupDatabase(57239, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var status = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        status.PlexServerConnectionId.ShouldBe(connection.Id);
        (
            await db.PlexServers.ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletionState, state), CancellationToken)
        ).ShouldBe(1);

        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(connection.Id)
        );

        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
        result
            .Errors.Single()
            .Message.ShouldBe($"The entity of type PlexServerConnection with id {connection.Id} could not be found");
        result.ValueOrDefault.ShouldBeNull();
        var saved = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        (
            saved.Id,
            saved.PlexServerConnectionId,
            saved.IsSuccessful,
            saved.StatusCode,
            saved.StatusMessage,
            saved.LastChecked
        ).ShouldBe(
            (status.Id, connection.Id, status.IsSuccessful, status.StatusCode, status.StatusMessage, status.LastChecked)
        );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IProgressHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreserveProbeFailureWithoutChangingExistingStatus_WhenProbeReturnsNotFound()
    {
        await SetupDatabase(57236, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var before = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        var missing = ResultExtensions
            .EntityNotFound(nameof(PlexServerConnection), connection.Id)
            .ToResult<PlexServerStatus>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GetServerStatusCommand>(command =>
                        command.PlexServerConnectionId == connection.Id && command.Timeout == 7
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(missing)
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(connection.Id, 7)
        );

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(missing.Errors.Single());
        result.ValueOrDefault.ShouldBeNull();
        using var verify = IDbContext;
        var saved = await verify.PlexServerStatuses.SingleAsync(CancellationToken);
        (
            saved.Id,
            saved.PlexServerId,
            saved.PlexServerConnectionId,
            saved.IsSuccessful,
            saved.StatusCode,
            saved.StatusMessage,
            saved.LastChecked
        ).ShouldBe(
            (
                before.Id,
                connection.PlexServerId,
                connection.Id,
                before.IsSuccessful,
                before.StatusCode,
                before.StatusMessage,
                before.LastChecked
            )
        );
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IProgressHubService>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnProbeWithoutChangingExistingStatus_WhenConnectionAlreadyHasStatus()
    {
        // Arrange
        await SetupDatabase(57231, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerConnection = await dbContext.PlexServerConnections.SingleAsync(CancellationToken);
        var existingStatus = await dbContext.PlexServerStatuses.SingleAsync(CancellationToken);

        Mock.SetupCommand(It.IsAny<GetServerStatusCommand>)
            .ReturnsAsync(
                Result.Ok(
                    new PlexServerStatus
                    {
                        IsSuccessful = false,
                        StatusCode = 503,
                        StatusMessage = "The Plex server could not be reached.",
                        LastChecked = existingStatus.LastChecked.AddMinutes(1),
                        PlexServerId = plexServerConnection.PlexServerId,
                        PlexServerConnectionId = plexServerConnection.Id,
                    }
                )
            )
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(plexServerConnection.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.StatusCode.ShouldBe(503);
        result.Value.IsSuccessful.ShouldBeFalse();
        var persisted = await IDbContext.PlexServerStatuses.SingleAsync(CancellationToken);
        persisted.Id.ShouldBe(existingStatus.Id);
        persisted.IsSuccessful.ShouldBe(existingStatus.IsSuccessful);
        persisted.StatusCode.ShouldBe(existingStatus.StatusCode);
        persisted.StatusMessage.ShouldBe(existingStatus.StatusMessage);
        persisted.LastChecked.ShouldBe(existingStatus.LastChecked);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ConnectionCheckFinished(It.IsAny<int>(), It.IsAny<Result<PlexServerStatus>>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnProbeWithoutInsertingStatus_WhenConnectionDoesNotHaveStatus()
    {
        // Arrange
        await SetupDatabase(57232, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerConnection = await dbContext.PlexServerConnections.SingleAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);

        Mock.SetupCommand(It.IsAny<GetServerStatusCommand>)
            .ReturnsAsync(
                Result.Ok(
                    new PlexServerStatus
                    {
                        IsSuccessful = true,
                        StatusCode = 200,
                        StatusMessage = "The Plex server is online!",
                        LastChecked = DateTime.UtcNow,
                        PlexServerId = plexServerConnection.PlexServerId,
                        PlexServerConnectionId = plexServerConnection.Id,
                    }
                )
            )
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(plexServerConnection.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.IsSuccessful.ShouldBeTrue();
        result.Value.StatusCode.ShouldBe(200);
        result.Value.PlexServerId.ShouldBe(plexServerConnection.PlexServerId);
        result.Value.PlexServerConnectionId.ShouldBe(plexServerConnection.Id);
        (await IDbContext.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ConnectionCheckFinished(It.IsAny<int>(), It.IsAny<Result<PlexServerStatus>>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSendProgressInCallbackOrderAndAwaitFinalSend_WhenProbeCompletes()
    {
        // Arrange
        await SetupDatabase(57233, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var plexServerConnection = await IDbContext.PlexServerConnections.SingleAsync(CancellationToken);
        var firstSendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sentProgress = new List<ServerConnectionCheckStatusProgress>();
        var terminalSendCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressHub = Mock.Mock<IProgressHubService>();
        progressHub
            .Setup(x => x.SendServerConnectionCheckStatusProgressAsync(It.IsAny<ServerConnectionCheckStatusProgress>()))
            .Returns<ServerConnectionCheckStatusProgress>(async progress =>
            {
                sentProgress.Add(progress);
                if (progress.Completed)
                    terminalSendCompleted.SetResult();
                else
                {
                    firstSendStarted.SetResult();
                    await releaseFirstSend.Task;
                }
            })
            .Verifiable(Times.Exactly(2));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetServerStatusCommand>(command => command.PlexServerConnectionId == plexServerConnection.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                (GetServerStatusCommand command, CancellationToken _) =>
                {
                    command.ProgressAction!(
                        new HttpRequestRetryProgress
                        {
                            RetryAttemptIndex = 0,
                            RetryAttemptCount = 1,
                            TimeToNextRetry = 1,
                            StatusCode = 503,
                            ConnectionSuccessful = false,
                            Completed = false,
                            Message = "retry",
                            ErrorMessage = "failed",
                            RequestUri = "http://localhost",
                        }
                    );
                    command.ProgressAction!(
                        new HttpRequestRetryProgress
                        {
                            RetryAttemptIndex = 1,
                            RetryAttemptCount = 1,
                            TimeToNextRetry = 0,
                            StatusCode = 200,
                            ConnectionSuccessful = true,
                            Completed = true,
                            Message = "complete",
                            ErrorMessage = "",
                            RequestUri = "http://localhost",
                        }
                    );
                    return Result.Ok(
                        new PlexServerStatus
                        {
                            IsSuccessful = true,
                            StatusCode = 200,
                            StatusMessage = "online",
                            LastChecked = DateTime.UtcNow,
                            PlexServerId = plexServerConnection.PlexServerId,
                            PlexServerConnectionId = plexServerConnection.Id,
                        }
                    );
                }
            )
            .Verifiable(Times.Once);

        // Act
        var executeTask = TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(plexServerConnection.Id)
        );
        await firstSendStarted.Task;

        // Assert
        terminalSendCompleted.Task.IsCompleted.ShouldBeFalse();
        executeTask.IsCompleted.ShouldBeFalse();
        releaseFirstSend.SetResult();
        var result = await executeTask;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        sentProgress.Select(x => x.Completed).ShouldBe([false, true]);
        terminalSendCompleted.Task.IsCompleted.ShouldBeTrue();
        progressHub.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldContinueTerminalProgressAndPreserveProbeResult_WhenProgressSendFails()
    {
        // Arrange
        await SetupDatabase(57234, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var plexServerConnection = await IDbContext.PlexServerConnections.SingleAsync(CancellationToken);
        var firstSendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminalSendCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressHub = Mock.Mock<IProgressHubService>();
        progressHub
            .Setup(x =>
                x.SendServerConnectionCheckStatusProgressAsync(
                    It.Is<ServerConnectionCheckStatusProgress>(p => !p.Completed)
                )
            )
            .Returns(() =>
            {
                firstSendStarted.SetResult();
                return Task.FromException(new InvalidOperationException("first send failed"));
            })
            .Verifiable(Times.Once);
        progressHub
            .Setup(x =>
                x.SendServerConnectionCheckStatusProgressAsync(
                    It.Is<ServerConnectionCheckStatusProgress>(p => p.Completed)
                )
            )
            .Returns(() =>
            {
                terminalSendCompleted.SetResult();
                return Task.CompletedTask;
            })
            .Verifiable(Times.Once);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetServerStatusCommand>(command => command.PlexServerConnectionId == plexServerConnection.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                (GetServerStatusCommand command, CancellationToken _) =>
                {
                    command.ProgressAction!(
                        new HttpRequestRetryProgress
                        {
                            RetryAttemptIndex = 0,
                            RetryAttemptCount = 1,
                            TimeToNextRetry = 1,
                            StatusCode = 503,
                            ConnectionSuccessful = false,
                            Completed = false,
                            Message = "retry",
                            ErrorMessage = "failed",
                            RequestUri = "http://localhost",
                        }
                    );
                    command.ProgressAction!(
                        new HttpRequestRetryProgress
                        {
                            RetryAttemptIndex = 1,
                            RetryAttemptCount = 1,
                            TimeToNextRetry = 0,
                            StatusCode = 200,
                            ConnectionSuccessful = true,
                            Completed = true,
                            Message = "complete",
                            ErrorMessage = "",
                            RequestUri = "http://localhost",
                        }
                    );
                    return Result.Ok(
                        new PlexServerStatus
                        {
                            IsSuccessful = true,
                            StatusCode = 200,
                            StatusMessage = "online",
                            LastChecked = DateTime.UtcNow,
                            PlexServerId = plexServerConnection.PlexServerId,
                            PlexServerConnectionId = plexServerConnection.Id,
                        }
                    );
                }
            )
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(plexServerConnection.Id)
        );
        // Assert
        firstSendStarted.Task.IsCompleted.ShouldBeTrue();

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.StatusCode.ShouldBe(200);
        result.Value.IsSuccessful.ShouldBeTrue();
        terminalSendCompleted.Task.IsCompleted.ShouldBeTrue();
        progressHub.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnCancelled_WhenProgressSendIsStillPending()
    {
        // Arrange
        await SetupDatabase(57235, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var plexServerConnection = await IDbContext.PlexServerConnections.SingleAsync(CancellationToken);
        using var cancellationSource = new CancellationTokenSource();
        var cancellationToken = cancellationSource.Token;
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sendCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressHub = Mock.Mock<IProgressHubService>();
        progressHub
            .Setup(x =>
                x.SendServerConnectionCheckStatusProgressAsync(
                    It.Is<ServerConnectionCheckStatusProgress>(p => !p.Completed)
                )
            )
            .Returns(async () =>
            {
                sendStarted.SetResult();
                await releaseSend.Task;
                sendCompleted.SetResult();
            })
            .Verifiable(Times.Once);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetServerStatusCommand>(command => command.PlexServerConnectionId == plexServerConnection.Id),
                    It.Is<CancellationToken>(token => token == cancellationToken)
                )
            )
            .ReturnsAsync(
                (GetServerStatusCommand command, CancellationToken _) =>
                {
                    command.ProgressAction!(
                        new HttpRequestRetryProgress
                        {
                            RetryAttemptIndex = 0,
                            RetryAttemptCount = 1,
                            TimeToNextRetry = 0,
                            StatusCode = 200,
                            ConnectionSuccessful = true,
                            Completed = false,
                            Message = "checking",
                            ErrorMessage = "",
                            RequestUri = "http://localhost",
                        }
                    );
                    return Result.Ok(
                        new PlexServerStatus
                        {
                            IsSuccessful = true,
                            StatusCode = 200,
                            StatusMessage = "online",
                            LastChecked = DateTime.UtcNow,
                            PlexServerId = plexServerConnection.PlexServerId,
                            PlexServerConnectionId = plexServerConnection.Id,
                        }
                    );
                }
            )
            .Verifiable(Times.Once);

        // Act
        var executeTask = Mock.Create<CheckConnectionStatusByIdCommandHandler>()
            .ExecuteAsync(new CheckConnectionStatusByIdCommand(plexServerConnection.Id), cancellationToken);
        await sendStarted.Task;
        await cancellationSource.CancelAsync();
        var result = await executeTask;

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        sendCompleted.Task.IsCompleted.ShouldBeFalse();
        progressHub.Verify();
        Mock.Mock<ICommandExecutor>().Verify();

        releaseSend.SetResult();
        await sendCompleted.Task;
    }
}
