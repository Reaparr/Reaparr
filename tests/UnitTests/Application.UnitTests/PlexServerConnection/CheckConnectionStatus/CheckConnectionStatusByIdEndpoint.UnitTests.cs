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
            PlexServerConnection = connection,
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
        status.PlexServerConnection = target;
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
        online.PlexServerConnection = target;
        offline.PlexServerConnection = target;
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
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldKeepReplacementUntestedUntilRechecked_WhenOldProbeFinishesLate(bool batch, bool newer)
    {
        await SetupDatabase(57239, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });
        var db = IDbContext;
        var connections = await db.PlexServerConnections.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = connections[0];
        var other = connections[1];
        var time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await db.PlexServers.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.PreferredConnectionId, target.Id),
            CancellationToken
        );
        await db
            .PlexServerConnections.Where(x => x.Id == target.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsCustom, true), CancellationToken);
        await db.PlexServerStatuses.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.IsSuccessful, true).SetProperty(y => y.LastChecked, time),
            CancellationToken
        );
        var old = FakeData.GetPlexServerStatus(new Seed(57240), true, target.PlexServerId, target.Id).Generate();
        old.PlexServerConnection = target;
        old.LastChecked = time.AddMinutes(1);
        var sibling = FakeData.GetPlexServerStatus(new Seed(57241), true, other.PlexServerId, other.Id).Generate();
        sibling.PlexServerConnection = other;
        sibling.LastChecked = old.LastChecked;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(target.Id), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                if (!batch)
                {
                    entered.SetResult();
                    await release.Task.WaitAsync(CancellationToken);
                }
                return Result.Ok(old);
            });
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(other.Id), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(CancellationToken);
                return Result.Ok(sibling);
            });
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        Mock.Mock<ITelemetry>().Setup(x => x.ConnectionCheckFinished(target.Id, It.IsAny<Result<PlexServerStatus>>()));
        var checker = Mock.Create<CheckAllConnectionsStatusByPlexServerHandler>();
        var check = new CheckAllConnectionsStatusByPlexServerCommand(target.PlexServerId);
        var request = new CheckConnectionStatusByIdRequest(target.Id);
        var bulk = batch ? checker.ExecuteAsync(check, CancellationToken) : null;
        var manual = batch ? null : TestEndpointHandleAsync(request, RegisterPublisher);
        await entered.Task.WaitAsync(CancellationToken);
        const string replacement = "https://replacement.example.test:32400";
        var edit = SetupEndpointUnitTest<UpdatePlexServerConnectionEndpoint>();
        edit.HttpContext.Response.Body = new MemoryStream();
        await edit.HandleAsync(
            new UpdatePlexServerConnectionEndpointRequest
            {
                Id = target.Id,
                PlexServerId = target.PlexServerId,
                Url = replacement,
                Protocol = "https",
                Address = "replacement.example.test",
                Port = 32400,
            },
            CancellationToken
        );
        edit.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var current = await db.PlexServerConnections.SingleAsync(x => x.Id == target.Id, CancellationToken);
        current.Url.ShouldBe(replacement);
        if (newer)
        {
            var latest = FakeData
                .GetPlexServerStatus(new Seed(57242), false, target.PlexServerId, target.Id)
                .Generate();
            latest.LastChecked = time.AddMinutes(2);
            db.PlexServerStatuses.Add(latest);
            await db.SaveChangesAsync(CancellationToken);
        }
        release.SetResult();
        if (batch)
        {
            var result = await bulk!;
            result.IsSuccess.ShouldBeTrue();
            (int, bool, DateTime)[] expected = newer
                ? [(target.Id, false, time.AddMinutes(2)), (other.Id, true, sibling.LastChecked)]
                : [(other.Id, true, sibling.LastChecked)];
            result
                .Value.OrderBy(x => x.PlexServerConnectionId)
                .Select(x => (x.PlexServerConnectionId, x.IsSuccessful, x.LastChecked))
                .ShouldBe(expected);
        }
        else
            (await manual!).StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        var health = await db.PlexServerStatuses.SingleOrDefaultAsync(
            x => x.PlexServerConnectionId == target.Id,
            CancellationToken
        );
        if (newer)
        {
            health.ShouldNotBeNull();
            (health.IsSuccessful, health.LastChecked).ShouldBe((false, time.AddMinutes(2)));
        }
        else
            health.ShouldBeNull();
        (await db.ChoosePlexServerConnection(target.PlexServerId, CancellationToken)).Value.Id.ShouldBe(other.Id);
        var fresh = FakeData.GetPlexServerStatus(new Seed(57243), true, target.PlexServerId, target.Id).Generate();
        fresh.PlexServerConnection = current;
        fresh.LastChecked = time.AddMinutes(3);
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(target.Id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(fresh));
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(other.Id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(sibling));
        if (batch)
            (await checker.ExecuteAsync(check, CancellationToken)).Value.Count.ShouldBe(2);
        else
            (await TestEndpointHandleAsync(request, RegisterPublisher)).StatusCode.ShouldBe(StatusCodes.Status200OK);
        var chosen = (await db.ChoosePlexServerConnection(target.PlexServerId, CancellationToken)).Value;
        (chosen.Id, chosen.Url, chosen.LatestConnectionStatus!.LastChecked).ShouldBe(
            (target.Id, replacement, fresh.LastChecked)
        );
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNewerHealth_WhenManualProbeIsOvertakenAtSameAddress()
    {
        await SetupDatabase(57244, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var observed = FakeData.GetPlexServerStatus(new Seed(57245), true, target.PlexServerId, target.Id).Generate();
        observed.PlexServerConnection = target;
        var newer = observed.LastChecked.AddMinutes(1);
        await db.PlexServerStatuses.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.IsSuccessful, false).SetProperty(y => y.LastChecked, newer),
            CancellationToken
        );
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>).ReturnsAsync(Result.Ok(observed));
        Mock.Mock<ITelemetry>().Setup(x => x.ConnectionCheckFinished(target.Id, It.IsAny<Result<PlexServerStatus>>()));

        var result = await TestEndpointHandleAsync(new CheckConnectionStatusByIdRequest(target.Id), RegisterPublisher);

        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<PlexServerStatusDTO>>(
            result.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        var status = response.ShouldNotBeNull().Value.ShouldNotBeNull();
        (status.IsSuccessful, status.LastChecked).ShouldBe((false, newer));
        (await db.IsServerOnline(target.PlexServerId)).ShouldBeFalse();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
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
    public async Task ShouldPreserveStoredHealthAndReportCancellation_WhenProbeReturnsCancelled()
    {
        await SetupDatabase(57246, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var before = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        var connectionId = before.PlexServerConnectionId;
        var cancelled = ResultExtensions.TaskIsCancelled("ExecuteAsync").ToResult<PlexServerStatus>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(connectionId), CancellationToken))
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Setup(x => x.ConnectionCheckFinished(connectionId, cancelled)).Verifiable(Times.Once());

        var response = await TestEndpointHandleAsync(
            new CheckConnectionStatusByIdRequest(connectionId),
            RegisterPublisher
        );

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var body = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                response.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        body.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        body.IsSuccess.ShouldBeFalse();
        body.Errors.Single().Message.ShouldBe(cancelled.Errors.Single().Message);
        body.Successes.ShouldBeEmpty();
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
                before.PlexServerId,
                connectionId,
                before.IsSuccessful,
                before.StatusCode,
                before.StatusMessage,
                before.LastChecked
            )
        );
        executor.Verify();
        executor.VerifyNoOtherCalls();
        telemetry.Verify();
        telemetry.VerifyNoOtherCalls();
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
    [Arguments(false, PlexServerDeletionState.Active)]
    [Arguments(false, PlexServerDeletionState.Pending)]
    [Arguments(false, PlexServerDeletionState.Deleting)]
    [Arguments(false, PlexServerDeletionState.Failed)]
    [Arguments(true, PlexServerDeletionState.Pending)]
    [Arguments(true, PlexServerDeletionState.Deleting)]
    [Arguments(true, PlexServerDeletionState.Failed)]
    public async Task ShouldReturnNotFoundWithoutSaving_WhenConnectionOrOwnerDisappearsDuringProbe(
        bool batch,
        PlexServerDeletionState state
    )
    {
        // Arrange
        await SetupDatabase(57234, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var previous = DateTime.UnixEpoch;
        (
            await db.PlexServerStatuses.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.IsSuccessful, false)
                        .SetProperty(x => x.LastChecked, previous)
                        .SetProperty(x => x.StatusCode, 503)
                        .SetProperty(x => x.StatusMessage, "Offline"),
                CancellationToken
            )
        ).ShouldBe(1);
        var originalId = await db.PlexServerStatuses.Select(x => x.Id).SingleAsync(CancellationToken);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(connection.Id), CancellationToken))
            .Returns(async () =>
            {
                using var deletion = IDbContext;
                if (state == PlexServerDeletionState.Active)
                    (
                        await deletion
                            .PlexServerConnections.Where(x => x.Id == connection.Id)
                            .ExecuteDeleteAsync(CancellationToken)
                    ).ShouldBe(1);
                else
                    (
                        await deletion
                            .PlexServers.Where(x => x.Id == connection.PlexServerId)
                            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletionState, state), CancellationToken)
                    ).ShouldBe(1);
                return Result.Ok(
                    new PlexServerStatus
                    {
                        IsSuccessful = true,
                        StatusCode = 200,
                        StatusMessage = "OK",
                        LastChecked = previous.AddMinutes(1),
                        PlexServerId = connection.PlexServerId,
                        PlexServerConnectionId = connection.Id,
                        PlexServerConnection = connection,
                    }
                );
            })
            .Verifiable(Times.Once());
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry
            .Setup(x =>
                x.ConnectionCheckFinished(
                    connection.Id,
                    It.Is<Result<PlexServerStatus>>(r => r.IsFailed && r.Errors.Count == 1 && r.ValueOrDefault == null)
                )
            )
            .Verifiable(batch ? Times.Never() : Times.Once());

        if (batch)
        {
            var checker = Mock.Create<CheckAllConnectionsStatusByPlexServerHandler>();
            var result = await checker.ExecuteAsync(
                new CheckAllConnectionsStatusByPlexServerCommand(connection.PlexServerId),
                CancellationToken
            );
            result.IsFailed.ShouldBeTrue();
            result.Has404NotFoundError().ShouldBeTrue();
            result
                .Errors.Single()
                .Message.ShouldBe(
                    $"The entity of type PlexServer with id {connection.PlexServerId} could not be found"
                );
            result.ValueOrDefault.ShouldBeNull();
        }
        else
        {
            var response = await TestEndpointHandleAsync(
                new CheckConnectionStatusByIdRequest(connection.Id),
                RegisterPublisher
            );
            response.IsValid.ShouldBeTrue();
            response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
            var body = (
                await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                    response.Endpoint.HttpContext.Response.Body,
                    DefaultJsonSerializerOptions.ConfigStandard,
                    CancellationToken
                )
            ).ShouldNotBeNull();
            body.IsSuccess.ShouldBeFalse();
            body.Errors.Single()
                .Message.ShouldBe(
                    $"The entity of type PlexServerConnection with id {connection.Id} could not be found"
                );
        }

        using var verify = IDbContext;
        (
            await verify.PlexServers.IgnoreIsEnabledAndDeletionStateFilters().SingleAsync(CancellationToken)
        ).DeletionState.ShouldBe(state);
        if (state == PlexServerDeletionState.Active)
        {
            (await verify.PlexServerConnections.CountAsync(CancellationToken)).ShouldBe(0);
            (await verify.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        }
        else
        {
            (await verify.PlexServerConnections.SingleAsync(CancellationToken)).Id.ShouldBe(connection.Id);
            var saved = await verify.PlexServerStatuses.SingleAsync(CancellationToken);
            (
                saved.Id,
                saved.PlexServerId,
                saved.PlexServerConnectionId,
                saved.IsSuccessful,
                saved.StatusCode,
                saved.StatusMessage,
                saved.LastChecked
            ).ShouldBe((originalId, connection.PlexServerId, connection.Id, false, 503, "Offline", previous));
        }
        executor.Verify();
        executor.VerifyNoOtherCalls();
        telemetry.Verify();
        telemetry.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }
}
