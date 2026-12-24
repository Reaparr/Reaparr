using Reaparr.PlexApi.Contracts;

namespace Reaparr.IntegrationTests;

public class ValidatePlexTokenIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldPersistReplacementOnlyOnUpdate_WhenValidatingTokenDraft()
    {
        // Arrange
        const string replacement = "replacement-token";
        var checkedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        using var container = await CreateContainer(93207, config =>
        {
            config.DatabaseOptions = options => options.PlexAccountCount = 1;
            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor().Intercept<
                            ValidatePlexTokenCommand,
                            Result<ValidatePlexTokenCommandResult>
                        >(
                            (command, _) =>
                                Task.FromResult(
                                    Result.Ok(
                                        new ValidatePlexTokenCommandResult
                                        {
                                            AuthenticationToken = command.AuthenticationToken,
                                            IsValidated = true,
                                            ValidatedAt = checkedAt,
                                            ClientId = "client-id",
                                            Username = "test-user",
                                            Email = "test@example.test",
                                            Title = "Test",
                                            PlexId = 123,
                                            Uuid = "external-id",
                                            Is2Fa = false,
                                            SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass,
                                        }
                                    )
                                )
                        )
                    )
                    .As<ICommandExecutor>();
        });
        using var db = container.DbContext;
        await db.PlexAccounts.ExecuteUpdateAsync(
            p =>
                p.SetProperty(x => x.Password, string.Empty)
                    .SetProperty(x => x.CustomAuthenticationToken, "original-token")
                    .SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass)
                    .SetProperty(x => x.IsValidated, false)
                    .SetProperty(x => x.ValidatedAt, (DateTime?)null),
            CancellationToken
        );
        var account = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var validation = await client.POSTAsync<
            ValidatePlexTokenEndpoint,
            ValidatePlexTokenEndpointRequest,
            ResultDTO<ValidatePlexTokenEndpointResponse>
        >(
            new ValidatePlexTokenEndpointRequest
            {
                PlexAccountId = account.Id,
                DisplayName = account.DisplayName,
                ManualAuthenticationToken = replacement,
            }
        );
        validation.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        validation.Result.Errors.ShouldBeEmpty();
        var draft = validation.Result.Value.ShouldNotBeNull();
        draft.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.RemoteWatchPass);
        (draft.CustomAuthenticationToken, draft.IsValidated, draft.ValidatedAt).ShouldBe(
            (replacement, true, checkedAt)
        );
        var beforeUpdate = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        beforeUpdate.GetAuthToken.ShouldBe("original-token");
        beforeUpdate.IsValidated.ShouldBeFalse();
        beforeUpdate.ValidatedAt.ShouldBeNull();
        beforeUpdate.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
        using var response = await client.PutAsJsonAsync(
            ApiRoutes.PlexAccountController,
            account.ToDTO() with
            {
                CustomAuthenticationToken = draft.CustomAuthenticationToken,
                SubscriptionStatus = draft.SubscriptionStatus,
                IsValidated = draft.IsValidated,
                ValidatedAt = draft.ValidatedAt,
            },
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = await response.Content.ReadFromJsonAsync<ResultDTO<PlexAccountDTO>>(
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().Id.ShouldBe(account.Id);
        // Updating to a different token resets the subscription status: the update
        // endpoint never trusts the client's value nor re-validates inline.
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        var saved = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        saved.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        (saved.Id, saved.GetAuthToken, saved.IsValidated, saved.ValidatedAt).ShouldBe(
            (account.Id, replacement, true, checkedAt)
        );
    }
}
