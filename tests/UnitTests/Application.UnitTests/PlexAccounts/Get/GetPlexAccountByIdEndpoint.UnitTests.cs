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
    public async Task ShouldReturnPersistedSubscriptionDetails_WithoutCallingPlexApi()
    {
        // Arrange
        await SetupDatabase(81102, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);

        await dbContext
            .PlexAccounts.Where(x => x.Id == account.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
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
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        value.Id.ShouldBe(account.Id);
        value.IsValidated.ShouldBe(account.IsValidated);
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);

        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnUnknownSubscription_WhenNoSnapshotPersisted()
    {
        // Arrange
        await SetupDatabase(81106, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);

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
