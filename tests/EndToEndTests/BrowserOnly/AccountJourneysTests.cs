using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountJourneysTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldValidateAndPersistTokenAccountThenShowItAfterReload()
    {
        var app = new BrowserApp(servers: 0);
        var account = BrowserApp.Account() with
        {
            Id = 2, DisplayName = "Manual token account", Username = "plex-user", IsMain = false,
            CustomAuthenticationToken = "valid-token-value",
        };
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            var draft = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = false, ClientId = "account-client", Username = draft!.Username, Password = draft.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "credentials-token",
                IsValidated = true, ValidatedAt = null, Is2Fa = false,
            };
        });
        app.Post("/api/PlexAccount/validate/token", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexTokenEndpointRequest>();
            request!.ManualAuthenticationToken.ShouldBe("valid-token-value");
            return new ValidatePlexTokenEndpointResponse
            {
                IsUnAuthorized = false, ClientId = "account-client", Username = "plex-user", Email = "", Title = "",
                PlexId = 0, Uuid = "", CustomAuthenticationToken = request.ManualAuthenticationToken,
                IsValidated = true, ValidatedAt = null, Is2Fa = false, SubscriptionStatus = PlexSubscriptionStatus.Unknown,
            };
        });
        app.Post("/api/PlexAccount", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<CreatePlexAccountEndpointRequest>();
            request!.DisplayName.ShouldBe("Manual token account");
            request.CustomAuthenticationToken.ShouldBe("valid-token-value");
            request.AuthenticationToken.ShouldBeEmpty();
            var saved = account with
            {
                Id = 2, DisplayName = request.DisplayName, Username = request.Username, Password = request.Password,
                IsEnabled = request.IsEnabled, IsMain = request.IsMain, IsValidated = request.IsValidated,
                ValidatedAt = request.ValidatedAt, Uuid = request.Uuid, PlexId = request.PlexId, Email = request.Email,
                Title = request.Title, CustomAuthenticationToken = request.CustomAuthenticationToken, ClientId = request.ClientId,
                AuthenticationToken = request.AuthenticationToken, Is2Fa = request.Is2Fa,
            };
            app.Accounts.Add(saved);
            return saved;
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await Expect(page.GetByTestId("account-overview-add-account")).ToBeVisibleAsync();
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Manual token account");
            await page.GetByTestId("account-form-username-input").FillAsync("plex-user");
            await page.GetByTestId("account-form-password-input").FillAsync("test-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-save-button")).ToBeEnabledAsync();
            await Expect(page.GetByTestId("account-form-display-name-input")).ToHaveValueAsync("Manual token account");
            await page.GetByTestId("account-dialog-auth-token-mode-button").ClickAsync();
            await Expect(page.GetByTestId("account-form-display-name-input")).ToHaveValueAsync("Manual token account");
            await page.GetByTestId("account-form-auth-token-input").FillAsync("valid-token-value");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("auth-token-validation-dialog")).ToBeVisibleAsync();
            await page.GetByTestId("auth-token-validation-dialog-hide-button").ClickAsync();
            await Expect(page.GetByTestId("account-form-display-name-input")).ToHaveValueAsync("Manual token account");
            await page.GetByTestId("account-dialog-save-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("account-card-id-2")).ToContainTextAsync("Manual token account");
        });
    }

    [Test]
    public async Task ShouldKeepInvalidCredentialsEditableAndAllowValidationRetry()
    {
        var app = new BrowserApp(servers: 0);
        var attempts = 0;
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            attempts++;
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = attempts == 1, IsValidated = attempts != 1, Is2Fa = false,
                ClientId = "correct-client", Username = request!.Username, Password = request.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "",
                AuthenticationToken = attempts == 1 ? "" : "correct-token", ValidatedAt = null,
            };
        });
        app.Accounts.Clear();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Retry credentials");
            await page.GetByTestId("account-form-username-input").FillAsync("retry-user");
            await page.GetByTestId("account-form-password-input").FillAsync("wrong-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("auth-token-validation-dialog")).ToBeVisibleAsync();
            await page.GetByTestId("auth-token-validation-dialog-hide-button").ClickAsync();
            await Expect(page.GetByTestId("account-form-password-input")).ToBeEnabledAsync();
            await page.GetByTestId("account-form-password-input").FillAsync("right-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-save-button")).ToBeEnabledAsync();
            attempts.ShouldBe(2);
        });
    }

    [Test]
    public async Task ShouldClearModeSpecificFieldsWhilePreservingDisplayName()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts.Clear();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Preserved name");
            await page.GetByTestId("account-form-username-input").FillAsync("discarded-user");
            await page.GetByTestId("account-form-password-input").FillAsync("discarded-password");
            await page.GetByTestId("account-dialog-auth-token-mode-button").ClickAsync();
            await Expect(page.GetByTestId("account-form-auth-token-input")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("account-form-username-input")).ToHaveCountAsync(0);
            await page.GetByTestId("account-form-auth-token-input").FillAsync("manual-token");
            await page.GetByTestId("account-dialog-credentials-mode-button").ClickAsync();
            await Expect(page.GetByTestId("account-form-username-input")).ToHaveValueAsync("");
            await Expect(page.GetByTestId("account-form-password-input")).ToHaveValueAsync("");
            await Expect(page.GetByTestId("account-form-auth-token-input")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-form-display-name-input")).ToHaveValueAsync("Preserved name");
            await page.GetByTestId("account-form-username-input").FillAsync("cancel-user");
            await page.GetByTestId("account-form-password-input").FillAsync("cancel-password");
            await page.GetByTestId("account-dialog-form").GetByTestId("dialog-close-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await Expect(page.Locator("[data-cy^=account-card-id-]")).ToHaveCountAsync(0);
            await Expect(page).ToHaveURLAsync(app.Url("/settings/accounts"));
        });
    }

    [Test]
    [Arguments(320, 568)]
    [Arguments(568, 320)]
    [Arguments(768, 1024)]
    public async Task ShouldKeepAccountActionsUsableAtSupportedViewportSizes(int width, int height)
    {
        var app = new BrowserApp(servers: 0);
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(width, height);
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            async Task Actions(params string[] actions)
            {
                foreach (var action in actions)
                {
                    var button = page.GetByTestId($"account-dialog-{action}-button");
                    await Expect(button).ToBeVisibleAsync();
                    await page.WaitForFunctionAsync("el => { const a=el.closest('.account-dialog-actions'), b=el.getBoundingClientRect(), r=a.getBoundingClientRect(); return a.scrollWidth<=a.clientWidth+1 && b.width>=44 && b.height>=44 && b.left>=r.left && b.right<=r.right+1; }", await button.ElementHandleAsync());
                }
            }
            await Actions("validate", "save");
            var tabs = page.Locator(".account-dialog-tabs");
            await Expect(tabs.Locator(".q-tab")).ToHaveCountAsync(2);
            (await tabs.EvaluateAsync<bool>("el => el.scrollWidth<=el.clientWidth+1 && [...el.querySelectorAll('.q-tab')].every(tab=>tab.offsetWidth>=el.clientWidth/2-1)")).ShouldBeTrue();
            await page.GetByTestId("dialog-close-button").ClickAsync();
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await Actions("delete", "generate-token", "validate", "update");
        });
    }

    [Test]
    public async Task ShouldKeepAccountEditorOpenWhenDeleteIsCancelled()
    {
        var app = new BrowserApp(servers: 0);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-dialog-delete-button").ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToBeVisibleAsync();
            await page.GetByTestId("confirmation-dialog-cancel-button").ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-dialog-form")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("account-card-id-1")).ToBeVisibleAsync();
        });
    }
}
