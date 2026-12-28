namespace Reaparr.Application.UnitTests;

public class UpdatePlexServerConnectionEndpointUnitTests
    : BaseEndpointUnitTest<
        UpdatePlexServerConnectionEndpoint,
        UpdatePlexServerConnectionEndpointRequest,
        ResultDTO<PlexServerConnectionDTO>
    >
{
    [Test]
    [Arguments(nameof(UpdatePlexServerConnectionEndpointRequest.Id))]
    [Arguments(nameof(UpdatePlexServerConnectionEndpointRequest.PlexServerId))]
    [Arguments(nameof(UpdatePlexServerConnectionEndpointRequest.Url))]
    [Arguments(nameof(UpdatePlexServerConnectionEndpointRequest.Protocol))]
    [Arguments(nameof(UpdatePlexServerConnectionEndpointRequest.Address))]
    [Arguments(nameof(UpdatePlexServerConnectionEndpointRequest.Port))]
    public async Task ShouldRejectRequest_WhenValidatorFieldIsInvalid(string invalidProperty)
    {
        // Arrange
        await SetupDatabase(44801, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var serverId = await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var connectionId = await dbContext.PlexServerConnections.Select(x => x.Id).FirstAsync(CancellationToken);
        var connectionsBefore = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);
        var request = CreateInvalidRequest(invalidProperty, connectionId, serverId);

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeFalse();
        endpointResult.ValidationErrors.Count.ShouldBe(1);
        endpointResult.ValidationErrors.Single().PropertyName.ShouldBe(invalidProperty);
        endpointResult.Response.ShouldBeNull();
        connectionsAfter
            .Select(x => (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6))
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6)
                )
            );
    }

    [Test]
    public async Task ShouldReturnNotFoundAndPreserveConnections_WhenConnectionDoesNotExist()
    {
        // Arrange
        await SetupDatabase(44802, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 2;
        });

        var dbContext = IDbContext;
        var serverIds = await dbContext.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var connectionsBefore = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);
        var missingConnectionId = connectionsBefore.Max(x => x.Id) + 1000;
        connectionsBefore.ShouldNotContain(x => x.Id == missingConnectionId);
        var request = new UpdatePlexServerConnectionEndpointRequest
        {
            Id = missingConnectionId,
            PlexServerId = serverIds[0],
            Url = "https://missing.example.com:32400",
            Protocol = "HTTPS",
            Address = "missing.example.com",
            Port = 32400,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response!;
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Value.ShouldBeNull();
        connectionsAfter
            .Select(x => (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6))
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6)
                )
            );
    }

    [Test]
    public async Task ShouldRejectUpdateAndPreserveConnections_WhenConnectionWasGenerated()
    {
        // Arrange
        await SetupDatabase(44803, config =>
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
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);
        var request = new UpdatePlexServerConnectionEndpointRequest
        {
            Id = targetConnection.Id,
            PlexServerId = targetConnection.PlexServerId,
            Url = "https://replacement.example.com:32400",
            Protocol = "HTTPS",
            Address = "replacement.example.com",
            Port = 32400,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response!;
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Value.ShouldBeNull();
        connectionsAfter
            .Select(x => (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6))
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6)
                )
            );
    }

    [Test]
    public async Task ShouldRejectUpdateAndPreserveConnections_WhenRequestUsesWrongPlexServer()
    {
        // Arrange
        await SetupDatabase(44804, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var servers = await dbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetConnection = new PlexServerConnection
        {
            Id = 0,
            Protocol = "https",
            Address = "custom-owner.example.com",
            Port = 32400,
            Url = "https://custom-owner.example.com:32400",
            Local = false,
            Relay = false,
            IPv4 = false,
            IPv6 = false,
            IsCustom = true,
            PlexServerId = servers[0].Id,
        };
        dbContext.PlexServerConnections.Add(targetConnection);
        await dbContext.SaveChangesAsync(CancellationToken);

        var connectionsBefore = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
            ))
            .ToListAsync(CancellationToken);
        var serversBefore = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PreferredConnectionId })
            .ToListAsync(CancellationToken);
        var request = new UpdatePlexServerConnectionEndpointRequest
        {
            Id = targetConnection.Id,
            PlexServerId = servers[1].Id,
            Url = "https://replacement.example.com:32400",
            Protocol = "HTTPS",
            Address = "replacement.example.com",
            Port = 32400,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response!;
        var connectionsAfter = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => new ConnectionSnapshot(
                x.Id,
                x.Protocol,
                x.Address,
                x.Port,
                x.Url,
                x.Local,
                x.Relay,
                x.IPv4,
                x.IPv6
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
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Value.ShouldBeNull();
        connectionsAfter
            .Select(x => (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6))
            .ShouldBe(
                connectionsBefore.Select(x =>
                    (x.Id, x.Protocol, x.Address, x.Port, x.Url, x.Local, x.Relay, x.IPv4, x.IPv6)
                )
            );
        serversAfter.ShouldBe(serversBefore);
    }

    [Test]
    [Arguments("unchanged.example.com", false, false)]
    [Arguments("changed.example.com", true, false)]
    [Arguments("changed.PLEX.DIRECT", true, true)]
    [Arguments("changed.plex.direct.example.com", true, false)]
    public async Task ShouldPublishTelemetryOnlyForChanges_WhenSavingCustomConnection(
        string address,
        bool changed,
        bool relay
    )
    {
        // Arrange
        await SetupDatabase(44805, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var serverId = await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var connection = new PlexServerConnection
        {
            Protocol = "https",
            Address = "unchanged.example.com",
            Port = 32400,
            Url = "https://unchanged.example.com:32400",
            Local = false,
            Relay = false,
            IPv4 = false,
            IPv6 = false,
            PlexServerId = serverId,
            IsCustom = true,
        };
        dbContext.PlexServerConnections.Add(connection);
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();

        await dbContext.PlexServers.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.PreferredConnectionId, connection.Id),
            CancellationToken
        );
        var url = $"https://{address}:32400";
        var request = new UpdatePlexServerConnectionEndpointRequest
        {
            Id = connection.Id,
            PlexServerId = serverId,
            Url = $" {url} ",
            Protocol = "HTTPS",
            Address = address,
            Port = 32400,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var stored = await dbContext.PlexServerConnections.SingleAsync(x => x.Id == connection.Id, CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = endpointResult.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var value = result.Value.ShouldNotBeNull();
        value.IsPlexTvConnection.ShouldBe(relay);
        value.Type.ShouldBe(relay ? PlexConnectionTypes.PlexRelay : PlexConnectionTypes.Public);
        var expected = (connection.Id, serverId, "https", address, 32400, url, false, relay, false, false, true);
        (
            stored.Id,
            stored.PlexServerId,
            stored.Protocol,
            stored.Address,
            stored.Port,
            stored.Url,
            stored.Local,
            stored.Relay,
            stored.IPv4,
            stored.IPv6,
            stored.IsCustom
        ).ShouldBe(expected);
        (
            value.Id,
            value.PlexServerId,
            value.Protocol,
            value.Address,
            value.Port,
            value.Url,
            value.Local,
            value.Relay,
            value.IPv4,
            value.IPv6,
            value.IsCustom
        ).ShouldBe(expected);
        if (changed)
        {
            Mock.Mock<ITelemetry>()
                .Verify(
                    x =>
                        x.PlexConnectionChanged(
                            TelemetryAction.Update,
                            It.Is<PlexServerConnection>(updated =>
                                updated.Id == connection.Id
                                && updated.PlexServerId == serverId
                                && updated.Address == address
                                && updated.Url == url
                            ),
                            connection.Id
                        ),
                    Times.Once()
                );
        }
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(false, false, false)]
    public async Task ShouldKeepOnlyStatusForUnchangedUrls_WhenUpdatingCustomConnection(
        bool changeUrl,
        bool hasStatus,
        bool pathOnly
    )
    {
        // Arrange
        await SetupDatabase(44805, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
        });
        var dbContext = IDbContext;
        var connections = await dbContext.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = connections[0];
        var control = connections[1];
        await dbContext
            .PlexServerConnections.Where(x => x.Id == target.Id)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.IsCustom, true)
                        .SetProperty(x => x.Protocol, "https")
                        .SetProperty(x => x.Address, "proxy.example.com")
                        .SetProperty(x => x.Port, 32400)
                        .SetProperty(x => x.Url, "https://proxy.example.com:32400/plex-a"),
                CancellationToken
            );
        await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == target.PlexServerId)
            .ExecuteUpdateAsync(
                setters =>
                    setters.SetProperty(x => x.IsEnabled, true).SetProperty(x => x.PreferredConnectionId, target.Id),
                CancellationToken
            );
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, true),
            CancellationToken
        );
        if (!hasStatus)
        {
            await dbContext
                .PlexServerStatuses.Where(x => x.PlexServerConnectionId == target.Id)
                .ExecuteDeleteAsync(CancellationToken);
        }
        var statusesBefore = await dbContext
            .PlexServerStatuses.OrderBy(x => x.PlexServerConnectionId)
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexServerConnectionId,
                x.IsSuccessful,
                x.StatusCode,
                x.StatusMessage,
                x.LastChecked,
            })
            .ToListAsync(CancellationToken);
        int[] expectedStatusConnectionIds = hasStatus ? [target.Id, control.Id] : [control.Id];
        statusesBefore.Select(x => x.PlexServerConnectionId).ShouldBe(expectedStatusConnectionIds);
        statusesBefore.ShouldAllBe(x => x.IsSuccessful);
        var selectedBefore = await dbContext.ChoosePlexServerConnection(target.PlexServerId, CancellationToken);
        selectedBefore.IsSuccess.ShouldBeTrue();
        selectedBefore.Errors.Count.ShouldBe(0);
        selectedBefore.Value.Id.ShouldBe(hasStatus ? target.Id : control.Id);
        var address = changeUrl && !pathOnly ? "replacement.example.com" : "proxy.example.com";
        var expectedUrl = $"https://{address}:32400/{(pathOnly ? "plex-b" : "plex-a")}";
        var request = new UpdatePlexServerConnectionEndpointRequest
        {
            Id = target.Id,
            PlexServerId = target.PlexServerId,
            Url = $" {expectedUrl} ",
            Protocol = "https",
            Address = address,
            Port = 32400,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = endpointResult.Response;
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.Value.Id.ShouldBe(target.Id);
        result.Value.PlexServerId.ShouldBe(target.PlexServerId);
        result.Value.Url.ShouldBe(expectedUrl);
        result.Value.Protocol.ShouldBe(request.Protocol.ToLower());
        result.Value.Address.ShouldBe(request.Address);
        result.Value.Port.ShouldBe(request.Port);
        result.Value.IsCustom.ShouldBeTrue();
        result.Value.ChosenConnection.ShouldBe(!changeUrl && hasStatus);
        if (!changeUrl && hasStatus)
        {
            var status = result.Value.LatestConnectionStatus.ShouldNotBeNull();
            var expected = statusesBefore.Single(x => x.PlexServerConnectionId == target.Id);
            (
                status.Id,
                status.PlexServerId,
                status.PlexServerConnectionId,
                status.IsSuccessful,
                status.StatusCode,
                status.StatusMessage,
                status.LastChecked
            ).ShouldBe(
                (
                    expected.Id,
                    target.PlexServerId,
                    target.Id,
                    true,
                    expected.StatusCode,
                    expected.StatusMessage,
                    expected.LastChecked
                )
            );
        }
        else
            result.Value.LatestConnectionStatus.ShouldBeNull();
        using var verificationContext = IDbContext;
        var statusesAfter = await verificationContext
            .PlexServerStatuses.OrderBy(x => x.PlexServerConnectionId)
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexServerConnectionId,
                x.IsSuccessful,
                x.StatusCode,
                x.StatusMessage,
                x.LastChecked,
            })
            .ToListAsync(CancellationToken);
        statusesAfter.ShouldBe(
            changeUrl ? statusesBefore.Where(x => x.PlexServerConnectionId != target.Id).ToList() : statusesBefore
        );
        var persistedConnections = await verificationContext
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        persistedConnections.Select(x => x.Id).ShouldBe([target.Id, control.Id]);
        persistedConnections[0].Url.ShouldBe(expectedUrl);
        persistedConnections[0].IsOnline.ShouldBe(!changeUrl && hasStatus);
        persistedConnections[1].Url.ShouldBe(control.Url);
        persistedConnections[1].IsOnline.ShouldBeTrue();
        var preference = await verificationContext
            .PlexServers.Where(x => x.Id == target.PlexServerId)
            .Select(x => x.PreferredConnectionId)
            .SingleAsync(CancellationToken);
        preference.ShouldBe(target.Id);
        var selectedAfter = await verificationContext.ChoosePlexServerConnection(
            target.PlexServerId,
            CancellationToken
        );
        selectedAfter.IsSuccess.ShouldBeTrue();
        selectedAfter.Errors.Count.ShouldBe(0);
        selectedAfter.Value.Id.ShouldBe(!changeUrl && hasStatus ? target.Id : control.Id);
    }

    [Test]
    [Arguments(false, PlexServerDeletionState.Active)]
    [Arguments(true, PlexServerDeletionState.Pending)]
    [Arguments(true, PlexServerDeletionState.Deleting)]
    [Arguments(true, PlexServerDeletionState.Failed)]
    public async Task ShouldPreserveCustomConnectionAndHealth_WhenOwnerIsHidden(
        bool enabled,
        PlexServerDeletionState state
    )
    {
        await SetupDatabase(44811, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.OrderBy(x => x.Id).LastAsync(CancellationToken);
        await db
            .PlexServerConnections.Where(x => x.Id == target.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsCustom, true), CancellationToken);
        await db
            .PlexServers.Where(x => x.Id == target.PlexServerId)
            .ExecuteUpdateAsync(
                set =>
                    set.SetProperty(x => x.PreferredConnectionId, target.Id)
                        .SetProperty(x => x.IsEnabled, enabled)
                        .SetProperty(x => x.DeletionState, state),
                CancellationToken
            );
        var before = await db.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        before.Single(x => x.Id == target.Id).IsCustom.ShouldBeTrue();
        var health = await db
            .PlexServerStatuses.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.PlexServerConnectionId,
                x.IsSuccessful,
                x.LastChecked,
            })
            .ToListAsync(CancellationToken);
        health.Single(x => x.PlexServerConnectionId == target.Id).IsSuccessful.ShouldBeTrue();

        var response = await TestEndpointHandleAsync(
            new UpdatePlexServerConnectionEndpointRequest
            {
                Id = target.Id,
                PlexServerId = target.PlexServerId,
                Protocol = "https",
                Address = "replacement.example.test",
                Port = 443,
                Url = "https://replacement.example.test",
            }
        );

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result
            .Errors.Single()
            .Message.ShouldBe($"The entity of type PlexServerConnection with id {target.Id} could not be found");
        result.Value.ShouldBeNull();
        using var verify = IDbContext;
        var after = await verify.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.PlexServerId, x.IsCustom, x))
            .ShouldBe(before.Select(x => (x.Id, x.PlexServerId, x.IsCustom, x)));
        (
            await verify
                .PlexServerStatuses.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PlexServerConnectionId,
                    x.IsSuccessful,
                    x.LastChecked,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(health);
        (
            await verify
                .PlexServers.IgnoreIsEnabledAndDeletionStateFilters()
                .SingleAsync(x => x.Id == target.PlexServerId, CancellationToken)
        ).PreferredConnectionId.ShouldBe(target.Id);
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    private static UpdatePlexServerConnectionEndpointRequest CreateInvalidRequest(
        string invalidProperty,
        int connectionId,
        int serverId
    )
    {
        var request = new UpdatePlexServerConnectionEndpointRequest
        {
            Id = connectionId,
            PlexServerId = serverId,
            Url = "https://custom.example.com:32400",
            Protocol = "HTTPS",
            Address = "custom.example.com",
            Port = 32400,
        };
        return invalidProperty switch
        {
            nameof(UpdatePlexServerConnectionEndpointRequest.Id) => request with { Id = 0 },
            nameof(UpdatePlexServerConnectionEndpointRequest.PlexServerId) => request with { PlexServerId = 0 },
            nameof(UpdatePlexServerConnectionEndpointRequest.Url) => request with { Url = string.Empty },
            nameof(UpdatePlexServerConnectionEndpointRequest.Protocol) => request with { Protocol = string.Empty },
            nameof(UpdatePlexServerConnectionEndpointRequest.Address) => request with { Address = string.Empty },
            // Port is the remaining declared validator test case.
            _ => request with { Port = 0 },
        };
    }

    private sealed record ConnectionSnapshot(
        int Id,
        string Protocol,
        string Address,
        int Port,
        string Url,
        bool Local,
        bool Relay,
        // ReSharper disable once InconsistentNaming
        bool IPv4,
        // ReSharper disable once InconsistentNaming
        bool IPv6
    );
}
