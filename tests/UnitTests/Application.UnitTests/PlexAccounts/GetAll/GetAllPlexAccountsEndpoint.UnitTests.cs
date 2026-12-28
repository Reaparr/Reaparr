namespace Reaparr.Application.UnitTests;

public class GetAllPlexAccountsEndpointUnitTests
    : BaseEndpointUnitTest<
        GetAllPlexAccountsEndpoint,
        GetAllPlexAccountsEndpointRequest,
        ResultDTO<List<PlexAccountDTO>>
    >
{
    [Test]
    public async Task ShouldReturnPersistedSubscriptionsWithoutCallingPlexApi()
    {
        // Arrange
        await SetupDatabase(81202, config => config.PlexAccountCount = 3);
        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var plexPassAccount = accounts[0];
        var noPassAccount = accounts[1];
        var unknownAccount = accounts[2];

        await dbContext
            .PlexAccounts.Where(x => x.Id == plexPassAccount.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
                CancellationToken
            );

        await dbContext
            .PlexAccounts.Where(x => x.Id == noPassAccount.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.None),
                CancellationToken
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var resultList = response.Value.ShouldNotBeNull().OrderBy(x => x.Id).ToList();
        resultList.Count.ShouldBe(3);

        resultList[0].Id.ShouldBe(plexPassAccount.Id);
        resultList[0].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
        resultList[1].Id.ShouldBe(noPassAccount.Id);
        resultList[1].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.None);
        resultList[2].Id.ShouldBe(unknownAccount.Id);
        resultList[2].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);

        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldKeepDisabledAccessButHideServerAndLibraryIds_WhenDeletionIsPending()
    {
        // Arrange
        await SetupDatabase(81204, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var disabledId = servers[0].Id;
        var libraryId = await db
            .PlexLibraries.Where(x => x.PlexServerId == disabledId)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);
        servers[0].IsEnabled = false;
        servers[1].DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var result = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        var account = result.Response.ShouldNotBeNull().Value.ShouldNotBeNull().Single();
        account.PlexServerAccess.ShouldBe([disabledId]);
        account.PlexLibraryAccess.ShouldBe([libraryId]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldOnlyReturnEnabledAccounts_WhenEnabledOnlyIsTrue()
    {
        // Arrange
        await SetupDatabase(81203, config => config.PlexAccountCount = 2);
        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var enabledAccount = accounts[0];
        var disabledAccount = accounts[1];
        await dbContext
            .PlexAccounts.Where(x => x.Id == disabledAccount.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);
        await dbContext
            .PlexAccounts.Where(x => x.Id == enabledAccount.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.None),
                CancellationToken
            );

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest(enabledOnly: true));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var resultList = endpointResult.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        resultList.Select(x => x.Id).ShouldBe([enabledAccount.Id]);
        resultList[0].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.None);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldKeepEnabledAndDisabledActiveAccessButHideNonActiveDeletionStates()
    {
        // Arrange
        await SetupDatabase(81205, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 5;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var enabledActive = servers[0];
        var disabledActive = servers[1];
        var pending = servers[2];
        var deleting = servers[3];
        var failed = servers[4];

        var activeLibraryIds = await db
            .PlexLibraries.Where(x => x.PlexServerId == enabledActive.Id || x.PlexServerId == disabledActive.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        activeLibraryIds.Count.ShouldBe(2);

        disabledActive.IsEnabled = false;
        pending.DeletionState = PlexServerDeletionState.Pending;
        deleting.DeletionState = PlexServerDeletionState.Deleting;
        failed.DeletionState = PlexServerDeletionState.Failed;
        await db.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var result = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        var account = result.Response.ShouldNotBeNull().Value.ShouldNotBeNull().Single();
        account.PlexServerAccess.OrderBy(x => x).ToList().ShouldBe([enabledActive.Id, disabledActive.Id]);
        account.PlexLibraryAccess.OrderBy(x => x).ToList().ShouldBe(activeLibraryIds);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnUnknownSubscriptionsAndStillFilterDeletingServerAccess()
    {
        // Arrange
        await SetupDatabase(81206, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
        });
        var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var activeServer = servers[0];
        var deletingServer = servers[1];
        deletingServer.DeletionState = PlexServerDeletionState.Deleting;
        await db.SaveChangesAsync(CancellationToken);

        var activeLibraryIds = await db
            .PlexLibraries.Where(x => x.PlexServerId == activeServer.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        var removed = await db
            .PlexAccountLibraries.Where(x =>
                x.PlexAccountId == accounts[1].Id && x.PlexLibraryId == activeLibraryIds[0]
            )
            .ExecuteDeleteAsync(CancellationToken);
        removed.ShouldBe(1);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var resultList = response.Value.ShouldNotBeNull().OrderBy(x => x.Id).ToList();
        resultList.Select(x => x.Id).ShouldBe([accounts[0].Id, accounts[1].Id]);

        foreach (var dto in resultList)
        {
            dto.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
            dto.PlexServerAccess.ShouldBe([activeServer.Id]);
        }
        resultList[0].PlexLibraryAccess.Order().ShouldBe(activeLibraryIds);
        resultList[1].PlexLibraryAccess.ShouldBe([activeLibraryIds[1]]);

        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnEachAccountsOwnAccess_WhenAccountsHaveDistinctServers()
    {
        // Arrange
        await SetupDatabase(81207, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var firstAccountId = accounts[0].Id;
        var secondAccountId = accounts[1].Id;
        var firstServerId = servers[0].Id;
        var secondServerId = servers[1].Id;
        var firstLibraryId = await db
            .PlexLibraries.Where(x => x.PlexServerId == firstServerId)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);

        await db
            .PlexAccountServers.Where(x =>
                (x.PlexAccountId == firstAccountId && x.PlexServerId == secondServerId)
                || (x.PlexAccountId == secondAccountId && x.PlexServerId == firstServerId)
            )
            .ExecuteDeleteAsync(CancellationToken);
        var secondLibraryId = await db
            .PlexLibraries.Where(x => x.PlexServerId == secondServerId)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);
        await db
            .PlexAccountLibraries.Where(x =>
                (x.PlexAccountId == firstAccountId && x.PlexServerId == secondServerId)
                || (x.PlexAccountId == secondAccountId && x.PlexServerId == firstServerId)
            )
            .ExecuteDeleteAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = endpointResult.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        var resultList = result.Value.ShouldNotBeNull();
        resultList.Count.ShouldBe(2);
        var first = resultList.Single(x => x.Id == firstAccountId);
        var second = resultList.Single(x => x.Id == secondAccountId);
        first.PlexServerAccess.ShouldBe([firstServerId]);
        first.PlexLibraryAccess.ShouldBe([firstLibraryId]);
        second.PlexServerAccess.ShouldBe([secondServerId]);
        second.PlexLibraryAccess.ShouldBe([secondLibraryId]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnDisabledAccountByDefault_WhenEnabledOnlyIsFalse()
    {
        // Arrange
        await SetupDatabase(81208, config => config.PlexAccountCount = 2);
        var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == accounts[1].Id)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = endpointResult.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        result
            .Value.ShouldNotBeNull()
            .OrderBy(x => x.Id)
            .Select(x => (x.Id, x.IsEnabled))
            .ShouldBe([(accounts[0].Id, true), (accounts[1].Id, false)]);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
