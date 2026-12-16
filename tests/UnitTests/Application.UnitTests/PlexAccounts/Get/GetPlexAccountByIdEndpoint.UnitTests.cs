namespace Reaparr.Application.UnitTests;

public class GetPlexAccountByIdEndpointUnitTests
    : BaseEndpointUnitTest<GetPlexAccountByIdEndpoint, GetPlexAccountByIdEndpointRequest, ResultDTO<PlexAccountDTO>>
{
    [Test]
    public async Task ShouldFailValidationWithoutCallingPlexApi_WhenAccountIdIsNotPositive()
    {
        // Arrange
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(0));

        // Assert
        endpointResult.IsValid.ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturn404WithoutCallingPlexApi_WhenAccountDoesNotExist()
    {
        // Arrange
        await SetupDatabase(81101, config => config.PlexAccountCount = 1);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(99999));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnLiveSubscriptionDetails_WhenTokenValidationSucceeds()
    {
        // Arrange
        await SetupDatabase(81102, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var subscribedAt = new DateTime(2023, 8, 15, 0, 0, 0, DateTimeKind.Utc);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        ClientId = account.ClientId,
                        Username = account.Username,
                        Email = account.Email,
                        Title = account.Title,
                        PlexId = account.PlexId,
                        Uuid = account.Uuid,
                        AuthenticationToken = account.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = false,
                        SubscriptionStatus = PlexSubscriptionStatus.Active,
                        HasPlexPass = true,
                        HasRemoteWatchPass = false,
                        SubscriptionDescription = "Plex Pass",
                        SubscriptionPlan = "lifetime",
                        SubscribedAt = subscribedAt,
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(account.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        value.Id.ShouldBe(account.Id);
        value.IsValidated.ShouldBe(account.IsValidated);
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Active);
        value.HasPlexPass.ShouldBeTrue();
        value.HasRemoteWatchPass.ShouldBeFalse();
        value.SubscriptionDescription.ShouldBe("Plex Pass");
        value.SubscriptionPlan.ShouldBe("lifetime");
        value.SubscribedAt.ShouldBe(subscribedAt);

        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReportRejectedTokenWithoutChangingStoredValidation_WhenPlexReturns401()
    {
        // Arrange
        await SetupDatabase(81103, config => config.PlexAccountCount = 2);
        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = accounts[0];
        var control = accounts[1];
        target.IsValidated.ShouldBeTrue();
        control.IsValidated.ShouldBeTrue();

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == target.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(target.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        value.IsValidated.ShouldBeFalse();
        value.ValidatedAt.ShouldBeNull();
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        value.HasPlexPass.ShouldBeFalse();
        value.HasRemoteWatchPass.ShouldBeFalse();

        var persisted = await dbContext
            .PlexAccounts.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.IsValidated,
                x.ValidatedAt,
            })
            .ToListAsync(CancellationToken);
        persisted[0].Id.ShouldBe(target.Id);
        persisted[0].IsValidated.ShouldBeTrue();
        persisted[0].ValidatedAt.ShouldBe(target.ValidatedAt);
        persisted[1].Id.ShouldBe(control.Id);
        persisted[1].IsValidated.ShouldBeTrue();
        persisted[1].ValidatedAt.ShouldBe(control.ValidatedAt);

        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldNotBroadcastRefresh_WhenAccountWasAlreadyInvalidatedAndPlexReturns401()
    {
        // Arrange
        await SetupDatabase(81104, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        await dbContext
            .PlexAccounts.Where(x => x.Id == account.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsValidated, false).SetProperty(x => x.ValidatedAt, (DateTime?)null),
                CancellationToken
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(account.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var value = endpointResult.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        value.IsValidated.ShouldBeFalse();
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);

        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReturnUnknownAndKeepAccountValidated_WhenPlexLookupTimesOut()
    {
        // Arrange
        await SetupDatabase(81105, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        account.IsValidated.ShouldBeTrue();

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Timeout").Add408RequestTimeoutError())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(account.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        value.IsValidated.ShouldBeTrue();
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);

        var persisted = await dbContext.PlexAccounts.SingleAsync(x => x.Id == account.Id, CancellationToken);
        persisted.IsValidated.ShouldBeTrue();
        persisted.ValidatedAt.ShouldBe(account.ValidatedAt);

        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldSkipPlexLookup_WhenAccountHasNoAuthToken()
    {
        // Arrange
        await SetupDatabase(81106, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        await dbContext
            .PlexAccounts.Where(x => x.Id == account.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.AuthenticationToken, string.Empty)
                        .SetProperty(x => x.CustomAuthenticationToken, string.Empty),
                CancellationToken
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(account.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var value = endpointResult.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
