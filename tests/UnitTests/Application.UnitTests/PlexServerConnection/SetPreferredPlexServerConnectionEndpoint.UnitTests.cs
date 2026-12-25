namespace Reaparr.Application.UnitTests;

public class SetPreferredPlexServerConnectionEndpointUnitTests
    : BaseEndpointUnitTest<
        SetPreferredPlexServerConnectionEndpoint,
        SetPreferredPlexServerConnectionEndpointRequest,
        BaseResultDTO
    >
{
    [Test]
    public async Task ShouldReportSuccessfulSelection_WhenConnectionIsAlreadyPreferred()
    {
        // Arrange
        await SetupDatabase(44806, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.IgnoreIsEnabledFilter().AsTracking().SingleAsync(CancellationToken);
        var connectionId = await dbContext
            .PlexServerConnections.Where(x => x.PlexServerId == server.Id)
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);
        server.PreferredConnectionId = connectionId;
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.Mock<ITelemetry>().Invocations.Clear();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.PlexConnectionChanged(
                    TelemetryAction.Preferred,
                    It.Is<PlexServerConnection>(connection => connection.Id == connectionId),
                    connectionId
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetPreferredPlexServerConnectionEndpointRequest(server.Id, connectionId)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.Errors.Count.ShouldBe(0);
        endpointResult.Response!.IsSuccess.ShouldBeTrue();
        var persistedServer = await IDbContext.PlexServers.IgnoreIsEnabledFilter().SingleAsync(CancellationToken);
        persistedServer.PreferredConnectionId.ShouldBe(connectionId);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        TelemetryAction.Preferred,
                        It.Is<PlexServerConnection>(connection => connection.Id == connectionId),
                        connectionId
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldChangePreferredConnectionAndReportTelemetry_WhenSelectingDifferentConnection()
    {
        // Arrange
        await SetupDatabase(44807, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.IgnoreIsEnabledFilter().AsTracking().SingleAsync(CancellationToken);
        var connectionIds = await dbContext
            .PlexServerConnections.Where(x => x.PlexServerId == server.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        server.PreferredConnectionId = connectionIds[0];
        await dbContext.SaveChangesAsync(CancellationToken);
        var newPreferredId = connectionIds[1];
        Mock.Mock<ITelemetry>().Invocations.Clear();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.PlexConnectionChanged(
                    TelemetryAction.Preferred,
                    It.Is<PlexServerConnection>(connection => connection.Id == newPreferredId),
                    newPreferredId
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetPreferredPlexServerConnectionEndpointRequest(server.Id, newPreferredId)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.Errors.Count.ShouldBe(0);
        endpointResult.Response.IsSuccess.ShouldBeTrue();
        var persistedServer = await IDbContext.PlexServers.IgnoreIsEnabledFilter().SingleAsync(CancellationToken);
        persistedServer.PreferredConnectionId.ShouldBe(newPreferredId);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        TelemetryAction.Preferred,
                        It.Is<PlexServerConnection>(connection => connection.Id == newPreferredId),
                        newPreferredId
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenServerDoesNotExist()
    {
        // Arrange
        await SetupDatabase(44808, config => config.PlexServerCount = 0);
        Mock.Mock<ITelemetry>().Invocations.Clear();

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetPreferredPlexServerConnectionEndpointRequest(9999, 1)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        It.IsAny<TelemetryAction>(),
                        It.IsAny<PlexServerConnection>(),
                        It.IsAny<int?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReturnNotFoundAndPreservePreferredConnection_WhenConnectionDoesNotBelongToServer()
    {
        // Arrange
        await SetupDatabase(44809, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var db = IDbContext;
        var server = await db
            .PlexServers.AsTracking()
            .Include(x => x.PlexServerConnections)
            .SingleAsync(CancellationToken);
        server.PreferredConnectionId = server.PlexServerConnections.Single().Id;
        await db.SaveChangesAsync(CancellationToken);
        var missingId = server.PreferredConnectionId + 1;

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetPreferredPlexServerConnectionEndpointRequest(server.Id, missingId)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        endpointResult
            .Response.Errors.Single()
            .Message.ShouldBe($"The entity of type PlexServerConnection with id {missingId} could not be found");
        var persistedServer = await IDbContext.PlexServers.SingleAsync(CancellationToken);
        persistedServer.PreferredConnectionId.ShouldBe(server.PreferredConnectionId);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        It.IsAny<TelemetryAction>(),
                        It.IsAny<PlexServerConnection>(),
                        It.IsAny<int?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReturnNotFoundAndPreservePreferredConnection_WhenConnectionBelongsToAnotherServer()
    {
        // Arrange
        await SetupDatabase(44810, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var db = IDbContext;
        var servers = await db
            .PlexServers.AsTracking()
            .Include(x => x.PlexServerConnections)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        foreach (var server in servers)
            server.PreferredConnectionId = server.PlexServerConnections.Min(x => x.Id);
        await db.SaveChangesAsync(CancellationToken);
        var otherServerConnectionId = servers[1].PlexServerConnections.Max(x => x.Id);
        otherServerConnectionId.ShouldNotBe(servers[1].PreferredConnectionId);
        var before = servers.Select(x => (x.Id, x.PreferredConnectionId)).ToArray();

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetPreferredPlexServerConnectionEndpointRequest(servers[0].Id, otherServerConnectionId)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        endpointResult
            .Response.Errors.Single()
            .Message.ShouldBe(
                $"The entity of type PlexServerConnection with id {otherServerConnectionId} could not be found"
            );
        var after = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after.Select(x => (x.Id, x.PreferredConnectionId)).ShouldBe(before);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        It.IsAny<TelemetryAction>(),
                        It.IsAny<PlexServerConnection>(),
                        It.IsAny<int?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(0, 1)]
    [Arguments(1, 0)]
    public async Task ShouldRejectRequest_WhenIdsAreNonPositive(int serverId, int connectionId)
    {
        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetPreferredPlexServerConnectionEndpointRequest(serverId, connectionId)
        );

        // Assert
        endpointResult.IsValid.ShouldBeFalse();
        endpointResult
            .ValidationErrors.Single()
            .PropertyName.ShouldBe(
                serverId == 0
                    ? nameof(SetPreferredPlexServerConnectionEndpointRequest.PlexServerId)
                    : nameof(SetPreferredPlexServerConnectionEndpointRequest.PlexServerConnectionId)
            );
        endpointResult.Response.ShouldBeNull();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }
}
