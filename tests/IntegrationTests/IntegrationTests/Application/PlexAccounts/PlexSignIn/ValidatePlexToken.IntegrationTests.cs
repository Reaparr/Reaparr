using Reaparr.PlexApi.Contracts;

namespace Reaparr.IntegrationTests;

public class ValidatePlexTokenIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldPersistReplacementOnlyOnUpdate_WhenValidatingTokenDraft()
    {
        // Arrange
        const string replacement = "replacement-token";
        var validatedTokens = new List<string>();
        var checkedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        using var container = await CreateContainer(93207, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexAccountCount = 1;
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
            };
            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor().Intercept<
                            ValidatePlexTokenCommand,
                            Result<ValidatePlexTokenCommandResult>
                        >(
                            (command, _) =>
                            {
                                validatedTokens.Add(command.AuthenticationToken);
                                return Task.FromResult(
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
                                );
                            }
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
        account.GetAuthToken.ShouldBe("original-token");
        account.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
        using var client = container.GetApiClient();
        await client.SignIn();
        var request = new ValidatePlexTokenEndpointRequest
        {
            PlexAccountId = account.Id,
            DisplayName = account.DisplayName,
            ManualAuthenticationToken = replacement,
        };

        // Act
        var validation = await client.POSTAsync<
            ValidatePlexTokenEndpoint,
            ValidatePlexTokenEndpointRequest,
            ResultDTO<ValidatePlexTokenEndpointResponse>
        >(request);
        validation.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        validation.Result.IsSuccess.ShouldBeTrue();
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
        (draft.Uuid, draft.PlexId).ShouldBe(("external-id", 123L));
        beforeUpdate.Uuid.ShouldBe(account.Uuid);
        beforeUpdate.Uuid.ShouldNotBe(draft.Uuid);
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var link = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        (grant.PlexAccountId, grant.PlexServerId).ShouldBe((account.Id, library.PlexServerId));
        (link.PlexAccountId, link.PlexServerId, link.PlexLibraryId).ShouldBe(
            (account.Id, library.PlexServerId, library.Id)
        );
        using var response = await client.PutAsJsonAsync(
            ApiRoutes.PlexAccountController,
            account.ToDTO() with
            {
                Uuid = draft.Uuid,
                PlexId = draft.PlexId,
                ClientId = draft.ClientId,
                Username = draft.Username,
                Title = draft.Title,
                Email = draft.Email,
                AuthenticationToken = string.Empty,
                CustomAuthenticationToken = draft.CustomAuthenticationToken,
                IsValidated = draft.IsValidated,
                ValidatedAt = draft.ValidatedAt,
                SubscriptionStatus = draft.SubscriptionStatus,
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
        (result.Value.Uuid, result.Value.PlexId).ShouldBe((draft.Uuid, draft.PlexId));
        result.Value.PlexServerAccess.ShouldBeEmpty();
        result.Value.PlexLibraryAccess.ShouldBeEmpty();
        (await db.PlexAccountServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexAccountLibraries.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexLibraryAccessHistoryEvents.AnyAsync(CancellationToken)).ShouldBeFalse();
        // Replacing a token invalidates the old subscription; the client cannot set its replacement.
        result.Value.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        validatedTokens.ShouldBe([replacement]);
        var saved = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        saved.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        (saved.Uuid, saved.PlexId).ShouldBe((draft.Uuid, draft.PlexId));
        (saved.Id, saved.GetAuthToken, saved.IsValidated, saved.ValidatedAt).ShouldBe(
            (account.Id, replacement, true, checkedAt)
        );

        // Only validation against the now-current token can persist the subscription returned by Plex.
        var current = await client.POSTAsync<
            ValidatePlexTokenEndpoint,
            ValidatePlexTokenEndpointRequest,
            ResultDTO<ValidatePlexTokenEndpointResponse>
        >(request);
        current.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        current.Result.IsSuccess.ShouldBeTrue();
        current.Result.Errors.ShouldBeEmpty();
        current.Result.Value.ShouldNotBeNull().SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.RemoteWatchPass);
        validatedTokens.ShouldBe([replacement, replacement]);
        var confirmed = await db.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        (confirmed.Id, confirmed.GetAuthToken, confirmed.SubscriptionStatus).ShouldBe(
            (account.Id, replacement, PlexSubscriptionStatus.RemoteWatchPass)
        );
    }
}
