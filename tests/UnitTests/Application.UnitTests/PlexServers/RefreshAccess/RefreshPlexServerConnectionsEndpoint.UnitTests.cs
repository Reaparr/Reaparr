namespace Reaparr.Application.UnitTests;

public class RefreshPlexServerConnectionsEndpointUnitTests
    : BaseEndpointUnitTest<RefreshPlexServerConnectionsEndpoint, RefreshPlexServerConnectionsEndpointRequest>
{
    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldRejectRequest_WhenPlexServerIdIsNonPositive(int plexServerId)
    {
        // Arrange
        var request = new RefreshPlexServerConnectionsEndpointRequest(plexServerId);

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeFalse();
        outcome.ValidationErrors.Single().PropertyName.ShouldBe(nameof(request.PlexServerId));
        outcome.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, true, 2)]
    [Arguments(false, true, 1)]
    [Arguments(true, false, 1)]
    public async Task ShouldPreferNonMainAccountOnlyWhenEnabledAndLinkedToRequestedServer(
        bool enabled,
        bool linked,
        int selectedId
    )
    {
        // Arrange
        await SetupDatabase(90232, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 2;
        });
        var db = IDbContext;
        await db
            .PlexAccounts.Where(x => x.Id == 2)
            .ExecuteUpdateAsync(
                set => set.SetProperty(x => x.IsMain, false).SetProperty(x => x.IsEnabled, enabled),
                CancellationToken
            );
        if (!linked)
            await db
                .PlexAccountServers.Where(x => x.PlexServerId == 2 && x.PlexAccountId == 2)
                .ExecuteDeleteAsync(CancellationToken);
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        accounts.Select(x => (x.Id, x.IsMain, x.IsEnabled)).ShouldBe([(1, true, true), (2, false, enabled)]);
        var grants = await db
            .PlexAccountServers.OrderBy(x => x.PlexServerId)
            .ThenBy(x => x.PlexAccountId)
            .ToArrayAsync(CancellationToken);
        grants.Where(x => x.PlexServerId == 1).Select(x => x.PlexAccountId).ShouldBe([1, 2]);
        grants.Where(x => x.PlexServerId == 2).Select(x => x.PlexAccountId).ShouldBe(linked ? new[] { 1, 2 } : [1]);
        var refresh = Result.Ok(
            new List<RefreshPlexAccountAccessRapportDTO>
            {
                new(selectedId, accounts.Single(x => x.Id == selectedId).DisplayName),
            }
        );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(new RefreshPlexAccountAccessCommand(selectedId, TelemetryTrigger.Manual), CancellationToken)
            )
            .ReturnsAsync(refresh)
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new RefreshPlexServerConnectionsEndpointRequest(2));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = await ReadResponseAsync(outcome.Endpoint);
        response.IsSuccess.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.Errors.Count.ShouldBe(0);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x => x.PlexAccessRefreshRequested(TelemetryScope.Account, refresh, selectedId, 2, 0),
            Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexServerDeletionState.Pending, 1)]
    [Arguments(PlexServerDeletionState.Deleting, 1)]
    [Arguments(PlexServerDeletionState.Failed, 1)]
    [Arguments(PlexServerDeletionState.Active, 99)]
    public async Task ShouldReturnNotFoundWithoutRefreshingAccounts_WhenServerIsMissingOrDeleting(
        PlexServerDeletionState state,
        int id
    )
    {
        // Arrange
        await SetupDatabase(90236, config => config.PlexAccountCount = 1);
        var db = IDbContext;
        (
            await db
                .PlexServers.Where(x => x.Id == 1)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.DeletionState, state), CancellationToken)
        ).ShouldBe(1);
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        (grant.PlexServerId, grant.PlexAccountId).ShouldBe((1, 1));

        // Act
        var outcome = await TestEndpointHandleAsync(new RefreshPlexServerConnectionsEndpointRequest(id));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var response = await ReadResponseAsync(outcome.Endpoint);
        response.IsSuccess.ShouldBeFalse();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        response.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexAccessRefreshRequested(
                    TelemetryScope.Account,
                    It.Is<ResultBase>(r =>
                        r.IsFailed && r.Errors.Count == 1 && r.HasStatusCode(StatusCodes.Status404NotFound)
                    ),
                    null,
                    id,
                    0
                ),
            Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0)]
    [Arguments(2)]
    public async Task ShouldFailWithoutDispatch_WhenNoEnabledAccountHasAccess(int accountCount)
    {
        // Arrange
        await SetupDatabase(90233, config => config.PlexAccountCount = accountCount);
        var db = IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        (
            await db.PlexAccounts.ExecuteUpdateAsync(set => set.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(accountCount);
        (
            await db
                .PlexAccountServers.Where(x => x.PlexServerId == serverId)
                .OrderBy(x => x.PlexAccountId)
                .Select(x => x.PlexAccountId)
                .ToArrayAsync(CancellationToken)
        ).ShouldBe(Enumerable.Range(1, accountCount).ToArray());

        // Act
        var outcome = await TestEndpointHandleAsync(new RefreshPlexServerConnectionsEndpointRequest(serverId));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var response = await ReadResponseAsync(outcome.Endpoint);
        response.IsSuccess.ShouldBeFalse();
        response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var message = response.Errors.Single().Message;
        message.ShouldContain(accountCount == 0 ? "no PlexAccounts" : "no enabled accounts");
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexAccessRefreshRequested(
                    TelemetryScope.Account,
                    It.Is<ResultBase>(r => r.IsFailed && r.Errors.Single().Message == message),
                    null,
                    serverId,
                    0
                ),
            Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveFailedOrCancelledRefreshInResponseAndTelemetry(bool cancelled)
    {
        // Arrange
        await SetupDatabase(90234, config => config.PlexAccountCount = 1);
        var grant = await IDbContext.PlexAccountServers.SingleAsync(CancellationToken);
        var refresh = (
            cancelled
                ? ResultExtensions.TaskIsCancelled("account-refresh")
                : ResultExtensions.Create503ServiceUnavailableResult("account-refresh unavailable")
        ).ToResult<List<RefreshPlexAccountAccessRapportDTO>>();
        refresh.IsCancelled.ShouldBe(cancelled);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    new RefreshPlexAccountAccessCommand(grant.PlexAccountId, TelemetryTrigger.Manual),
                    CancellationToken
                )
            )
            .ReturnsAsync(refresh)
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(
            new RefreshPlexServerConnectionsEndpointRequest(grant.PlexServerId)
        );

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(
            cancelled ? StatusCodes.Status500InternalServerError : StatusCodes.Status503ServiceUnavailable
        );
        var response = await ReadResponseAsync(outcome.Endpoint);
        response.IsSuccess.ShouldBeFalse();
        response.StatusCode.ShouldBe(outcome.StatusCode);
        response.Errors.Single().Message.ShouldBe(refresh.Errors.Single().Message);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexAccessRefreshRequested(
                    TelemetryScope.Account,
                    refresh,
                    grant.PlexAccountId,
                    grant.PlexServerId,
                    0
                ),
            Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    private static async Task<BaseResultDTO> ReadResponseAsync(RefreshPlexServerConnectionsEndpoint endpoint)
    {
        endpoint.HttpContext.Response.Body.Position = 0;
        return (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
    }
}
