namespace Reaparr.Application.UnitTests;

public class GetPlexServerConnectionByIdEndpointUnitTests
    : BaseEndpointUnitTest<
        GetPlexServerConnectionByIdEndpoint,
        GetPlexServerConnectionByIdEndpointRequest,
        PlexServerConnectionDTO
    >
{
    [Test]
    [Arguments(true, true, true)]
    [Arguments(true, true, false)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(false, true, true)]
    [Arguments(false, false, true)]
    [Arguments(null, true, true)]
    public async Task ShouldReturnOnlyRequestedStatusAndServerSelection(
        bool? online,
        bool siblingOnline,
        bool preferred
    )
    {
        await SetupDatabase(44814, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 2;
        });
        var db = IDbContext;
        var owner = await db.PlexServers.OrderBy(x => x.Id).LastAsync(CancellationToken);
        var connections = await db
            .PlexServerConnections.Where(x => x.PlexServerId == owner.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = connections[1];
        var sibling = connections[0];
        var preference = preferred ? target.Id : sibling.Id;
        await db
            .PlexServers.Where(x => x.Id == owner.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.PreferredConnectionId, preference), CancellationToken);
        await db
            .PlexServerStatuses.Where(x => x.PlexServerConnectionId == sibling.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsSuccessful, siblingOnline), CancellationToken);
        var targetStatus = db.PlexServerStatuses.Where(x => x.PlexServerConnectionId == target.Id);
        if (online is { } success)
            await targetStatus.ExecuteUpdateAsync(
                set =>
                    set.SetProperty(x => x.IsSuccessful, success)
                        .SetProperty(x => x.StatusCode, success ? 200 : 503)
                        .SetProperty(x => x.StatusMessage, "target probe"),
                CancellationToken
            );
        else
            (await targetStatus.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
        var expected = await targetStatus.SingleOrDefaultAsync(CancellationToken);
        (expected?.IsSuccessful).ShouldBe(online);

        var response = await TestEndpointHandleAsync(new GetPlexServerConnectionByIdEndpointRequest(target.Id));

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var body = response.Endpoint.HttpContext.Response.Body;
        body.Position = 0;
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<PlexServerConnectionDTO>>(
                body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var dto = result.Value.ShouldNotBeNull();
        (dto.Id, dto.PlexServerId, dto.Url, dto.Protocol, dto.Address, dto.Port, dto.IsCustom).ShouldBe(
            (target.Id, owner.Id, target.Url, target.Protocol, target.Address, target.Port, false)
        );
        (dto.Local, dto.Relay, dto.IPv4, dto.IPv6, dto.IsPlexTvConnection, dto.Type).ShouldBe(
            (false, false, true, false, false, PlexConnectionTypes.Public)
        );
        dto.ChosenConnection.ShouldBe(online == true && (preferred || !siblingOnline));
        if (expected is null)
            dto.LatestConnectionStatus.ShouldBeNull();
        else
        {
            var status = dto.LatestConnectionStatus.ShouldNotBeNull();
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
                    owner.Id,
                    target.Id,
                    expected.IsSuccessful,
                    expected.StatusCode,
                    "target probe",
                    expected.LastChecked
                )
            );
        }
        (
            await IDbContext.PlexServers.SingleAsync(x => x.Id == owner.Id, CancellationToken)
        ).PreferredConnectionId.ShouldBe(preference);
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, PlexServerDeletionState.Active)]
    [Arguments(false, PlexServerDeletionState.Active)]
    [Arguments(true, PlexServerDeletionState.Pending)]
    [Arguments(true, PlexServerDeletionState.Deleting)]
    [Arguments(true, PlexServerDeletionState.Failed)]
    public async Task ShouldReturnNotFound_WhenConnectionIsMissingOrOwnerIsHidden(
        bool enabled,
        PlexServerDeletionState state
    )
    {
        await SetupDatabase(44815, config =>
        {
            config.PlexServerCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var target = await db.PlexServerConnections.OrderBy(x => x.Id).LastAsync(CancellationToken);
        var id = target.Id;
        if (enabled && state == PlexServerDeletionState.Active)
            id++;
        else
            (
                await db
                    .PlexServers.Where(x => x.Id == target.PlexServerId)
                    .ExecuteUpdateAsync(
                        set => set.SetProperty(x => x.IsEnabled, enabled).SetProperty(x => x.DeletionState, state),
                        CancellationToken
                    )
            ).ShouldBe(1);

        var response = await TestEndpointHandleAsync(new GetPlexServerConnectionByIdEndpointRequest(id));

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var body = response.Endpoint.HttpContext.Response.Body;
        body.Position = 0;
        var result = (
            await JsonSerializer.DeserializeAsync<ResultDTO<PlexServerConnectionDTO>>(
                body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        result.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        result.IsSuccess.ShouldBeFalse();
        result
            .Errors.Single()
            .Message.ShouldBe($"The entity of type PlexServerConnection with id {id} could not be found");
        result.Successes.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldRejectNonPositiveConnectionId(int id)
    {
        var response = await TestEndpointHandleAsync(new GetPlexServerConnectionByIdEndpointRequest(id));

        response.IsValid.ShouldBeFalse();
        response
            .ValidationErrors.Single()
            .PropertyName.ShouldBe(nameof(GetPlexServerConnectionByIdEndpointRequest.PlexServerConnectionId));
        response.Response.ShouldBeNull();
    }
}
