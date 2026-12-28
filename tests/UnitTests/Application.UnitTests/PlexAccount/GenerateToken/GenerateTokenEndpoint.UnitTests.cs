namespace Reaparr.Application.UnitTests;

public class GenerateTokenEndpointUnitTests
    : BaseEndpointUnitTest<
        GeneratePlexTokenEndpoint,
        GeneratePlexTokenEndpointRequest,
        ResultDTO<GeneratePlexTokenResponse>
    >
{
    [Test]
    [Arguments("")]
    [Arguments("123456")]
    public async Task ShouldGenerateToken_WhenSignInIsSuccessful(string verificationCode)
    {
        // Arrange
        await SetupDatabase(2305, config => config.PlexAccountCount = 2);
        var plexAccount = await IDbContext.PlexAccounts.OrderBy(x => x.Id).LastAsync(CancellationToken);
        const string generated = "generated-token";

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<PlexSignInCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                var x = plexAccount;
                return Result.Ok(
                    new PlexSignInCommandResult
                    {
                        ClientId = x.ClientId,
                        Username = x.Username,
                        Password = x.Password,
                        Email = x.Email,
                        Title = x.Title,
                        PlexId = x.PlexId,
                        Uuid = x.Uuid,
                        AuthenticationToken = generated,
                        IsValidated = x.IsValidated,
                        ValidatedAt = x.ValidatedAt,
                        Is2Fa = x.Is2Fa,
                        SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                    }
                );
            });

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GeneratePlexTokenEndpointRequest { PlexAccountId = plexAccount.Id, VerificationCode = verificationCode }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsUnAuthorized.ShouldBeFalse();
        value.NeedsVerificationCode.ShouldBeFalse();
        value.PlexAuthToken.ShouldBe(generated);
        (endpointResult.StatusCode, result.StatusCode, result.Errors.Count).ShouldBe((200, 200, 0));
        var expectedCode = verificationCode == string.Empty ? plexAccount.VerificationCode : verificationCode;
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<PlexSignInCommand>(c =>
                            c.Username == plexAccount.Username
                            && c.Password == plexAccount.Password
                            && c.ClientId == plexAccount.ClientId
                            && c.VerificationCode == expectedCode
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        var saved = await IDbContext.PlexAccounts.SingleAsync(x => x.Id == plexAccount.Id, CancellationToken);
        (saved.AuthenticationToken, saved.VerificationCode, saved.Is2Fa).ShouldBe(
            (plexAccount.AuthenticationToken, plexAccount.VerificationCode, plexAccount.Is2Fa)
        );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnAVerificationCodeResponse_WhenThePlexAPIRespondsWithA2faResponse(bool unauthorized)
    {
        // Arrange
        await SetupDatabase(232432, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstAsync(CancellationToken);

        var failure = Result.Fail<PlexSignInCommandResult>(
            new PlexError("Enter verification code") { Code = PlexErrorCodes.EnterVerificationCode }
        );
        if (unauthorized)
            failure.AddPlex401UnauthorizedError();
        Mock.SetupCommand(It.IsAny<PlexSignInCommand>).ReturnsAsync(failure);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GeneratePlexTokenEndpointRequest { PlexAccountId = plexAccount.Id }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsUnAuthorized.ShouldBeFalse();
        value.NeedsVerificationCode.ShouldBeTrue();
        value.PlexAuthToken.ShouldBeEmpty();
        (endpointResult.StatusCode, result.StatusCode, result.Errors.Count).ShouldBe((200, 200, 0));
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAuthenticationProcessed(
                        TelemetryAuthenticationMethod.GenerateToken,
                        plexAccount.Id,
                        failure,
                        null
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldNotReturnA401Response_WhenThePlexAPIRespondsWithA401Response(bool plexRejection)
    {
        // Arrange
        await SetupDatabase(433222, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstAsync(CancellationToken);

        var failure = Result.Fail<PlexSignInCommandResult>(new PlexError("Unauthorized"));
        if (plexRejection)
            failure.AddPlex401UnauthorizedError();
        else
            failure.Add401UnauthorizedError();
        Mock.SetupCommand(It.IsAny<PlexSignInCommand>).ReturnsAsync(failure);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GeneratePlexTokenEndpointRequest { PlexAccountId = plexAccount.Id }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.ShouldNotBeNull();
        value.IsUnAuthorized.ShouldBeTrue();
        value.NeedsVerificationCode.ShouldBeFalse();
        value.PlexAuthToken.ShouldBeEmpty();
        (endpointResult.StatusCode, result.StatusCode, result.Errors.Count).ShouldBe((200, 200, 0));
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAuthenticationProcessed(
                        TelemetryAuthenticationMethod.GenerateToken,
                        plexAccount.Id,
                        failure,
                        null
                    ),
                Times.Once()
            );
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (saved.AuthenticationToken, saved.IsValidated, saved.ValidatedAt).ShouldBe(
            (plexAccount.AuthenticationToken, plexAccount.IsValidated, plexAccount.ValidatedAt)
        );
    }

    [Test]
    public async Task ShouldReturnAllPlexErrors_WhenDefaultingOnErrorHandling()
    {
        // Arrange
        await SetupDatabase(433222, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<PlexSignInCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result
                    .Fail(new PlexError("Unauthorized"))
                    .WithErrors([new PlexError("Error #1") { Code = 1234 }, new PlexError("Error #2") { Code = 5678 }])
            );

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GeneratePlexTokenEndpointRequest { PlexAccountId = plexAccount.Id }
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();

        result.Errors.Count.ShouldBe(3);
    }
}
