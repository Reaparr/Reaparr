namespace Reaparr.Application.UnitTests;

public class UpdatePlexAccountByIdEndpointUnitTests
    : BaseEndpointUnitTest<
        UpdatePlexAccountByIdEndpoint,
        UpdatePlexAccountByIdEndpointRequest,
        ResultDTO<PlexAccountDTO>
    >
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldIgnoreClientSubscriptionAndClearOnlyOnUnvalidatedReplacement(bool replace)
    {
        await SetupDatabase(93218, config => config.PlexAccountCount = 1);
        await IDbContext.PlexAccounts.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
            CancellationToken
        );
        var dto = (await IDbContext.PlexAccounts.SingleAsync(CancellationToken)).ToDTO();
        dto.DisplayName = "updated";
        dto.SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass;
        if (replace)
        {
            dto.Password = string.Empty;
            dto.CustomAuthenticationToken = "replacement-token";
            Mock.SetupCommand(It.IsAny<ValidatePlexTokenCommand>)
                .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unavailable"));
        }

        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.Response.ShouldNotBeNull().Value.ShouldNotBeNull().DisplayName.ShouldBe("updated");
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        saved.DisplayName.ShouldBe("updated");
        saved.SubscriptionStatus.ShouldBe(replace ? PlexSubscriptionStatus.Unknown : PlexSubscriptionStatus.PlexPass);
    }

    [Test]
    public async Task ShouldReturnConflictWithoutReportingUpdate_WhenCredentialsChangeDuringValidation()
    {
        // Arrange
        await SetupDatabase(93219, config => config.PlexAccountCount = 1);
        var dto = (await IDbContext.PlexAccounts.SingleAsync(CancellationToken)).ToDTO();
        dto.Password = string.Empty;
        dto.CustomAuthenticationToken = "superseded-token";
        dto.DisplayName = "Superseded edit";
        Mock.SetupCommand(It.IsAny<ValidatePlexTokenCommand>)
            .Returns(async () =>
            {
                await IDbContext
                    .PlexAccounts.Where(x => x.Id == dto.Id)
                    .ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(x => x.AuthenticationToken, "newer-token")
                                .SetProperty(x => x.DisplayName, "Newer edit")
                                .SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
                        CancellationToken
                    );
                return Result.Fail<ValidatePlexTokenCommandResult>("Unavailable");
            });

        // Act
        var result = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        result.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Count.ShouldBe(1);
        response.Value.ShouldBeNull();
        var saved = await IDbContext.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        saved.GetAuthToken.ShouldBe("newer-token");
        saved.DisplayName.ShouldBe("Newer edit");
        saved.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
        Mock.Mock<ITelemetry>()
            .Verify(x => x.PlexAccountChanged(TelemetryAction.Update, dto.Id, It.IsAny<PlexAccount>()), Times.Never);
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
}
