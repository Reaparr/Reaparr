namespace Reaparr.Application.UnitTests;

public class ValidatePlexTokenEndpointUnitTests
    : BaseEndpointUnitTest<
        ValidatePlexTokenEndpoint,
        ValidatePlexTokenEndpointRequest,
        ResultDTO<ValidatePlexTokenEndpointResponse>
    >
{
    [Test]
    public async Task ShouldValidateThePlexToken_WhenTokenIsValid()
    {
        // Arrange
        var seed = new Seed(2058);
        var testAccountDTO = FakeData.GetPlexAccount(seed).Generate().ToDTO();
        testAccountDTO.Username = "testuser";
        testAccountDTO.Password = string.Empty;
        testAccountDTO.CustomAuthenticationToken = "valid-token";

        var testAccountResponse = testAccountDTO.ToModel();
        testAccountResponse.UpdateInitProperty(nameof(testAccountResponse.ValidatedAt), DateTime.UtcNow);

        var commandResult = new ValidatePlexTokenCommandResult
        {
            ClientId = testAccountResponse.ClientId,
            Username = testAccountResponse.Username,
            Email = testAccountResponse.Email,
            Title = testAccountResponse.Title,
            PlexId = testAccountResponse.PlexId,
            Uuid = testAccountResponse.Uuid,
            AuthenticationToken = testAccountResponse.AuthenticationToken,
            IsValidated = true,
            ValidatedAt = DateTime.UtcNow,
            Is2Fa = false,
            SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass,
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(commandResult));

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                DisplayName = testAccountDTO.DisplayName,
                ManualAuthenticationToken = testAccountDTO.AuthenticationToken,
            }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsUnAuthorized.ShouldBeFalse();
        value.IsValidated.ShouldBeTrue();
        value.ValidatedAt.ShouldNotBeNull();
        value.ValidatedAt.ShouldBe(commandResult.ValidatedAt);
        value.Is2Fa.ShouldBeFalse();
        value.Email.ShouldBe(testAccountDTO.Email);
        value.Username.ShouldBe(testAccountDTO.Username);
        value.CustomAuthenticationToken.ShouldNotBeEmpty();
        value.ClientId.ShouldBe(testAccountResponse.ClientId);
        value.Title.ShouldBe(testAccountResponse.Title);
        value.PlexId.ShouldBe(testAccountResponse.PlexId);
        value.Uuid.ShouldBe(testAccountResponse.Uuid);
        value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.RemoteWatchPass);

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Test]
    public async Task ShouldPersistInvalidValidationResult_WhenExistingAccountIsUnauthorized()
    {
        // Arrange
        await SetupDatabase(93205, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.AsTracking().FirstAsync(CancellationToken);
        var originalUsername = plexAccount.Username;
        var originalToken = plexAccount.CustomAuthenticationToken;

        var commandResult = new ValidatePlexTokenCommandResult
        {
            ClientId = string.Empty,
            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
            Username = "external-user-must-not-be-saved",
            Email = string.Empty,
            Title = string.Empty,
            PlexId = 0,
            Uuid = string.Empty,
            AuthenticationToken = "external-token-must-not-be-saved",
            IsValidated = false,
            ValidatedAt = null,
            Is2Fa = false,
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(commandResult).AddPlex401UnauthorizedError());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
            .Returns(Task.CompletedTask);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                PlexAccountId = plexAccount.Id,
                DisplayName = plexAccount.DisplayName,
                ManualAuthenticationToken = plexAccount.GetAuthToken,
            }
        );

        // Assert
        var endpointResponse = endpointResult.Response;
        endpointResponse.ShouldNotBeNull();
        endpointResponse.IsSuccess.ShouldBeTrue();
        var response = endpointResponse.Value;
        response.ShouldNotBeNull();
        response.IsUnAuthorized.ShouldBeTrue();

        var persistedAccount = await IDbContext.PlexAccounts.SingleAsync(
            x => x.Id == plexAccount.Id,
            CancellationToken
        );
        persistedAccount.IsValidated.ShouldBeFalse();
        persistedAccount.ValidatedAt.ShouldBeNull();
        persistedAccount.Username.ShouldBe(originalUsername);
        persistedAccount.CustomAuthenticationToken.ShouldBe(originalToken);

        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount), Times.Once());
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    [Arguments(false, false, true)]
    public async Task ShouldApplyOnlyCurrentTokenValidation_WhenEditingAccount(
        bool accepted,
        bool replaced,
        bool sameToken
    )
    {
        // Arrange
        await SetupDatabase(93206, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var link = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var submitted = sameToken || replaced ? "Saved-Token" : "saved-token";
        var checkedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        DateTime? previous = accepted ? null : checkedAt.AddDays(-1);
        await db.PlexAccounts.ExecuteUpdateAsync(
            p =>
                p.SetProperty(x => x.Password, string.Empty)
                    .SetProperty(x => x.CustomAuthenticationToken, "Saved-Token")
                    .SetProperty(x => x.AuthenticationToken, "saved-token")
                    .SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.RemoteWatchPass)
                    .SetProperty(x => x.IsValidated, !accepted)
                    .SetProperty(x => x.ValidatedAt, previous),
            CancellationToken
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == submitted), CancellationToken)
            )
            .Returns(async () =>
            {
                if (replaced)
                {
                    using var editor = IDbContext;
                    await editor.PlexAccounts.ExecuteUpdateAsync(
                        p => p.SetProperty(x => x.CustomAuthenticationToken, "replacement"),
                        CancellationToken
                    );
                }
                return accepted
                    ? Result.Ok(
                        new ValidatePlexTokenCommandResult
                        {
                            ClientId = account.ClientId,
                            SubscriptionStatus = PlexSubscriptionStatus.PlexPass,
                            Username = account.Username,
                            Email = account.Email,
                            Title = account.Title,
                            PlexId = account.PlexId,
                            Uuid = account.Uuid,
                            AuthenticationToken = submitted,
                            IsValidated = true,
                            ValidatedAt = checkedAt,
                            Is2Fa = false,
                        }
                    )
                    : Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError();
            })
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.PlexAccount))
            .Returns(Task.CompletedTask)
            .Verifiable(sameToken ? Times.Once() : Times.Never());

        // Act
        var result = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                PlexAccountId = account.Id,
                DisplayName = account.DisplayName,
                ManualAuthenticationToken = submitted,
            }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.ShouldBeEmpty();
        var value = response.Value.ShouldNotBeNull();
        (value.IsValidated, value.IsUnAuthorized, value.CustomAuthenticationToken).ShouldBe(
            (accepted, !accepted, accepted ? submitted : string.Empty)
        );
        var persisted = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        persisted.GetAuthToken.ShouldBe(replaced ? "replacement" : "Saved-Token");
        var validated = sameToken ? accepted : !accepted;
        persisted.IsValidated.ShouldBe(validated);
        persisted.ValidatedAt.ShouldBe(
            sameToken
                ? accepted
                    ? checkedAt
                    : null
                : previous
        );
        persisted.SubscriptionStatus.ShouldBe(
            sameToken
                ? accepted
                    ? PlexSubscriptionStatus.PlexPass
                    : PlexSubscriptionStatus.Unknown
                : PlexSubscriptionStatus.RemoteWatchPass
        );
        var access = await db.GetPlexServerTokenAsync(link.PlexServerId, CancellationToken);
        access.IsSuccess.ShouldBe(validated);
        if (access.IsSuccess)
            (access.Value.PlexAccountId, access.Value.AuthToken).ShouldBe((account.Id, link.AuthToken));
        else
            access.HasPlex401UnauthorizedError().ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldMarkUnauthorized_WhenThePlexAPIRespondsWithA401()
    {
        // Arrange
        var seed = new Seed(203958);
        var testAccountDTO = FakeData.GetPlexAccount(seed).Generate().ToDTO();
        testAccountDTO.Username = "testuser";
        testAccountDTO.Password = string.Empty;
        testAccountDTO.CustomAuthenticationToken = "invalid-token";

        var commandResult = new ValidatePlexTokenCommandResult
        {
            ClientId = testAccountDTO.ClientId,
            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
            Username = testAccountDTO.Username,
            Email = testAccountDTO.Email,
            Title = testAccountDTO.Title,
            PlexId = testAccountDTO.PlexId,
            Uuid = testAccountDTO.Uuid,
            AuthenticationToken = testAccountDTO.AuthenticationToken,
            IsValidated = false,
            ValidatedAt = null,
            Is2Fa = false,
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(commandResult).AddPlex401UnauthorizedError());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                DisplayName = testAccountDTO.DisplayName,
                ManualAuthenticationToken = testAccountDTO.AuthenticationToken,
            }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsUnAuthorized.ShouldBeTrue();
        value.IsValidated.ShouldBeFalse();
        value.ValidatedAt.ShouldBeNull();
        value.Is2Fa.ShouldBeFalse();
        value.Username.ShouldBeEmpty();
        value.Email.ShouldBeEmpty();
        value.ClientId.ShouldBeEmpty();
        value.Title.ShouldBeEmpty();
        value.PlexId.ShouldBe(0);
        value.Uuid.ShouldBeEmpty();
        value.CustomAuthenticationToken.ShouldBeEmpty();

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Test]
    public async Task ShouldHandle2FaEnabledScenario_WhenTokenIsValid()
    {
        // Arrange
        var seed = new Seed(2059);
        var testAccountDTO = FakeData.GetPlexAccount(seed).Generate().ToDTO();
        testAccountDTO.Username = "testuser2fa";
        testAccountDTO.Password = string.Empty;
        testAccountDTO.CustomAuthenticationToken = "valid-2fa-token";

        var commandResult = new ValidatePlexTokenCommandResult
        {
            ClientId = testAccountDTO.ClientId,
            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
            Username = testAccountDTO.Username,
            Email = testAccountDTO.Email,
            Title = testAccountDTO.Title,
            PlexId = testAccountDTO.PlexId,
            Uuid = testAccountDTO.Uuid,
            AuthenticationToken = testAccountDTO.AuthenticationToken,
            IsValidated = true,
            ValidatedAt = DateTime.UtcNow,
            Is2Fa = true,
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(commandResult));

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                DisplayName = testAccountDTO.DisplayName,
                ManualAuthenticationToken = testAccountDTO.AuthenticationToken,
            }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsUnAuthorized.ShouldBeFalse();
        value.IsValidated.ShouldBeTrue();
        value.ValidatedAt.ShouldNotBeNull();
        value.ValidatedAt.ShouldBe(commandResult.ValidatedAt);
        value.Is2Fa.ShouldBeTrue();
        value.Email.ShouldBe(testAccountDTO.Email);
        value.Username.ShouldBe(testAccountDTO.Username);
        value.CustomAuthenticationToken.ShouldNotBeEmpty();

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Test]
    public async Task ShouldNotMarkUnauthorized_WhenUnhandledPlexErrorsOccur()
    {
        // Arrange
        var seed = new Seed(203960);
        var testAccountDTO = FakeData.GetPlexAccount(seed).Generate().ToDTO();
        testAccountDTO.Username = "testuser";
        testAccountDTO.Password = string.Empty;
        testAccountDTO.CustomAuthenticationToken = "error-token";

        var commandResult = new ValidatePlexTokenCommandResult
        {
            ClientId = testAccountDTO.ClientId,
            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
            Username = testAccountDTO.Username,
            Email = testAccountDTO.Email,
            Title = testAccountDTO.Title,
            PlexId = testAccountDTO.PlexId,
            Uuid = testAccountDTO.Uuid,
            AuthenticationToken = testAccountDTO.AuthenticationToken,
            IsValidated = false,
            ValidatedAt = null,
            Is2Fa = false,
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result
                    .Ok(commandResult)
                    .WithErrors([new PlexError("Error #1") { Code = 1234 }, new PlexError("Error #2") { Code = 5678 }])
            );

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                DisplayName = testAccountDTO.DisplayName,
                ManualAuthenticationToken = testAccountDTO.AuthenticationToken,
            }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors.Count.ShouldBe(2);

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Test]
    [Arguments(StatusCodes.Status503ServiceUnavailable, "Plex unavailable")]
    [Arguments(StatusCodes.Status408RequestTimeout, "Plex request timed out")]
    public async Task ShouldReturnFailedResult_WhenCommandExecutionFails(int status, string message)
    {
        // Arrange
        await SetupDatabase(203961, config => config.PlexAccountCount = 1);
        using var db = IDbContext;
        var validatedAt = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        await db.PlexAccounts.ExecuteUpdateAsync(
            s =>
                s.SetProperty(x => x.ValidatedAt, validatedAt)
                    .SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
            CancellationToken
        );
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        account.IsValidated.ShouldBeTrue();
        var failure = (
            status == StatusCodes.Status408RequestTimeout
                ? ResultExtensions.Create408RequestTimeoutError(message)
                : ResultExtensions.Create503ServiceUnavailableResult(message)
        ).ToResult<ValidatePlexTokenCommandResult>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new ValidatePlexTokenCommand(account.GetAuthToken), CancellationToken))
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                PlexAccountId = account.Id,
                DisplayName = account.DisplayName,
                ManualAuthenticationToken = account.GetAuthToken,
            }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        var expectedStatus =
            status == StatusCodes.Status408RequestTimeout ? StatusCodes.Status504GatewayTimeout : status;
        endpointResult.StatusCode.ShouldBe(expectedStatus);
        var result = endpointResult.Response.ShouldNotBeNull();
        (result.IsSuccess, result.StatusCode).ShouldBe((false, expectedStatus));
        result.Value.ShouldBeNull();
        result.Errors.Single().Message.ShouldBe(message);
        var after = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        (after.GetAuthToken, after.IsValidated, after.ValidatedAt, after.SubscriptionStatus).ShouldBe(
            (account.GetAuthToken, true, (DateTime?)validatedAt, PlexSubscriptionStatus.PlexPass)
        );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify(x => x.PlexAuthenticationProcessed(account.Id, failure, null), Times.Once());
    }

    [Test]
    public async Task ShouldPreserveUnvalidatedEnvelope_WhenDisplayNameIsNotProvided()
    {
        // Arrange
        var seed = new Seed(2058);
        var testAccountDTO = FakeData.GetPlexAccount(seed).Generate().ToDTO();
        testAccountDTO.Username = "testuser";
        testAccountDTO.Password = string.Empty;
        testAccountDTO.CustomAuthenticationToken = "valid-token";

        var commandResult = Result.Ok(
            new ValidatePlexTokenCommandResult
            {
                ClientId = testAccountDTO.ClientId,
                SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                Username = testAccountDTO.Username,
                Email = testAccountDTO.Email,
                Title = testAccountDTO.Title,
                PlexId = testAccountDTO.PlexId,
                Uuid = testAccountDTO.Uuid,
                AuthenticationToken = testAccountDTO.AuthenticationToken,
                IsValidated = false,
                ValidatedAt = null,
                Is2Fa = false,
            }
        );

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(command =>
                        command.AuthenticationToken == testAccountDTO.AuthenticationToken
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(commandResult)
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexTokenEndpointRequest
            {
                PlexAccountId = 0,
                DisplayName = "UnknownDisplayName", // Default value
                ManualAuthenticationToken = testAccountDTO.AuthenticationToken,
            }
        );
        var result = endpointResult.Response;

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsValidated.ShouldBeFalse();
        value.ValidatedAt.ShouldBeNull();

        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAuthenticationProcessed(
                        0,
                        It.Is<ResultBase>(telemetryResult => ReferenceEquals(telemetryResult, commandResult)),
                        It.Is<PlexAuthenticationTelemetryDTO>(payload => !payload.IsValidated)
                    ),
                Times.Once()
            );
    }
}
