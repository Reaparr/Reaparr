using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class CheckConnectionStatusByIdEndpointUnitTests
    : BaseEndpointUnitTest<CheckConnectionStatusByIdEndpoint, CheckConnectionStatusByIdRequest, PlexServerStatusDTO>
{
    private void RegisterPublisher(IServiceCollection services) =>
        services.AddSingleton(Mock.Mock<IEventPublisher>().Object);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPersistStatusAndEmitTelemetryOnce_WhenManualCheckSucceeds(bool hasExistingStatus)
    {
        // Arrange
        await SetupDatabase(57233, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var connectionId = connection.Id;
        var original = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        await db.PlexServerStatuses.ExecuteUpdateAsync(
            x =>
                x.SetProperty(y => y.IsSuccessful, false)
                    .SetProperty(y => y.LastChecked, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            CancellationToken
        );
        var handler = Mock.Create<ServerOnlineStatusChangedHandler>();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    new ServerOnlineStatusChangedNotification(connection.PlexServerId, true),
                    Mode.WaitForAll,
                    CancellationToken.None
                )
            )
            .Returns(async () =>
            {
                using var observer = IDbContext;
                (await observer.IsServerOnline(connection.PlexServerId)).ShouldBeTrue();
                await handler.HandleAsync(
                    new ServerOnlineStatusChangedNotification(connection.PlexServerId, true),
                    CancellationToken.None
                );
            })
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new ResetFailedLibrarySyncJobsCommand(connection.PlexServerId), CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackPlexConnectivityServerOnlineAsync(connection.PlexServerId))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .Setup(x =>
                x.CheckDownloadQueue(
                    It.Is<List<int>>(ids => ids.SequenceEqual(new[] { connection.PlexServerId })),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        if (!hasExistingStatus)
            await db.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);
        var status = new PlexServerStatus
        {
            IsSuccessful = true,
            StatusCode = 200,
            StatusMessage = "OK",
            LastChecked = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            PlexServerId = connection.PlexServerId,
            PlexServerConnectionId = connectionId,
        };
        var result = Result.Ok(status);

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>).ReturnsAsync(result).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ConnectionCheckFinished(
                    connectionId,
                    It.Is<Result<PlexServerStatus>>(value =>
                        value.IsSuccess
                        && value.Errors.Count == 0
                        && value.Value.IsSuccessful
                        && value.Value.PlexServerConnectionId == connectionId
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new CheckConnectionStatusByIdRequest(connectionId),
            RegisterPublisher
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<PlexServerStatusDTO>>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        response.Value.ShouldNotBeNull();
        var persisted = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        persisted.PlexServerConnectionId.ShouldBe(connectionId);
        persisted.IsSuccessful.ShouldBeTrue();
        persisted.StatusCode.ShouldBe(200);
        persisted.StatusMessage.ShouldBe("OK");
        persisted.LastChecked.ShouldBe(status.LastChecked);
        if (hasExistingStatus)
            persisted.Id.ShouldBe(original.Id);
        response.Value.PlexServerConnectionId.ShouldBe(connectionId);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckConnectionStatusByIdCommand>(command =>
                            command.PlexServerConnectionId == connectionId
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task ShouldPublishOfflineOnlyForLastEnabledConnection_WhenManualCheckFailsHealth(
        bool siblingOnline,
        bool disabled
    )
    {
        await SetupDatabase(57235, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.OrderBy(x => x.Id).FirstAsync(CancellationToken);
        await db.PlexServerStatuses.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.IsSuccessful, y => y.PlexServerConnectionId == target.Id || siblingOnline),
            CancellationToken
        );
        var status = FakeData.GetPlexServerStatus(new Seed(57235), false, target.PlexServerId, target.Id).Generate();
        status.LastChecked = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(async () =>
            {
                if (disabled)
                    await db.PlexServers.ExecuteUpdateAsync(
                        x => x.SetProperty(y => y.IsEnabled, false),
                        CancellationToken
                    );
                return Result.Ok(status);
            });
        Mock.Mock<ITelemetry>().Setup(x => x.ConnectionCheckFinished(target.Id, It.IsAny<Result<PlexServerStatus>>()));
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    new ServerOnlineStatusChangedNotification(target.PlexServerId, false),
                    Mode.WaitForAll,
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(siblingOnline || disabled ? Times.Never() : Times.Once());

        var response = await TestEndpointHandleAsync(
            new CheckConnectionStatusByIdRequest(target.Id),
            RegisterPublisher
        );

        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        (await db.IsServerOnline(target.PlexServerId)).ShouldBe(siblingOnline);
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldDeliverRecoveryBeforeOffline_WhenBatchFinishesDuringManualPublication()
    {
        await SetupDatabase(57236, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.SingleAsync(CancellationToken);
        await db.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);
        var online = FakeData.GetPlexServerStatus(new Seed(57236), true, target.PlexServerId, target.Id).Generate();
        var offline = FakeData.GetPlexServerStatus(new Seed(57237), false, target.PlexServerId, target.Id).Generate();
        offline.LastChecked = online.LastChecked.AddMinutes(1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<ICommandExecutor>()
            .SetupSequence(x => x.Send(new CheckConnectionStatusByIdCommand(target.Id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(online))
            .Returns(() =>
            {
                probed.SetResult();
                return Task.FromResult(Result.Ok(offline));
            });
        Mock.Mock<ITelemetry>().Setup(x => x.ConnectionCheckFinished(target.Id, It.IsAny<Result<PlexServerStatus>>()));
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        var delivered = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.IsAny<ServerOnlineStatusChangedNotification>(),
                    Mode.WaitForAll,
                    CancellationToken.None
                )
            )
            .Returns(
                async (IEvent message, Mode _, CancellationToken _) =>
                {
                    var change = (ServerOnlineStatusChangedNotification)message;
                    if (change.IsOnline)
                    {
                        entered.SetResult();
                        await release.Task.WaitAsync(CancellationToken);
                    }
                    delivered.Enqueue(change.IsOnline);
                }
            );
        var batch = Mock.Create<CheckAllConnectionsStatusByPlexServerHandler>();
        var manual = TestEndpointHandleAsync(new CheckConnectionStatusByIdRequest(target.Id), RegisterPublisher);
        await entered.Task.WaitAsync(CancellationToken);
        var check = batch.ExecuteAsync(
            new CheckAllConnectionsStatusByPlexServerCommand(target.PlexServerId),
            CancellationToken
        );
        try
        {
            await probed.Task.WaitAsync(CancellationToken);
            (await db.IsServerOnline(target.PlexServerId)).ShouldBeTrue();
            delivered.ShouldBeEmpty();
        }
        finally
        {
            release.TrySetResult();
        }
        (await manual).StatusCode.ShouldBe(StatusCodes.Status200OK);
        (await check).Errors.Single().ShouldBeOfType<PlexServerOfflineError>();
        delivered.ToArray().ShouldBe([true, false]);
        (await db.IsServerOnline(target.PlexServerId)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldRecordCancellationWithoutSaving_WhenWaitingForPreviousPublication()
    {
        await SetupDatabase(57237, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.SingleAsync(CancellationToken);
        await db.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);
        var status = FakeData.GetPlexServerStatus(new Seed(57238), true, target.PlexServerId, target.Id).Generate();
        using var request = new CancellationTokenSource();
        var token = request.Token;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(target.Id), token))
            .ReturnsAsync(Result.Ok(status));
        Result<PlexServerStatus>? outcome = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ConnectionCheckFinished(target.Id, It.IsAny<Result<PlexServerStatus>>()))
            .Callback<int, Result<PlexServerStatus>>((_, result) => outcome = result)
            .Verifiable(Times.Once());
        var endpoint = SetupEndpointUnitTest<CheckConnectionStatusByIdEndpoint>(RegisterPublisher);
        endpoint.HttpContext.Response.Body = new MemoryStream();
        var gate = ServerOnlineStatusChangedNotification.GetObservationGate(target.PlexServerId);
        await gate.WaitAsync(CancellationToken);
        try
        {
            var pending = endpoint.HandleAsync(new CheckConnectionStatusByIdRequest(target.Id), request.Token);
            pending.IsCompleted.ShouldBeFalse();
            await request.CancelAsync();
            var response = await Result.Try(() => pending);
            (response.IsSuccess || response.IsCancelled).ShouldBeTrue();
            gate.CurrentCount.ShouldBe(0);
        }
        finally
        {
            gate.Release();
        }
        outcome.ShouldNotBeNull();
        outcome.IsCancelled.ShouldBeTrue();
        outcome.ValueOrDefault.ShouldBeNull();
        (await db.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldEmitConnectionTelemetryOnce_WhenManualCheckFails()
    {
        // Arrange
        const int connectionId = 42;
        var result = Result
            .Fail<PlexServerStatus>("probe failed")
            .AddStatusCode(System.Net.HttpStatusCode.ServiceUnavailable, "probe failed");

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>).ReturnsAsync(result).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ConnectionCheckFinished(
                    connectionId,
                    It.Is<Result<PlexServerStatus>>(value => value.IsFailed && value.ValueOrDefault == null)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new CheckConnectionStatusByIdRequest(connectionId),
            RegisterPublisher
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        var response = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Count.ShouldBe(2);
        response.Errors.Select(error => error.Message).ShouldBe(["probe failed", "probe failed"]);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckConnectionStatusByIdCommand>(command =>
                            command.PlexServerConnectionId == connectionId
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNotFoundWithoutSaving_WhenConnectionDisappearsDuringProbe()
    {
        // Arrange
        await SetupDatabase(57234, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand _, CancellationToken token) =>
                {
                    await db.PlexServerConnections.Where(x => x.Id == connection.Id).ExecuteDeleteAsync(token);
                    return Result.Ok(
                        new PlexServerStatus
                        {
                            IsSuccessful = true,
                            StatusCode = 200,
                            StatusMessage = "OK",
                            LastChecked = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                            PlexServerId = connection.PlexServerId,
                            PlexServerConnectionId = connection.Id,
                        }
                    );
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ConnectionCheckFinished(connection.Id, It.Is<Result<PlexServerStatus>>(r => r.IsFailed)))
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new CheckConnectionStatusByIdRequest(connection.Id),
            RegisterPublisher
        );

        // Assert
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        (await db.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }
}
