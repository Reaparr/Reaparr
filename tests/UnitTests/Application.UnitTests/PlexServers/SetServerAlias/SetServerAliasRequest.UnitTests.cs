using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class SetServerAliasRequestUnitTests : BaseEndpointUnitTest<SetServerAlias, SetServerAliasRequest, BaseResultDTO>
{
    [Test]
    public async Task ShouldRejectEmptyAlias_WhenSettingServerAlias()
    {
        // Arrange
        var request = new SetServerAliasRequest { PlexServerId = 1, ServerAlias = string.Empty };

        // Act
        var result = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton(_ => Mock.Mock<IServerSettingsModule>().Object)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Response.ShouldBeNull();
        result.ValidationResult.ShouldNotBeNull();
        result.ValidationResult.Errors.ShouldContain(x => x.PropertyName == nameof(SetServerAliasRequest.ServerAlias));
    }

    [Test]
    public async Task ShouldRejectWhitespaceAlias_WhenSettingServerAlias()
    {
        // Arrange
        var request = new SetServerAliasRequest { PlexServerId = 1, ServerAlias = "   " };

        // Act
        var result = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton(_ => Mock.Mock<IServerSettingsModule>().Object)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Response.ShouldBeNull();
        result.ValidationResult.ShouldNotBeNull();
        result.ValidationResult.Errors.ShouldContain(x => x.PropertyName == nameof(SetServerAliasRequest.ServerAlias));
    }

    [Test]
    public async Task ShouldSetAliasAndReportTelemetry_WhenAliasChanges()
    {
        // Arrange
        await SetupDatabase(91101, config => config.PlexServerCount = 1);
        var server = await IDbContext.PlexServers.IgnoreIsEnabledFilter().SingleAsync(CancellationToken);
        var machineIdentifier = server.MachineIdentifier;

        string? currentAlias = null;
        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetServerNameAlias(machineIdentifier))
            .Returns(() => currentAlias ?? "OldAlias")
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.SetServerName(machineIdentifier, "NewAlias"))
            .Callback<string, string>((_, alias) => currentAlias = alias)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Invocations.Clear();
        Mock.Mock<ITelemetry>()
            .Setup(x => x.PlexServerAliasChanged(server.Id, machineIdentifier, "NewAlias"))
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetServerAliasRequest { PlexServerId = server.Id, ServerAlias = "NewAlias" },
            services => services.AddSingleton(_ => Mock.Mock<IServerSettingsModule>().Object)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeTrue();
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldNotReportTelemetry_WhenAliasIsUnchanged()
    {
        // Arrange
        await SetupDatabase(91102, config => config.PlexServerCount = 1);
        var server = await IDbContext.PlexServers.IgnoreIsEnabledFilter().SingleAsync(CancellationToken);
        var machineIdentifier = server.MachineIdentifier;

        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetServerNameAlias(machineIdentifier))
            .Returns("SameAlias")
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.SetServerName(machineIdentifier, "SameAlias"))
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Invocations.Clear();

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetServerAliasRequest { PlexServerId = server.Id, ServerAlias = "SameAlias" },
            services => services.AddSingleton(_ => Mock.Mock<IServerSettingsModule>().Object)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeTrue();
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerAliasChanged(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenServerDoesNotExist()
    {
        // Arrange
        await SetupDatabase(91103, config => config.PlexServerCount = 0);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SetServerAliasRequest { PlexServerId = 9999, ServerAlias = "Alias" },
            services => services.AddSingleton(_ => Mock.Mock<IServerSettingsModule>().Object)
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<IServerSettingsModule>()
            .Verify(x => x.SetServerName(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerAliasChanged(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()),
                Times.Never()
            );
    }
}
