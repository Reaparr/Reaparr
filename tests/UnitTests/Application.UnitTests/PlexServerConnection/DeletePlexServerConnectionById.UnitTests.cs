namespace Reaparr.Application.UnitTests;

public class DeletePlexServerConnectionByIdUnitTests
    : BaseEndpointUnitTest<DeletePlexServerConnectionById, DeletePlexServerConnectionByIdRequest>
{
    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldRejectRequest_WhenConnectionIdIsNonPositive(int invalidConnectionId)
    {
        // Arrange
        await SetupDatabase(44901, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var connectionsBefore = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.PlexServerId,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6,
                x.IsCustom
            ))
            .ToListAsync(CancellationToken);
        var serversBefore = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeletePlexServerConnectionByIdRequest(invalidConnectionId)
        );
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.PlexServerId,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6,
                x.IsCustom
            ))
            .ToListAsync(CancellationToken);
        var serversAfter = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeFalse();
        endpointResult.ValidationErrors.Count.ShouldBe(1);
        endpointResult
            .ValidationErrors.Single()
            .PropertyName.ShouldBe(nameof(DeletePlexServerConnectionByIdRequest.PlexServerConnectionId));
        endpointResult.Response.ShouldBeNull();
        connectionsAfter
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.Protocol,
                    x.Address,
                    x.Port,
                    x.Url,
                    x.Local,
                    x.Relay,
                    x.IPv4,
                    x.IPv6,
                    x.IsCustom
                )
            )
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (
                        x.Id,
                        x.PlexServerId,
                        x.Protocol,
                        x.Address,
                        x.Port,
                        x.Url,
                        x.Local,
                        x.Relay,
                        x.IPv4,
                        x.IPv6,
                        x.IsCustom
                    )
                )
            );
        serversAfter.ShouldBe(serversBefore);
    }

    [Test]
    public async Task ShouldReturnNotFoundAndPreserveRows_WhenConnectionDoesNotExist()
    {
        // Arrange
        await SetupDatabase(44902, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var connectionsBefore = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.PlexServerId,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6,
                x.IsCustom
            ))
            .ToListAsync(CancellationToken);
        var serversBefore = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);
        var missingConnectionId = connectionsBefore.Max(x => x.Id) + 1000;
        connectionsBefore.ShouldNotContain(x => x.Id == missingConnectionId);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeletePlexServerConnectionByIdRequest(missingConnectionId)
        );
        var response = endpointResult
            .Response.ShouldBeOfType<JsonElement>()
            .Deserialize<BaseResultDTO>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.PlexServerId,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6,
                x.IsCustom
            ))
            .ToListAsync(CancellationToken);
        var serversAfter = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Count.ShouldBe(1);
        connectionsAfter
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.Protocol,
                    x.Address,
                    x.Port,
                    x.Url,
                    x.Local,
                    x.Relay,
                    x.IPv4,
                    x.IPv6,
                    x.IsCustom
                )
            )
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (
                        x.Id,
                        x.PlexServerId,
                        x.Protocol,
                        x.Address,
                        x.Port,
                        x.Url,
                        x.Local,
                        x.Relay,
                        x.IPv4,
                        x.IPv6,
                        x.IsCustom
                    )
                )
            );
        serversAfter.ShouldBe(serversBefore);
    }

    [Test]
    public async Task ShouldRejectDeletionAndPreserveRows_WhenConnectionWasGenerated()
    {
        // Arrange
        await SetupDatabase(44903, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var generatedConnections = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var targetConnection = generatedConnections[0];
        var controlConnection = generatedConnections[1];
        targetConnection.IsCustom.ShouldBeFalse();
        controlConnection.IsCustom.ShouldBeFalse();
        var connectionsBefore = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.PlexServerId,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6,
                x.IsCustom
            ))
            .ToListAsync(CancellationToken);
        var serversBefore = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeletePlexServerConnectionByIdRequest(targetConnection.Id)
        );
        var response = endpointResult
            .Response.ShouldBeOfType<JsonElement>()
            .Deserialize<BaseResultDTO>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.PlexServerId,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6,
                x.IsCustom
            ))
            .ToListAsync(CancellationToken);
        var serversAfter = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Count.ShouldBe(1);
        connectionsAfter
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.Protocol,
                    x.Address,
                    x.Port,
                    x.Url,
                    x.Local,
                    x.Relay,
                    x.IPv4,
                    x.IPv6,
                    x.IsCustom
                )
            )
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (
                        x.Id,
                        x.PlexServerId,
                        x.Protocol,
                        x.Address,
                        x.Port,
                        x.Url,
                        x.Local,
                        x.Relay,
                        x.IPv4,
                        x.IPv6,
                        x.IsCustom
                    )
                )
            );
        serversAfter.ShouldBe(serversBefore);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldClearOnlyTheDeletedPreference_WhenDeletingCustomConnection(bool deletePreferred)
    {
        // Arrange
        await SetupDatabase(44904, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 2;
        });
        using var dbContext = IDbContext;
        var servers = await dbContext
            .PlexServers.AsTracking()
            .Include(x => x.PlexServerConnections)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var server = servers[0];
        var siblings = server.PlexServerConnections.OrderBy(x => x.Id).ToArray();
        var httpId = siblings[0].Id;
        var httpsId = siblings[1].Id;
        var controlId = servers[1].PlexServerConnections.Min(x => x.Id);
        servers[1].PreferredConnectionId = controlId;
        await dbContext
            .PlexServerConnections.Where(x => x.PlexServerId == server.Id)
            .ExecuteUpdateAsync(
                set =>
                    set.SetProperty(x => x.Protocol, x => x.Id == httpId ? "http" : "https")
                        .SetProperty(x => x.Address, "sibling.example.test")
                        .SetProperty(x => x.Port, 32400)
                        .SetProperty(
                            x => x.Url,
                            x =>
                                x.Id == httpId
                                    ? "http://sibling.example.test:32400"
                                    : "https://sibling.example.test:32400"
                        ),
                CancellationToken
            );
        var custom = new PlexServerConnection
        {
            Protocol = "https",
            Address = "custom.example.test",
            Port = 32400,
            Url = "https://custom.example.test:32400",
            Local = false,
            Relay = false,
            IPv4 = false,
            IPv6 = false,
            PlexServerId = server.Id,
            IsCustom = true,
        };
        dbContext.PlexServerConnections.Add(custom);
        await dbContext.SaveChangesAsync(CancellationToken);
        var preference = deletePreferred ? custom.Id : httpId;
        server.PreferredConnectionId = preference;
        dbContext.PlexServerStatuses.Add(
            FakeData.GetPlexServerStatus(new Seed(44905), true, server.Id, custom.Id).Generate()
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var connections = await dbContext.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var statuses = await dbContext
            .PlexServerStatuses.OrderBy(x => x.PlexServerConnectionId)
            .ToListAsync(CancellationToken);
        statuses
            .Select(x => (x.PlexServerConnectionId, x.PlexServerId))
            .ShouldBe(connections.Select(x => (x.Id, x.PlexServerId)));
        statuses.ShouldAllBe(x => x.IsSuccessful);

        // Act
        var endpointResult = await TestEndpointHandleAsync(new DeletePlexServerConnectionByIdRequest(custom.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = endpointResult
            .Response.ShouldBeOfType<JsonElement>()
            .Deserialize<BaseResultDTO>(DefaultJsonSerializerOptions.ConfigStandard)
            .ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.ShouldBeEmpty();
        using var verify = IDbContext;
        var remaining = await verify.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.Id, x.PlexServerId, x.IsCustom, x))
            .ShouldBe(connections.Where(x => x.Id != custom.Id).Select(x => (x.Id, x.PlexServerId, x.IsCustom, x)));
        var health = await verify
            .PlexServerStatuses.OrderBy(x => x.PlexServerConnectionId)
            .ToListAsync(CancellationToken);
        health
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
                statuses
                    .Where(x => x.PlexServerConnectionId != custom.Id)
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
            );
        var preferences = await verify
            .PlexServers.OrderBy(x => x.Id)
            .Select(x => x.PreferredConnectionId)
            .ToListAsync(CancellationToken);
        preferences.ShouldBe([deletePreferred ? 0 : httpId, controlId]);
        var selected = await verify.ChoosePlexServerConnection(server.Id, CancellationToken);
        selected.IsSuccess.ShouldBeTrue();
        selected.Errors.ShouldBeEmpty();
        selected.Value.Id.ShouldBe(deletePreferred ? httpsId : httpId);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        TelemetryAction.Delete,
                        It.Is<PlexServerConnection>(connection =>
                            connection.Id == custom.Id && connection.PlexServerId == server.Id
                        ),
                        preference
                    ),
                Times.Once()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    private sealed record ConnectionSnapshot(
        int Id,
        int PlexServerId,
        string Protocol,
        string Address,
        int Port,
        string Url,
        bool Local,
        bool Relay,
        // ReSharper disable once InconsistentNaming
        bool IPv4,
        // ReSharper disable once InconsistentNaming
        bool IPv6,
        bool IsCustom
    );
}
