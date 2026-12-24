namespace Reaparr.Application.UnitTests;

public class UpdatePlexAccountByIdEndpointUnitTests
    : BaseEndpointUnitTest<
        UpdatePlexAccountByIdEndpoint,
        UpdatePlexAccountByIdEndpointRequest,
        ResultDTO<PlexAccountDTO>
    >
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldIgnoreClientSubscriptionAndResetOnlyWhenEffectiveTokenChanges(bool tokenOnly, bool replace)
    {
        await SetupDatabase(93218, config => config.PlexAccountCount = 1);
        await IDbContext.PlexAccounts.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
            CancellationToken
        );
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var expectedToken = replace ? "replacement-token" : original.AuthenticationToken;
        if (tokenOnly)
            original.AuthenticationToken = string.Empty;
        var dto = original.ToDTO();
        dto.DisplayName = "updated";
        dto.SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass;
        if (tokenOnly)
        {
            dto.Username = string.Empty;
            dto.Password = string.Empty;
            dto.CustomAuthenticationToken = expectedToken;
        }

        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var account = response.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        var expected = replace ? PlexSubscriptionStatus.Unknown : PlexSubscriptionStatus.PlexPass;
        account.DisplayName.ShouldBe("updated");
        account.SubscriptionStatus.ShouldBe(expected);
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        saved.DisplayName.ShouldBe("updated");
        saved.GetAuthToken.ShouldBe(expectedToken);
        saved.SubscriptionStatus.ShouldBe(expected);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public void UpdatePlexAccountByIdEndpointRequestValidator_ShouldRejectNullPlexAccountDto()
    {
        // Arrange
        var validator = new UpdatePlexAccountByIdEndpointRequestValidator();
        var request = new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = null };

        // Act
        var result = validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(x => x.PropertyName == nameof(UpdatePlexAccountByIdEndpointRequest.PlexAccountDTO));
    }

    [Test]
    public async Task ShouldEmitAccountChangedTelemetry_WhenAccountIsUpdated()
    {
        // Arrange
        await SetupDatabase(93219, config => config.PlexAccountCount = 1);
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var dto = original.ToDTO();
        dto.DisplayName = "renamed";
        Mock.Mock<ITelemetry>().Invocations.Clear();

        // Act
        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var account = response.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        account.DisplayName.ShouldBe("renamed");
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccountChanged(
                        TelemetryAction.Update,
                        original.Id,
                        It.Is<PlexAccount?>(a => a != null && a.Id == original.Id && a.DisplayName == "renamed")
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenAccountDoesNotExist()
    {
        // Arrange
        await SetupDatabase(93220, config => config.PlexAccountCount = 1);
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var dto = original.ToDTO();
        dto.Id = 9999;
        Mock.Mock<ITelemetry>().Invocations.Clear();

        // Act
        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        response.Response.ShouldNotBeNull();
        response.Response!.IsSuccess.ShouldBeFalse();
        response.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );
    }
}
