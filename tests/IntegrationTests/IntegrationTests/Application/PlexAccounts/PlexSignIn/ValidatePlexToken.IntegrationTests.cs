using Moq.Contrib.HttpClient;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.IntegrationTests;

public class ValidatePlexTokenIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(HttpStatusCode.OK)]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task ShouldLeaveBothAccountsUnchanged_WhenDraftTokenBelongsToAnotherAccount(HttpStatusCode status)
    {
        var requests = new System.Collections.Concurrent.ConcurrentQueue<(string Token, string ClientId)>();
        using var container = await CreateContainer(93208, config =>
        {
            config.DatabaseOptions = options => options.PlexAccountCount = 2;
            config.HttpClientOptions = (handler, _) =>
                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            requests.Enqueue(
                                (
                                    request.Headers.GetValues("X-Plex-Token").Single(),
                                    request.Headers.GetValues("X-Plex-Client-Identifier").Single()
                                )
                            );
                            var body =
                                status == HttpStatusCode.OK
                                    ? """{"id":42,"uuid":"draft-identity","username":"draft-user","title":"Draft","friendlyName":"Draft","email":"draft@example.test","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":true,"entitlements":["plex-pass"]}"""
                                    : """{"errors":[]}""";
                            return new HttpResponseMessage(status)
                            {
                                RequestMessage = request,
                                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
                            };
                        }
                    );
        });
        using var client = container.GetApiClient();
        await client.SignIn();
        using var db = container.DbContext;
        var ids = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var checkedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await db.PlexAccounts.ExecuteUpdateAsync(
            p =>
                p.SetProperty(x => x.Password, string.Empty)
                    .SetProperty(x => x.CustomAuthenticationToken, x => x.Id == ids[0] ? "first-token" : "second-token")
                    .SetProperty(x => x.IsValidated, true)
                    .SetProperty(x => x.ValidatedAt, checkedAt)
                    .SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.RemoteWatchPass),
            CancellationToken
        );
        var before = await db.PlexAccounts.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        before.Select(x => x.GetAuthToken).ShouldBe(["first-token", "second-token"]);
        var hub = (MockNotificationHubService)container.Resolve<INotificationHubService>();
        var previousRefreshes = hub.RefreshNotificationList.Count;

        var response = await client.POSTAsync<
            ValidatePlexTokenEndpoint,
            ValidatePlexTokenEndpointRequest,
            ResultDTO<ValidatePlexTokenEndpointResponse>
        >(
            new ValidatePlexTokenEndpointRequest
            {
                PlexAccountId = before[0].Id,
                DisplayName = before[0].DisplayName,
                ManualAuthenticationToken = before[1].GetAuthToken,
            }
        );

        var sent = requests.Single();
        sent.Token.ShouldBe("second-token");
        sent.ClientId.ShouldNotBeEmpty();
        var result = response.Result;
        if (status == HttpStatusCode.ServiceUnavailable)
        {
            response.Response.StatusCode.ShouldBe(status);
            result.StatusCode.ShouldBe(503);
            result.IsSuccess.ShouldBeFalse();
            result.Value.ShouldBeNull();
            result.Errors.Count.ShouldBe(2);
            result.Errors[0].Message.ShouldBe("Plex request failed");
            result.Errors[1].Metadata[ResultExtensions.StatusCodeName].ToString().ShouldBe("503");
        }
        else
        {
            response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (result.StatusCode, result.IsSuccess, result.Errors.Count).ShouldBe((200, true, 0));
            var draft = result.Value.ShouldNotBeNull();
            var valid = status == HttpStatusCode.OK;
            (draft.IsValidated, draft.IsUnAuthorized, draft.Is2Fa, draft.ValidatedAt.HasValue).ShouldBe(
                (valid, !valid, valid, valid)
            );
            draft.ClientId.ShouldBe(valid ? sent.ClientId : string.Empty);
            draft.PlexId.ShouldBe(valid ? 42L : 0L);
            draft.Uuid.ShouldBe(valid ? "draft-identity" : string.Empty);
            draft.Username.ShouldBe(valid ? "draft-user" : string.Empty);
            draft.Title.ShouldBe(valid ? "Draft" : string.Empty);
            draft.Email.ShouldBe(valid ? "draft@example.test" : string.Empty);
            draft.CustomAuthenticationToken.ShouldBe(valid ? "returned-token" : string.Empty);
            draft.SubscriptionStatus.ShouldBe(valid ? PlexSubscriptionStatus.PlexPass : PlexSubscriptionStatus.Unknown);
        }
        using var after = container.DbContext;
        var saved = await after.PlexAccounts.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        saved
            .Select(x => (x.Id, x.Uuid, x.GetAuthToken, x.IsValidated, x.ValidatedAt, x.SubscriptionStatus))
            .ShouldBe(
                before.Select(x => (x.Id, x.Uuid, x.GetAuthToken, x.IsValidated, x.ValidatedAt, x.SubscriptionStatus))
            );
        hub.RefreshNotificationList.Skip(previousRefreshes).ShouldNotContain(RefreshDataType.PlexAccount);
    }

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
