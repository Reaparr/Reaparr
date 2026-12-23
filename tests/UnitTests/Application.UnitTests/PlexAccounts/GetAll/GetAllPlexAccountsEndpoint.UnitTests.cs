namespace Reaparr.Application.UnitTests;

public class GetAllPlexAccountsEndpointUnitTests
    : BaseEndpointUnitTest<
        GetAllPlexAccountsEndpoint,
        GetAllPlexAccountsEndpointRequest,
        ResultDTO<List<PlexAccountDTO>>
    >
{
    [Test]
    public async Task ShouldIncludeSubscriptionsAndReportRejectedTokensWithoutChangingStoredAccounts()
    {
        // Arrange
        await SetupDatabase(81202, config => config.PlexAccountCount = 3);
        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var plexPassAccount = accounts[0];
        var unauthorizedAccount = accounts[1];
        var timeoutAccount = accounts[2];

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == plexPassAccount.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        ClientId = plexPassAccount.ClientId,
                        Username = plexPassAccount.Username,
                        Email = plexPassAccount.Email,
                        Title = plexPassAccount.Title,
                        PlexId = plexPassAccount.PlexId,
                        Uuid = plexPassAccount.Uuid,
                        AuthenticationToken = plexPassAccount.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = false,
                        SubscriptionStatus = PlexSubscriptionStatus.Active,
                        HasPlexPass = true,
                        HasRemoteWatchPass = false,
                        SubscriptionDescription = "Plex Pass",
                        SubscriptionPlan = "lifetime",
                        SubscribedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    }
                )
            )
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == unauthorizedAccount.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == timeoutAccount.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Timeout").Add408RequestTimeoutError())
            .Verifiable(Times.Once());

        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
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
        resultList[0].IsValidated.ShouldBeTrue();
        resultList[0].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Active);
        resultList[0].HasPlexPass.ShouldBeTrue();
        resultList[0].SubscriptionPlan.ShouldBe("lifetime");

        resultList[1].Id.ShouldBe(unauthorizedAccount.Id);
        resultList[1].IsValidated.ShouldBeFalse();
        resultList[1].ValidatedAt.ShouldBeNull();
        resultList[1].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);

        resultList[2].Id.ShouldBe(timeoutAccount.Id);
        resultList[2].IsValidated.ShouldBeTrue();
        resultList[2].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);

        var persistedStates = await dbContext
            .PlexAccounts.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.IsValidated })
            .ToListAsync(CancellationToken);
        persistedStates.ShouldBe([
            new { Id = plexPassAccount.Id, IsValidated = true },
            new { Id = unauthorizedAccount.Id, IsValidated = true },
            new { Id = timeoutAccount.Id, IsValidated = true },
        ]);

        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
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
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Timeout").Add408RequestTimeoutError());

        // Act
        var result = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        var account = result.Response.ShouldNotBeNull().Value.ShouldNotBeNull().Single();
        account.PlexServerAccess.ShouldBe([disabledId]);
        account.PlexLibraryAccess.ShouldBe([libraryId]);
    }

    [Test]
    public async Task ShouldOnlyValidateEnabledAccounts_WhenEnabledOnlyIsTrue()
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

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == enabledAccount.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        ClientId = enabledAccount.ClientId,
                        Username = enabledAccount.Username,
                        Email = enabledAccount.Email,
                        Title = enabledAccount.Title,
                        PlexId = enabledAccount.PlexId,
                        Uuid = enabledAccount.Uuid,
                        AuthenticationToken = enabledAccount.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = false,
                        SubscriptionStatus = PlexSubscriptionStatus.Inactive,
                        HasPlexPass = false,
                        HasRemoteWatchPass = false,
                        SubscriptionDescription = null,
                        SubscriptionPlan = null,
                        SubscribedAt = null,
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == disabledAccount.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest(enabledOnly: true));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var resultList = endpointResult.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        resultList.Select(x => x.Id).ShouldBe([enabledAccount.Id]);
        resultList[0].SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Inactive);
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
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Timeout").Add408RequestTimeoutError());

        // Act
        var result = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        var account = result.Response.ShouldNotBeNull().Value.ShouldNotBeNull().Single();
        account.PlexServerAccess.OrderBy(x => x).ToList().ShouldBe([enabledActive.Id, disabledActive.Id]);
        account.PlexLibraryAccess.OrderBy(x => x).ToList().ShouldBe(activeLibraryIds);
    }

    [Test]
    public async Task ShouldSkipRemoteValidationButStillFilterDeletingServerAccess_WhenLocalOnlyIsTrue()
    {
        // Arrange
        await SetupDatabase(81206, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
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

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest(localOnly: true));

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
            dto.HasPlexPass.ShouldBeFalse();
            dto.HasRemoteWatchPass.ShouldBeFalse();
            dto.SubscriptionPlan.ShouldBeNull();
            dto.SubscribedAt.ShouldBeNull();
            dto.PlexServerAccess.ShouldBe([activeServer.Id]);
            dto.PlexLibraryAccess.ShouldBe(activeLibraryIds);
        }

        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReportCancellationWithoutPartialAccounts_WhenValidationIsCancelled()
    {
        // Arrange
        await SetupDatabase(81207, config => config.PlexAccountCount = 2);
        var cancelled = ResultExtensions
            .TaskIsCancelled(nameof(ValidatePlexTokenCommand))
            .ToResult<ValidatePlexTokenCommandResult>();

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(cancelled)
            .Verifiable(Times.Exactly(2));

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllPlexAccountsEndpointRequest());

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Value.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
