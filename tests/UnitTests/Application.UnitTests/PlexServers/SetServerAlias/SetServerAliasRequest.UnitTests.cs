using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class SetServerAliasRequestUnitTests : BaseEndpointUnitTest<SetServerAlias, SetServerAliasRequest, BaseResultDTO>
{
    [Test]
    [Arguments(1, "", nameof(SetServerAliasRequest.ServerAlias))]
    [Arguments(1, " \t ", nameof(SetServerAliasRequest.ServerAlias))]
    [Arguments(0, "Alias", nameof(SetServerAliasRequest.PlexServerId))]
    [Arguments(-1, "Alias", nameof(SetServerAliasRequest.PlexServerId))]
    public async Task ShouldRejectInvalidAliasRequestWithoutChangingSettings(int serverId, string alias, string field)
    {
        // Arrange
        var request = new SetServerAliasRequest { PlexServerId = serverId, ServerAlias = alias };
        var settings = PlexServerSettingsModule.Create();

        // Act
        var result = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton<IServerSettingsModule>(settings)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Response.ShouldBeNull();
        result.ValidationErrors.Single().PropertyName.ShouldBe(field);
        settings.Data.ShouldBeEmpty();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, "OldAlias")]
    [Arguments(false, "OldAlias")]
    [Arguments(true, "newAlias")]
    [Arguments(true, "NewAlias")]
    [Arguments(true, "")]
    public async Task ShouldUpdateOnlyTargetSettingsAndReportActualAliasChanges(bool enabled, string previous)
    {
        // Arrange
        await SetupDatabase(91101, config => config.PlexServerCount = 2);
        var db = IDbContext;
        await db
            .PlexServers.Where(x => x.Id == 2)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.IsEnabled, enabled), CancellationToken);
        var servers = await db.PlexServers.IgnoreIsEnabledFilter().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        servers.Select(x => (x.Id, x.IsEnabled)).ShouldBe([(1, true), (2, enabled)]);
        var control = servers[0].MachineIdentifier;
        var target = servers[1].MachineIdentifier;
        var settings = PlexServerSettingsModule.Create();
        settings.SetServerName(control, "Control");
        if (previous != string.Empty)
            settings.SetServerName(target, previous);
        (settings.Data.SingleOrDefault(x => x.MachineIdentifier == target)?.PlexServerName).ShouldBe(
            previous == string.Empty ? null : previous
        );
        var request = new SetServerAliasRequest { PlexServerId = 2, ServerAlias = "NewAlias" };

        // Act
        var result = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton<IServerSettingsModule>(settings)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.Errors.Count.ShouldBe(0);
        settings
            .Data.Select(x => (x.MachineIdentifier, x.PlexServerName))
            .ShouldBe([(control, "Control"), (target, "NewAlias")]);
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x => x.PlexServerAliasChanged(2, target, "NewAlias"),
            previous == "NewAlias" ? Times.Never() : Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexServerDeletionState.Active, 9999)]
    [Arguments(PlexServerDeletionState.Pending, 2)]
    [Arguments(PlexServerDeletionState.Deleting, 2)]
    [Arguments(PlexServerDeletionState.Failed, 2)]
    public async Task ShouldLeaveSettingsUntouched_WhenServerIsMissingOrInDeletionState(
        PlexServerDeletionState state,
        int id
    )
    {
        // Arrange
        await SetupDatabase(91105, config => config.PlexServerCount = 2);
        var db = IDbContext;
        (
            await db
                .PlexServers.Where(x => x.Id == 2)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.DeletionState, state), CancellationToken)
        ).ShouldBe(1);
        var settings = PlexServerSettingsModule.Create();
        var request = new SetServerAliasRequest { PlexServerId = id, ServerAlias = "Alias" };

        // Act
        var result = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton<IServerSettingsModule>(settings)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        response.Errors.Count.ShouldBe(1);
        settings.Data.ShouldBeEmpty();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }
}
