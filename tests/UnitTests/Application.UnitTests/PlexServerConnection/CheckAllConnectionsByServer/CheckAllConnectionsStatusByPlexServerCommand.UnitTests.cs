using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class CheckAllConnectionsStatusByPlexServerCommandUnitTests
    : BaseUnitTest<CheckAllConnectionsStatusByPlexServerHandler>
{
    [Test]
    public async Task ShouldReturnServerNotEnabled_WhenPlexServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(5231, config =>
        {
            config.PlexServerCount = 1;
        });
        var plexServer = IDbContext.PlexServers.First();
        await IDbContext.PlexServers.ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);

        // Act
        var request = new CheckAllConnectionsStatusByPlexServerCommand(plexServer.Id);
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(StatusCodes.Status409Conflict).ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain($"with id {plexServer.Id} is disabled");
        result.ValueOrDefault.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnEntityNotFound_WhenPlexServerDoesNotExist()
    {
        // Arrange
        await SetupDatabase(5231);
        var request = new CheckAllConnectionsStatusByPlexServerCommand(999);

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Single().Message.ShouldBe("The entity of type PlexServer with id 999 could not be found");
        result.ValueOrDefault.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNoConnectionsFound_WhenPlexServerHasNoConnections()
    {
        // Arrange
        await SetupDatabase(4321, config =>
        {
            config.PlexServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexServer = dbContext.PlexServers.First();
        await dbContext.PlexServerConnections.ExecuteDeleteAsync(CancellationToken);

        var request = new CheckAllConnectionsStatusByPlexServerCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain("No connections found for the plex server");
        result.ValueOrDefault.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldAwaitOnlineStatusChangePublication_WhenConnectionsBecomeHealthyWithoutProductTelemetry()
    {
        // Arrange
        await SetupDatabase(54231, config =>
        {
            config.PlexServerCount = 1;
        });

        // Set server to offline
        var dbContext = IDbContext;
        await dbContext.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);

        var connections = dbContext.PlexServerConnections.Where(x => x.PlexServerId == 1).ToList();
        foreach (var connection in connections)
        {
            dbContext.PlexServerStatuses.Add(
                FakeData
                    .GetPlexServerStatus(
                        new Seed(connection.Id),
                        isSuccessful: false,
                        plexServerId: 1,
                        plexServerConnectionId: connection.Id
                    )
                    .Generate()
            );
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        var insertConnectionId = connections[0].Id;
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerConnectionId == insertConnectionId)
            .ExecuteDeleteAsync(CancellationToken);

        Mock.Mock<INotificationHubService>()
            .Setup(m => m.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .ReturnsAsync(
                (CheckConnectionStatusByIdCommand req, CancellationToken _) =>
                    Result.Ok(
                        FakeData
                            .GetPlexServerStatus(
                                new Seed(23),
                                isSuccessful: true,
                                plexServerId: 1,
                                plexServerConnectionId: req.PlexServerConnectionId
                            )
                            .RuleFor(
                                x => x.PlexServerConnection,
                                _ => connections.Single(c => c.Id == req.PlexServerConnectionId)
                            )
                            .Generate()
                    )
            )
            .Verifiable(Times.AtLeastOnce);

        var publishStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publishCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.IsAny<ServerOnlineStatusChangedNotification>(),
                    Mode.WaitForAll,
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback(() => publishStarted.TrySetResult(true))
            .Returns(publishCompleted.Task)
            .Verifiable(Times.Once);
        // Act
        var request = new CheckAllConnectionsStatusByPlexServerCommand(1);
        var execution = Sut.ExecuteAsync(request, CancellationToken);
        var firstCompletedTask = await Task.WhenAny(publishStarted.Task, execution);
        firstCompletedTask.ShouldBe(publishStarted.Task);
        var persisted = await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == 1)
            .ToListAsync(CancellationToken);
        persisted.Select(x => x.PlexServerConnectionId).Order().ShouldBe(connections.Select(x => x.Id).Order());
        persisted.ShouldAllBe(x => x.IsSuccessful);
        execution.IsCompleted.ShouldBeFalse();
        publishCompleted.SetResult(true);
        var result = await execution;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.PlexServerConnectionId).Order().ShouldBe(connections.Select(x => x.Id).Order());
        result.Value.ShouldAllBe(x => x.PlexServerId == 1 && x.IsSuccessful);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckConnectionStatusByIdCommand>(command =>
                            command.Timeout == 10
                            && connections.Select(connection => connection.Id).Contains(command.PlexServerConnectionId)
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Exactly(connections.Count)
            );
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ConnectionCheckFinished(It.IsAny<int>(), It.IsAny<Result<List<PlexServerStatus>>>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<ServerOnlineStatusChangedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldNotPublishServerOnlineStatusChangedNotification_WhenOnlineStatusHasNotChanged()
    {
        // Arrange
        await SetupDatabase(523187, config =>
        {
            config.PlexServerCount = 1;
        });

        // Set server to online
        var dbContext = IDbContext;
        await dbContext.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);

        var connections = dbContext.PlexServerConnections.Where(x => x.PlexServerId == 1).ToList();
        foreach (var connection in connections)
        {
            dbContext.PlexServerStatuses.Add(
                FakeData
                    .GetPlexServerStatus(
                        new Seed(connection.Id),
                        isSuccessful: true,
                        plexServerId: 1,
                        plexServerConnectionId: connection.Id
                    )
                    .Generate()
            );
        }

        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<INotificationHubService>()
            .Setup(m => m.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .ReturnsAsync(
                (CheckConnectionStatusByIdCommand req, CancellationToken _) =>
                    Result.Ok(
                        FakeData
                            .GetPlexServerStatus(
                                new Seed(23),
                                isSuccessful: true,
                                plexServerId: 1,
                                plexServerConnectionId: req.PlexServerConnectionId
                            )
                            .RuleFor(
                                x => x.PlexServerConnection,
                                _ => connections.Single(c => c.Id == req.PlexServerConnectionId)
                            )
                            .Generate()
                    )
            )
            .Verifiable(Times.AtLeastOnce);

        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.IsAny<ServerOnlineStatusChangedNotification>(),
                    Mode.WaitForAll,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never);

        // Act
        var request = new CheckAllConnectionsStatusByPlexServerCommand(1);
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<ServerOnlineStatusChangedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldNotPublishOnlineNotification_WhenAllConnectionChecksReturnUnsuccessfulStatuses()
    {
        // Arrange
        await SetupDatabase(523188, config =>
        {
            config.PlexServerCount = 1;
        });

        var dbContext = IDbContext;
        await dbContext.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);

        var connections = dbContext.PlexServerConnections.Where(x => x.PlexServerId == 1).ToList();

        Mock.Mock<INotificationHubService>()
            .Setup(m => m.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .ReturnsAsync(
                (CheckConnectionStatusByIdCommand req, CancellationToken _) =>
                    Result.Ok(
                        FakeData
                            .GetPlexServerStatus(
                                new Seed(44),
                                isSuccessful: false,
                                plexServerId: 1,
                                plexServerConnectionId: req.PlexServerConnectionId
                            )
                            .RuleFor(
                                x => x.PlexServerConnection,
                                _ => connections.Single(c => c.Id == req.PlexServerConnectionId)
                            )
                            .Generate()
                    )
            )
            .Verifiable(Times.Exactly(connections.Count));

        // Act
        using var capture = TestCorrelator.CreateContext();
        var request = new CheckAllConnectionsStatusByPlexServerCommand(1);
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.ShouldNotBeNull();
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<PlexServerOfflineError>();
        TestCorrelator.GetLogEventsFromContextId(capture.Id).ShouldNotContain(e => e.Level == LogEventLevel.Warning);
        result.ValueOrDefault.ShouldNotBeNull();
        result.ValueOrDefault!.Select(status => status.IsSuccessful).ShouldBe(connections.Select(_ => false));
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ConnectionCheckFinished(It.IsAny<int>(), It.IsAny<Result<List<PlexServerStatus>>>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<ServerOnlineStatusChangedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPublishOfflineNotification_WhenServerTransitionsFromOnlineToOffline()
    {
        // Arrange
        await SetupDatabase(523189, config =>
        {
            config.PlexServerCount = 1;
        });

        var dbContext = IDbContext;
        await dbContext.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);

        var connections = dbContext.PlexServerConnections.Where(x => x.PlexServerId == 1).ToList();
        foreach (var connection in connections)
        {
            dbContext.PlexServerStatuses.Add(
                FakeData
                    .GetPlexServerStatus(
                        new Seed(connection.Id),
                        isSuccessful: true,
                        plexServerId: 1,
                        plexServerConnectionId: connection.Id
                    )
                    .Generate()
            );
        }

        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<INotificationHubService>()
            .Setup(m => m.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .ReturnsAsync(
                (CheckConnectionStatusByIdCommand req, CancellationToken _) =>
                    Result.Ok(
                        FakeData
                            .GetPlexServerStatus(
                                new Seed(45),
                                isSuccessful: false,
                                plexServerId: 1,
                                plexServerConnectionId: req.PlexServerConnectionId
                            )
                            .RuleFor(
                                x => x.PlexServerConnection,
                                _ => connections.Single(c => c.Id == req.PlexServerConnectionId)
                            )
                            .Generate()
                    )
            )
            .Verifiable(Times.Exactly(connections.Count));

        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.IsAny<ServerOnlineStatusChangedNotification>(),
                    Mode.WaitForAll,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);

        // Act
        var request = new CheckAllConnectionsStatusByPlexServerCommand(1);
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.ShouldNotBeNull();
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<PlexServerOfflineError>();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.Is<ServerOnlineStatusChangedNotification>(notification =>
                            notification.PlexServerId == 1 && !notification.IsOnline
                        ),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldIgnoreRemovedConnection404_WhenSurvivingConnectionIsHealthy()
    {
        // Arrange
        await SetupDatabase(523190, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var connections = dbContext.PlexServerConnections.OrderBy(x => x.Id).ToList();
        var removedId = connections[0].Id;
        var survivorId = connections[1].Id;
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand request, CancellationToken cancellationToken) =>
                {
                    if (request.PlexServerConnectionId == removedId)
                    {
                        await dbContext
                            .PlexServerConnections.Where(x => x.Id == removedId)
                            .ExecuteDeleteAsync(cancellationToken);
                        return ResultExtensions
                            .EntityNotFound(nameof(PlexServerConnection), removedId)
                            .ToResult<PlexServerStatus>();
                    }

                    var probe = FakeData.GetPlexServerStatus(new Seed(523190), true, 1, survivorId).Generate();
                    probe.PlexServerConnection = connections[1];
                    return Result.Ok(probe);
                }
            )
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new CheckAllConnectionsStatusByPlexServerCommand(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.PlexServerConnectionId).ShouldBe([survivorId]);
        result.Value.Single().IsSuccessful.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldUsePersistedStatusForReplacementConnection_WhenSnapshottedConnectionIsRemoved()
    {
        // Arrange
        await SetupDatabase(523191, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var original = dbContext.PlexServerConnections.Single();
        var replacement = FakeData.GetPlexServerConnections(new Seed(523192), plexServerId: 1).Generate();

        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand request, CancellationToken token) =>
                {
                    await dbContext.PlexServerConnections.Where(x => x.Id == original.Id).ExecuteDeleteAsync(token);
                    dbContext.PlexServerConnections.Add(replacement);
                    await dbContext.SaveChangesAsync(token);
                    dbContext.PlexServerStatuses.Add(
                        FakeData.GetPlexServerStatus(new Seed(523193), true, 1, replacement.Id).Generate()
                    );
                    await dbContext.SaveChangesAsync(token);
                    return ResultExtensions
                        .EntityNotFound(nameof(PlexServerConnection), request.PlexServerConnectionId)
                        .ToResult<PlexServerStatus>();
                }
            )
            .Verifiable(Times.Once);

        // Act
        var result = await Sut.ExecuteAsync(new CheckAllConnectionsStatusByPlexServerCommand(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.PlexServerConnectionId).ShouldBe([replacement.Id]);
        result.Value.Single().IsSuccessful.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldPropagateFailureFromCurrentConnection_WhenAnotherSnapshottedConnectionWasRemoved()
    {
        // Arrange
        await SetupDatabase(523194, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var connections = dbContext.PlexServerConnections.OrderBy(x => x.Id).ToList();
        var removedId = connections[0].Id;
        var failure = Result.Fail<PlexServerStatus>("current connection failed");
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand request, CancellationToken token) =>
                {
                    if (request.PlexServerConnectionId == removedId)
                    {
                        await dbContext.PlexServerConnections.Where(x => x.Id == removedId).ExecuteDeleteAsync(token);
                        return ResultExtensions
                            .EntityNotFound(nameof(PlexServerConnection), removedId)
                            .ToResult<PlexServerStatus>();
                    }

                    return failure;
                }
            )
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await Sut.ExecuteAsync(new CheckAllConnectionsStatusByPlexServerCommand(1), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().ShouldBeSameAs(failure.Errors.Single());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRefreshCommittedHealthAndPreserveFailure_WhenOnlyOneCurrentProbeSucceeds()
    {
        await SetupDatabase(523201, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });
        using var db = IDbContext;
        var connections = await db.PlexServerConnections.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = connections[0];
        var other = connections[1];
        other.PlexServerId.ShouldBe(target.PlexServerId);
        var before = DateTime.UnixEpoch;
        (
            await db.PlexServerStatuses.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.IsSuccessful, true)
                        .SetProperty(x => x.LastChecked, before)
                        .SetProperty(x => x.StatusCode, 200)
                        .SetProperty(x => x.StatusMessage, "Online"),
                CancellationToken
            )
        ).ShouldBe(2);
        var probe = new PlexServerStatus
        {
            PlexServerId = target.PlexServerId,
            PlexServerConnectionId = target.Id,
            PlexServerConnection = target,
            LastChecked = before.AddMinutes(1),
            StatusCode = 503,
            StatusMessage = "Offline",
            IsSuccessful = false,
        };
        var failure = new Error("Second probe failed");
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(target.Id, 7), CancellationToken))
            .ReturnsAsync(Result.Ok(probe))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(other.Id, 7), CancellationToken))
            .ReturnsAsync(Result.Fail<PlexServerStatus>(failure))
            .Verifiable(Times.Once());
        var hub = Mock.Mock<INotificationHubService>();
        hub.Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexServerConnection })
                    )
                )
            )
            .Returns(async () =>
            {
                using var observer = IDbContext;
                var saved = await observer
                    .PlexServerStatuses.OrderBy(x => x.PlexServerConnectionId)
                    .ToListAsync(CancellationToken);
                saved
                    .Select(x =>
                        (
                            x.PlexServerId,
                            x.PlexServerConnectionId,
                            x.IsSuccessful,
                            x.StatusCode,
                            x.StatusMessage,
                            x.LastChecked
                        )
                    )
                    .ShouldBe([
                        (target.PlexServerId, target.Id, false, 503, "Offline", probe.LastChecked),
                        (other.PlexServerId, other.Id, true, 200, "Online", before),
                    ]);
            })
            .Verifiable(Times.Once());

        var result = await Sut.ExecuteAsync(
            new CheckAllConnectionsStatusByPlexServerCommand(target.PlexServerId, 7),
            CancellationToken
        );

        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(failure);
        result.ValueOrDefault.ShouldBeNull();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        hub.Verify();
        hub.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPropagateCancellation_WhenConnectionCheckIsCancelled()
    {
        // Arrange
        await SetupDatabase(523195, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });
        using var db = IDbContext;
        var connections = await db.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var first = connections[0];
        var second = connections[1];
        (
            await db.PlexServerStatuses.ExecuteUpdateAsync(
                set =>
                    set.SetProperty(x => x.IsSuccessful, false)
                        .SetProperty(x => x.LastChecked, DateTime.UnixEpoch)
                        .SetProperty(x => x.StatusCode, 503)
                        .SetProperty(x => x.StatusMessage, "Offline"),
                CancellationToken
            )
        ).ShouldBe(2);
        var before = await db.PlexServerStatuses.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var healthy = new PlexServerStatus
        {
            PlexServerId = first.PlexServerId,
            PlexServerConnectionId = first.Id,
            PlexServerConnection = first,
            LastChecked = DateTime.UnixEpoch.AddMinutes(1),
            IsSuccessful = true,
            StatusCode = 200,
            StatusMessage = "Online",
        };
        var cancelled = ResultExtensions
            .TaskIsCancelled(nameof(CheckConnectionStatusByIdCommand))
            .ToResult<PlexServerStatus>();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(first.Id), token))
            .ReturnsAsync(Result.Ok(healthy))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(second.Id), token))
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(
            new CheckAllConnectionsStatusByPlexServerCommand(first.PlexServerId),
            token
        );

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(cancelled.Errors.Single());
        result.ValueOrDefault.ShouldBeNull();
        using var verify = IDbContext;
        var after = await verify.PlexServerStatuses.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.PlexServerConnectionId,
                    x.IsSuccessful,
                    x.StatusCode,
                    x.StatusMessage,
                    x.LastChecked
                )
            )
            .ShouldBe(
                before.Select(x =>
                    (
                        x.Id,
                        x.PlexServerId,
                        x.PlexServerConnectionId,
                        x.IsSuccessful,
                        x.StatusCode,
                        x.StatusMessage,
                        x.LastChecked
                    )
                )
            );
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotPublishOnlineStatus_WhenAllSnapshottedConnectionsWereRemoved()
    {
        // Arrange
        await SetupDatabase(523196, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var connectionIds = dbContext.PlexServerConnections.Select(x => x.Id).ToList();
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand request, CancellationToken cancellationToken) =>
                {
                    await dbContext
                        .PlexServerConnections.Where(x => x.Id == request.PlexServerConnectionId)
                        .ExecuteDeleteAsync(cancellationToken);
                    return ResultExtensions
                        .EntityNotFound(nameof(PlexServerConnection), request.PlexServerConnectionId)
                        .ToResult<PlexServerStatus>();
                }
            )
            .Verifiable(Times.Exactly(connectionIds.Count));

        // Act
        var result = await Sut.ExecuteAsync(new CheckAllConnectionsStatusByPlexServerCommand(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBeEmpty();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<ServerOnlineStatusChangedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never
            );
    }

    [Test]
    public async Task ShouldPropagateNotFound_WhenConnectionStillExistsAfterReconciliation()
    {
        // Arrange
        await SetupDatabase(523197, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var connectionId = IDbContext.PlexServerConnections.Single().Id;
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .ReturnsAsync(
                ResultExtensions.EntityNotFound(nameof(PlexServerConnection), connectionId).ToResult<PlexServerStatus>()
            )
            .Verifiable(Times.Once);

        // Act
        var result = await Sut.ExecuteAsync(new CheckAllConnectionsStatusByPlexServerCommand(1), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldExcludeSuccessfulProbe_WhenConnectionIsRemovedBeforeReconciliation()
    {
        // Arrange
        await SetupDatabase(523198, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsSuccessful, false),
            CancellationToken
        );

        var connections = dbContext.PlexServerConnections.OrderBy(x => x.Id).ToList();

        var removedConnectionIds = connections.Select(x => x.Id).ToHashSet();
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand request, CancellationToken cancellationToken) =>
                {
                    await dbContext
                        .PlexServerConnections.Where(x => x.Id == request.PlexServerConnectionId)
                        .ExecuteDeleteAsync(cancellationToken);

                    if (request.PlexServerConnectionId == connections[0].Id)
                    {
                        return ResultExtensions
                            .EntityNotFound(nameof(PlexServerConnection), request.PlexServerConnectionId)
                            .ToResult<PlexServerStatus>();
                    }

                    return Result.Ok(
                        FakeData
                            .GetPlexServerStatus(
                                new Seed(523198),
                                isSuccessful: true,
                                plexServerId: 1,
                                plexServerConnectionId: request.PlexServerConnectionId
                            )
                            .Generate()
                    );
                }
            )
            .Verifiable(Times.Exactly(removedConnectionIds.Count));

        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.IsAny<ServerOnlineStatusChangedNotification>(),
                    Mode.WaitForAll,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never);

        // Act
        var result = await Sut.ExecuteAsync(new CheckAllConnectionsStatusByPlexServerCommand(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBeEmpty();
        (await dbContext.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Once);
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<ServerOnlineStatusChangedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldUseOnlyKnownReplacementHealth_WhenAllProbedAddressesChanged(bool checkedReplacement)
    {
        await SetupDatabase(523201, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var probe = FakeData.GetPlexServerStatus(new Seed(523201), true, target.PlexServerId, target.Id).Generate();
        probe.PlexServerConnection = target;
        var checkedAt = probe.LastChecked.AddMinutes(1);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(async () =>
            {
                await db.PlexServerConnections.ExecuteUpdateAsync(
                    x => x.SetProperty(y => y.Url, "https://changed.example.test"),
                    CancellationToken
                );
                if (checkedReplacement)
                    await db.PlexServerStatuses.ExecuteUpdateAsync(
                        x => x.SetProperty(y => y.LastChecked, checkedAt).SetProperty(y => y.IsSuccessful, false),
                        CancellationToken
                    );
                else
                    await db.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);
                return Result.Ok(probe);
            });
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        var result = await Sut.ExecuteAsync(
            new CheckAllConnectionsStatusByPlexServerCommand(target.PlexServerId),
            CancellationToken
        );

        if (checkedReplacement)
        {
            result.Errors.Single().ShouldBeOfType<PlexServerOfflineError>();
            var current = result.ValueOrDefault.ShouldNotBeNull().Single();
            (current.PlexServerConnectionId, current.IsSuccessful, current.LastChecked).ShouldBe(
                (target.Id, false, checkedAt)
            );
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Value.ShouldBeEmpty();
        }
        (await db.IsServerOnline(target.PlexServerId)).ShouldBeFalse();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPublishRecoveryOnce_WhenAnotherBatchCommitsDuringProbe()
    {
        await SetupDatabase(523200, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.SingleAsync(CancellationToken);
        await db.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);
        var first = new TaskCompletionSource<Result<PlexServerStatus>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = FakeData.GetPlexServerStatus(new Seed(523200), true, target.PlexServerId, target.Id).Generate();
        status.PlexServerConnection = target;
        var probe = new CheckConnectionStatusByIdCommand(target.Id);
        Mock.Mock<ICommandExecutor>()
            .SetupSequence(x => x.Send(probe, CancellationToken))
            .Returns(() =>
            {
                entered.SetResult();
                return first.Task;
            })
            .ReturnsAsync(Result.Ok(status))
            .ReturnsAsync(Result.Ok(status));
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(3));
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    new ServerOnlineStatusChangedNotification(target.PlexServerId, true),
                    Mode.WaitForAll,
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var command = new CheckAllConnectionsStatusByPlexServerCommand(target.PlexServerId);
        var other = Mock.Create<CheckAllConnectionsStatusByPlexServerHandler>();

        var delayed = Sut.ExecuteAsync(command, CancellationToken);
        await entered.Task.WaitAsync(CancellationToken);
        var winner = await other.ExecuteAsync(command, CancellationToken);
        first.SetResult(Result.Ok(status));
        var resumed = await delayed;
        var repeated = await other.ExecuteAsync(command, CancellationToken);

        foreach (var result in new[] { winner, resumed, repeated })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.Single().PlexServerConnectionId.ShouldBe(target.Id);
        }
        (await db.PlexServerStatuses.SingleAsync(CancellationToken)).IsSuccessful.ShouldBeTrue();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRetainNewerStatusWrittenDuringBulkProbes(bool insert)
    {
        // Arrange
        await SetupDatabase(523199, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });
        var manualDb = IDbContext;
        var connections = await manualDb.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = connections[0];
        var other = connections[1];
        var old = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await manualDb.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true).SetProperty(x => x.LastChecked, old),
            CancellationToken
        );
        if (insert)
            await manualDb
                .PlexServerStatuses.Where(x => x.PlexServerConnectionId == target.Id)
                .ExecuteDeleteAsync(CancellationToken);
        var delayed = new TaskCompletionSource<Result<PlexServerStatus>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var targetProbe = new PlexServerStatus
        {
            PlexServerId = target.PlexServerId,
            PlexServerConnectionId = target.Id,
            LastChecked = old.AddMinutes(1),
            IsSuccessful = false,
            StatusCode = 503,
            StatusMessage = "Older bulk result",
            PlexServerConnection = target,
        };
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(target.Id, 10), CancellationToken))
            .ReturnsAsync(Result.Ok(targetProbe))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new CheckConnectionStatusByIdCommand(other.Id, 10), CancellationToken))
            .Returns(() =>
            {
                started.SetResult();
                return delayed.Task;
            })
            .Verifiable(Times.Once());
        var hub = Mock.Mock<INotificationHubService>();
        hub.Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(new[] { RefreshDataType.PlexServerConnection })
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var handler = Sut;

        // Act
        var execution = handler.ExecuteAsync(
            new CheckAllConnectionsStatusByPlexServerCommand(target.PlexServerId),
            CancellationToken
        );
        await started.Task.WaitAsync(CancellationToken);
        var newer = old.AddMinutes(2);
        var written = await manualDb.ExecuteTransactionAsync(
            async (db, token) =>
            {
                var count = await db
                    .PlexServerStatuses.Where(x => x.PlexServerConnectionId == target.Id)
                    .ExecuteUpdateAsync(
                        setters =>
                            setters
                                .SetProperty(x => x.IsSuccessful, true)
                                .SetProperty(x => x.StatusCode, 200)
                                .SetProperty(x => x.StatusMessage, "Newer manual result")
                                .SetProperty(x => x.LastChecked, newer),
                        token
                    );
                if (count == 0)
                {
                    db.PlexServerStatuses.Add(
                        new PlexServerStatus
                        {
                            PlexServerId = target.PlexServerId,
                            PlexServerConnectionId = target.Id,
                            LastChecked = newer,
                            IsSuccessful = true,
                            StatusCode = 200,
                            StatusMessage = "Newer manual result",
                        }
                    );
                    await db.SaveChangesAsync(token);
                }
            },
            CancellationToken
        );
        delayed.SetResult(
            Result.Ok(
                new PlexServerStatus
                {
                    PlexServerId = other.PlexServerId,
                    PlexServerConnectionId = other.Id,
                    LastChecked = old.AddMinutes(1),
                    IsSuccessful = false,
                    StatusCode = 503,
                    StatusMessage = "Other connection offline",
                    PlexServerConnection = other,
                }
            )
        );
        var result = await execution;

        // Assert
        written.IsSuccess.ShouldBeTrue(written.ToString());
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        var expected = new[]
        {
            (target.Id, true, 200, "Newer manual result", newer),
            (other.Id, false, 503, "Other connection offline", old.AddMinutes(1)),
        };
        var persisted = await manualDb
            .PlexServerStatuses.OrderBy(x => x.PlexServerConnectionId)
            .ToListAsync(CancellationToken);
        persisted
            .Select(x => (x.PlexServerConnectionId, x.IsSuccessful, x.StatusCode, x.StatusMessage, x.LastChecked))
            .ShouldBe(expected);
        result
            .Value.OrderBy(x => x.PlexServerConnectionId)
            .Select(x => (x.PlexServerConnectionId, x.IsSuccessful, x.StatusCode, x.StatusMessage, x.LastChecked))
            .ShouldBe(expected);
        executor.Verify();
        hub.Verify();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<ServerOnlineStatusChangedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }
}
