namespace Reaparr.Application.UnitTests;

public class CreatePlexAccountEndpointUnitTests
    : BaseEndpointUnitTest<CreatePlexAccountEndpoint, CreatePlexAccountEndpointRequest, ResultDTO<PlexAccountDTO>>
{
    [Test]
    [Arguments("", 2)]
    [Arguments("abcd", 1)]
    public async Task ShouldRejectInvalidCredentialToken_EvenWhenCustomTokenIsPresent(string token, int errorCount)
    {
        await SetupDatabase(353);
        var request = new CreatePlexAccountEndpointRequest
        {
            DisplayName = "Account",
            Username = "username",
            Password = "password",
            IsEnabled = true,
            IsMain = true,
            IsValidated = true,
            ValidatedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            SubscriptionStatus = PlexSubscriptionStatus.None,
            Uuid = "external-id",
            PlexId = 123,
            Email = "user@example.test",
            Title = "User",
            ClientId = "client-id",
            Is2Fa = false,
            CustomAuthenticationToken = "unused-token",
            AuthenticationToken = token,
        };

        var response = await TestEndpointHandleAsync(request);

        response.IsValid.ShouldBeFalse();
        response
            .ValidationErrors.Select(x => x.PropertyName)
            .ShouldBe(Enumerable.Repeat(nameof(request.AuthenticationToken), errorCount));
        response.Response.ShouldBeNull();
        (await IDbContext.PlexAccounts.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Arguments(false, false)]
    public async Task CreatePlexAccountAsync_ShouldSuccessResult_WhenAccountIsValid(bool enabled, bool inspectionFails)
    {
        // Arrange
        var seed = new Seed(352);
        await SetupDatabase(seed);
        var newAccount = FakeData.GetPlexAccount(seed).Generate();

        var createPlexAccountDTO = new CreatePlexAccountEndpointRequest
        {
            DisplayName = newAccount.DisplayName,
            Username = newAccount.Username,
            Password = newAccount.Password,
            IsEnabled = enabled,
            IsMain = newAccount.IsMain,
            IsValidated = newAccount.IsValidated,
            ValidatedAt = newAccount.ValidatedAt,
            SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass,
            Uuid = newAccount.Uuid,
            PlexId = newAccount.PlexId,
            Email = newAccount.Email,
            Title = newAccount.Title,
            ClientId = newAccount.ClientId,
            Is2Fa = newAccount.Is2Fa,
            CustomAuthenticationToken = newAccount.CustomAuthenticationToken,
            AuthenticationToken = newAccount.AuthenticationToken,
        };

        (await IDbContext.PlexAccounts.AnyAsync(CancellationToken)).ShouldBeFalse();
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(It.IsAny<InspectAllPlexServersByAccountIdCommand>(), CancellationToken))
            .ReturnsAsync(inspectionFails ? Result.Fail("Inspection failed") : Result.Ok())
            .Verifiable(enabled ? Times.Once() : Times.Never());
        var notifications = Mock.Mock<INotificationHubService>();
        notifications
            .Setup(x => x.SendPlexServerDiscoveryFailedAsync(It.Is<int>(id => id > 0)))
            .Returns(Task.CompletedTask)
            .Verifiable(inspectionFails ? Times.Once() : Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(createPlexAccountDTO);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status201Created);
        var result = endpointResult.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((true, 0, StatusCodes.Status201Created));
        var account = result.Value.ShouldNotBeNull();
        var createdAccount = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        createdAccount.Id.ShouldBeGreaterThan(0);
        (account.IsEnabled, createdAccount.IsEnabled).ShouldBe((enabled, enabled));
        (account.Id, account.Uuid, account.DisplayName).ShouldBe(
            (createdAccount.Id, newAccount.Uuid, newAccount.DisplayName)
        );
        (createdAccount.Uuid, createdAccount.GetAuthToken).ShouldBe((newAccount.Uuid, newAccount.AuthenticationToken));
        createdAccount.Username.ShouldBe(newAccount.Username);
        createdAccount.IsValidated.ShouldBeTrue();
        createdAccount.ValidatedAt.ShouldBe(newAccount.ValidatedAt);
        account.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.RemoteWatchPass);
        createdAccount.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.RemoteWatchPass);

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Never);

        commands.Verify();
        commands.Verify(
            x => x.Send(new InspectAllPlexServersByAccountIdCommand(createdAccount.Id), CancellationToken),
            enabled ? Times.Once() : Times.Never()
        );
        commands.VerifyNoOtherCalls();
        notifications.Verify();
        notifications.Verify(
            x => x.SendPlexServerDiscoveryFailedAsync(createdAccount.Id),
            inspectionFails ? Times.Once : Times.Never
        );
        notifications.VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccountChanged(
                        TelemetryAction.Create,
                        createdAccount.Id,
                        It.Is<PlexAccount?>(a => a != null && a.Id == createdAccount.Id && a.Uuid == newAccount.Uuid)
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task CreatePlexAccountAsync_ShouldFailedResult_WhenAccountUsernameExistenceCheckFailed()
    {
        // Arrange
        await SetupDatabase(234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var newAccount = FakeData.GetPlexAccount(235).Generate();
        newAccount.Uuid.ShouldNotBe(plexAccount.Uuid);

        var createPlexAccountDTO = new CreatePlexAccountEndpointRequest
        {
            DisplayName = newAccount.DisplayName,
            Username = plexAccount.Username,
            Password = newAccount.Password,
            IsEnabled = newAccount.IsEnabled,
            IsMain = newAccount.IsMain,
            IsValidated = newAccount.IsValidated,
            ValidatedAt = newAccount.ValidatedAt,
            SubscriptionStatus = PlexSubscriptionStatus.None,
            Uuid = newAccount.Uuid,
            PlexId = newAccount.PlexId,
            Email = newAccount.Email,
            Title = newAccount.Title,
            ClientId = newAccount.ClientId,
            Is2Fa = newAccount.Is2Fa,
            CustomAuthenticationToken = newAccount.CustomAuthenticationToken,
            AuthenticationToken = newAccount.AuthenticationToken,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(createPlexAccountDTO);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var result = endpointResult.Response.ShouldNotBeNull();
        (result.IsSuccess, result.StatusCode).ShouldBe((false, StatusCodes.Status400BadRequest));
        result.Errors.Single().Message.ShouldContain("username");
        result.Value.ShouldBeNull();
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (saved.Id, saved.Username, saved.Uuid, saved.GetAuthToken).ShouldBe(
            (plexAccount.Id, plexAccount.Username, plexAccount.Uuid, plexAccount.GetAuthToken)
        );
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<InspectAllPlexServersByAccountIdCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }
}
