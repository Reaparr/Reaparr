namespace Reaparr.Application.UnitTests;

public class CreatePlexServerConnectionEndpointUnitTests
    : BaseEndpointUnitTest<
        CreatePlexServerConnectionEndpoint,
        CreatePlexServerConnectionEndpointRequest,
        ResultDTO<PlexServerConnectionDTO>
    >
{
    [Test]
    [Arguments(true, PlexServerDeletionState.Active)]
    [Arguments(false, PlexServerDeletionState.Active)]
    [Arguments(true, PlexServerDeletionState.Pending)]
    [Arguments(true, PlexServerDeletionState.Deleting)]
    [Arguments(true, PlexServerDeletionState.Failed)]
    public async Task ShouldNotCreateConnection_WhenServerIsMissingOrHidden(bool enabled, PlexServerDeletionState state)
    {
        await SetupDatabase(44812, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var serverId = await db.PlexServers.MaxAsync(x => x.Id, CancellationToken);
        if (enabled && state == PlexServerDeletionState.Active)
            serverId++;
        else
            (
                await db
                    .PlexServers.Where(x => x.Id == serverId)
                    .ExecuteUpdateAsync(
                        set => set.SetProperty(x => x.IsEnabled, enabled).SetProperty(x => x.DeletionState, state),
                        CancellationToken
                    )
            ).ShouldBe(1);
        (await db.PlexServers.AnyAsync(x => x.Id == serverId, CancellationToken)).ShouldBeFalse();
        var before = await db.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        before.Count.ShouldBe(2);

        var response = await TestEndpointHandleAsync(Request(serverId));

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        result.Errors.Single().Message.ShouldBe($"The entity of type PlexServer with id {serverId} could not be found");
        result.Successes.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        var after = await IDbContext.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.PlexServerId, x.IsCustom, x))
            .ShouldBe(before.Select(x => (x.Id, x.PlexServerId, x.IsCustom, x)));
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("[::1]", "[::1]", false, true, PlexConnectionTypes.Local)]
    [Arguments("::1", "[::1]", false, true, PlexConnectionTypes.Local)]
    [Arguments("fc00::1", "[fc00::1]", false, true, PlexConnectionTypes.Local)]
    [Arguments("fd12::1", "[fd12::1]", false, true, PlexConnectionTypes.Local)]
    [Arguments("2001:db8::1", "[2001:db8::1]", false, true, PlexConnectionTypes.Public)]
    [Arguments("127.0.0.2", "127.0.0.2", true, false, PlexConnectionTypes.Local)]
    [Arguments("127.255.255.255", "127.255.255.255", true, false, PlexConnectionTypes.Local)]
    [Arguments("128.0.0.1", "128.0.0.1", true, false, PlexConnectionTypes.Public)]
    [Arguments("edge.PLEX.DIRECT", "edge.PLEX.DIRECT", false, false, PlexConnectionTypes.PlexRelay)]
    [Arguments("edge.plex.direct.test", "edge.plex.direct.test", false, false, PlexConnectionTypes.Public)]
    public async Task ShouldClassifyUntestedCustomConnectionByHost_WhenUsingDefaultHttpsPort(
        string address,
        string host,
        bool ipv4,
        bool ipv6,
        PlexConnectionTypes type
    )
    {
        await SetupDatabase(44813, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var before = await db.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var serverId = before.Last().PlexServerId;
        before.First().PlexServerId.ShouldNotBe(serverId);
        var url = $"https://{host}/plex/";
        var request = Request(serverId) with { Address = address, Url = $"  {url}  " };

        var response = await TestEndpointHandleAsync(request);

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status201Created);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        result.Successes.Count.ShouldBe(1);
        var value = result.Value.ShouldNotBeNull();
        value.Id.ShouldBeGreaterThan(0);
        before.ShouldNotContain(x => x.Id == value.Id);
        var local = type == PlexConnectionTypes.Local;
        var relay = type == PlexConnectionTypes.PlexRelay;
        var expected = (serverId, "https", address, 443, url, true, local, relay, ipv4, ipv6);
        (
            value.PlexServerId,
            value.Protocol,
            value.Address,
            value.Port,
            value.Url,
            value.IsCustom,
            value.Local,
            value.Relay,
            value.IPv4,
            value.IPv6
        ).ShouldBe(expected);
        value.Type.ShouldBe(type);
        value.IsPlexTvConnection.ShouldBe(relay);
        value.ChosenConnection.ShouldBeFalse();
        value.LatestConnectionStatus.ShouldBeNull();
        using var verify = IDbContext;
        var after = await verify
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        after
            .Where(x => x.Id != value.Id)
            .Select(x => (x.Id, x.PlexServerId, x.IsCustom, x))
            .ShouldBe(before.Select(x => (x.Id, x.PlexServerId, x.IsCustom, x)));
        var stored = after.Single(x => x.Id == value.Id);
        (
            stored.PlexServerId,
            stored.Protocol,
            stored.Address,
            stored.Port,
            stored.Url,
            stored.IsCustom,
            stored.Local,
            stored.Relay,
            stored.IPv4,
            stored.IPv6
        ).ShouldBe(expected);
        stored.LatestConnectionStatus.ShouldBeNull();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexConnectionChanged(
                        TelemetryAction.Create,
                        It.Is<PlexServerConnection>(c =>
                            c.Id == value.Id
                            && c.PlexServerId == serverId
                            && c.IsCustom
                            && c.Url == value.Url
                            && c.IPv4 == ipv4
                            && c.IPv6 == ipv6
                            && c.Local == local
                            && c.Relay == relay
                            && c.Type == type
                        ),
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRollBackAndNotReportCreation_WhenCustomConnectionInsertFails()
    {
        await SetupDatabase(44814, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var before = await db.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var serverId = before.Last().PlexServerId;
        before.First().PlexServerId.ShouldNotBe(serverId);
        await ((DbContext)db).Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectCustomConnection AFTER INSERT ON PlexServerConnections WHEN NEW.IsCustom = 1 "
                + "BEGIN SELECT RAISE(ABORT, 'Custom connection insert failed'); END;",
            CancellationToken
        );

        var response = await TestEndpointHandleAsync(Request(serverId));

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var result = response.Response.ShouldNotBeNull();
        result.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Successes.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        using var verify = IDbContext;
        var after = await verify.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.PlexServerId, x.IsCustom, x))
            .ShouldBe(before.Select(x => (x.Id, x.PlexServerId, x.IsCustom, x)));
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    private static CreatePlexServerConnectionEndpointRequest Request(int serverId) =>
        new()
        {
            PlexServerId = serverId,
            Url = "  https://[::1]/plex/  ",
            Protocol = "HTTPS",
            Address = "[::1]",
            Port = 443,
        };
}
