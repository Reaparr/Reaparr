using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountCreateVariantsTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldPersistDisabledAccountWithoutOpeningServerDiscovery()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts.Clear();
        var requests = 0;
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = false, ClientId = "disabled-client", Username = request!.Username, Password = request.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "disabled-token",
                IsValidated = true, ValidatedAt = null, Is2Fa = false,
            };
        });
        app.Post("/api/PlexAccount", async context =>
        {
            requests++;
            var request = (await context.Request.ReadFromJsonAsync<PlexAccountDTO>()).ShouldNotBeNull();
            request.IsEnabled.ShouldBeFalse();
            var account = request with { Id = 99, PlexServerAccess = [], PlexLibraryAccess = [] };
            app.Accounts.Add(account);
            return account;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-is-enabled").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Disabled account");
            await page.GetByTestId("account-form-username-input").FillAsync("disabled-user");
            await page.GetByTestId("account-form-password-input").FillAsync("disabled-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await page.GetByTestId("account-dialog-save-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-card-id-99")).ToContainTextAsync("Disabled account");
            await Expect(page.GetByTestId("check-server-connection-dialog")).ToHaveCountAsync(0);
            requests.ShouldBe(1);
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSaveOnlyValidatedManualTokenAfterOptionalCorrection(bool correctInvalidToken)
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts.Clear();
        var validations = 0;
        var validatedAt = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
        JsonElement? createRequest = null;
        app.Post("/api/PlexAccount/validate/token", async context =>
        {
            validations++;
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexTokenEndpointRequest>();
            var invalid = correctInvalidToken && validations == 1;
            request!.ManualAuthenticationToken.ShouldBe(invalid ? "invalid-token-1234567" : "manual-token-1234567");
            return new ValidatePlexTokenEndpointResponse
            {
                IsValidated = !invalid, IsUnAuthorized = invalid, Is2Fa = false, ClientId = "token-client",
                Username = "token-user", Email = "token@example.test", Title = "Token Plex", PlexId = 99,
                Uuid = "token-account-uuid", CustomAuthenticationToken = request.ManualAuthenticationToken,
                ValidatedAt = validatedAt, SubscriptionStatus = invalid ? PlexSubscriptionStatus.Unknown : PlexSubscriptionStatus.PlexPass,
            };
        });
        app.Post("/api/PlexAccount", async context =>
        {
            createRequest = await context.Request.ReadFromJsonAsync<JsonElement>();
            var request = createRequest.Value.Deserialize<PlexAccountDTO>(DefaultJsonSerializerOptions.ConfigStandard)!;
            var account = request with { Id = 99, PlexServerAccess = [], PlexLibraryAccess = [] };
            app.Accounts.Add(account);
            return account;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-dialog-auth-token-mode-button").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Manual token account");
            if (correctInvalidToken)
            {
                await page.GetByTestId("account-form-auth-token-input").FillAsync("invalid-token-1234567");
                await page.GetByTestId("account-dialog-validate-button").ClickAsync();
                await Expect(page.GetByTestId("auth-token-validation-dialog-invalid-token-alert")).ToBeVisibleAsync();
                await page.GetByTestId("auth-token-validation-dialog-hide-button").ClickAsync();
                await Expect(page.GetByTestId("auth-token-validation-dialog")).ToHaveCountAsync(0);
                createRequest.ShouldBeNull();
            }
            await page.GetByTestId("account-form-auth-token-input").FillAsync("manual-token-1234567");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("auth-token-validation-dialog")).ToBeVisibleAsync();
            await page.GetByTestId("auth-token-validation-dialog-hide-button").ClickAsync();
            await page.GetByTestId("account-dialog-save-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-card-id-99")).ToContainTextAsync("Manual token account");
            await Expect(page.GetByTestId("account-card-id-99")).ToContainTextAsync("Plex Pass");
            validations.ShouldBe(correctInvalidToken ? 2 : 1);
            var expected = new CreatePlexAccountEndpointRequest
            {
                CustomAuthenticationToken = "manual-token-1234567", AuthenticationToken = "", ClientId = "token-client",
                DisplayName = "Manual token account", Email = "token@example.test", Is2Fa = false, IsEnabled = true,
                IsMain = true, IsValidated = true, Password = "", PlexId = 99, Title = "Token Plex", Username = "token-user",
                Uuid = "token-account-uuid", ValidatedAt = validatedAt, SubscriptionStatus = PlexSubscriptionStatus.PlexPass,
            };
            var payload = createRequest.ShouldNotBeNull();
            JsonElement.DeepEquals(payload, JsonSerializer.SerializeToElement(expected, JsonSerializerOptions.Web)).ShouldBeTrue(payload.GetRawText());
        });
    }
}