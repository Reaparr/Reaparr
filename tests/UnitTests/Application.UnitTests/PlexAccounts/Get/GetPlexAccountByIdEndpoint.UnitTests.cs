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

    [Test]
    public async Task ShouldReturnActiveServerAndLibraryAccess_KeepingDisabledButHidingDeletingServers()
    {
        // Arrange
        await SetupDatabase(81103, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
        });
        var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var account = accounts[1];
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var disabledId = servers[0].Id;
        var libraryIds = await db
            .PlexLibraries.Where(x => x.PlexServerId == disabledId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        await db
            .PlexAccountLibraries.Where(x => x.PlexAccountId == account.Id && x.PlexLibraryId == libraryIds[0])
            .ExecuteDeleteAsync(CancellationToken);
        var links = await db
            .PlexAccountLibraries.Where(x => x.PlexServerId == disabledId)
            .OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        links
            .Select(x => (x.PlexAccountId, x.PlexLibraryId))
            .ShouldBe([(accounts[0].Id, libraryIds[0]), (accounts[0].Id, libraryIds[1]), (account.Id, libraryIds[1])]);
        servers[0].IsEnabled = false;
        servers[1].DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetPlexAccountByIdEndpointRequest(account.Id));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = endpointResult.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        var value = result.Value.ShouldNotBeNull();
        value.Id.ShouldBe(account.Id);
        value.PlexServerAccess.ShouldBe([disabledId]);
        value.PlexLibraryAccess.ShouldBe([libraryIds[1]]);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
