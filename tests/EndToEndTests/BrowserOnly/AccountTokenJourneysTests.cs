using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountTokenJourneysTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldHideTokenGenerationForManuallyTokenAuthenticatedAccount()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts[0] = app.Accounts[0] with { CustomAuthenticationToken = "manual-token", HasPassword = false };
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-generate-token-button")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldShowTokenGenerationErrorAndRecoverOnReopen()
    {
        var app = new BrowserApp(servers: 0);
        var attempts = 0;
        app.Get("/api/PlexAccount/generate-token/{id:int}", _ =>
        {
            attempts++;
            if (attempts == 1) return BrowserApp.Result(BrowserApp.Error(500, "Plex token generation failed"));
            if (attempts == 2) return BrowserApp.Result(new { isUnAuthorized = true, needsVerificationCode = false, plexAuthToken = "" });
            return BrowserApp.Result(new { isUnAuthorized = false, needsVerificationCode = false, plexAuthToken = "retried-token" });
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-dialog-generate-token-button").ClickAsync();
            await Expect(page.GetByTestId("generate-token-error")).ToContainTextAsync("Plex token generation failed");
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("generate-token-dialog-token-input")).ToHaveValueAsync("");
            await page.GetByTestId("generate-token-dialog-hide-button").ClickAsync();
            await Expect(page.GetByTestId("generate-token-dialog")).ToHaveCountAsync(0);
            await page.GetByTestId("account-dialog-generate-token-button").ClickAsync();
            await Expect(page.GetByTestId("generate-token-error")).ToContainTextAsync("username or password");
            await Expect(page.GetByTestId("generate-token-dialog-copy-button")).ToHaveCountAsync(0);
            await page.GetByTestId("generate-token-dialog-hide-button").ClickAsync();
            await page.GetByTestId("account-dialog-generate-token-button").ClickAsync();
            await Expect(page.GetByTestId("generate-token-dialog-token-input")).ToHaveValueAsync("retried-token");
            await Expect(page.GetByTestId("generate-token-error")).ToHaveCountAsync(0);
            attempts.ShouldBe(3);
            await page.GetByTestId("generate-token-dialog-copy-button").ClickAsync();
        });
    }

    [Test]
    public async Task ShouldDiscardCodePromptWhenSwitchingAccounts()
    {
        var app = new BrowserApp(servers: 0);
        var second = app.Accounts[0] with { Id = 2, IsMain = false, DisplayName = "Second account" };
        app.Accounts.Add(second);
        app.Get("/api/PlexAccount/generate-token/1", _ => BrowserApp.Result(new { isUnAuthorized = false, needsVerificationCode = true, plexAuthToken = "" }));
        app.Get("/api/PlexAccount/generate-token/2", ctx =>
        {
            ctx.Request.Query[nameof(GeneratePlexTokenEndpointRequest.VerificationCode)].ToString().ShouldBeEmpty();
            return BrowserApp.Result(new { isUnAuthorized = false, needsVerificationCode = false, plexAuthToken = "second-account-token" });
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.AddInitScriptAsync(ServerDialogTests.Copy);
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-dialog-generate-token-button").ClickAsync();
            await page.GetByTestId("2fa-code-verification-input").Locator("[data-test=single-input]").First.FillAsync("1");
            await page.GetByTestId("generate-token-dialog-hide-button").ClickAsync();
            await page.GetByTestId("account-dialog-form").GetByTestId("dialog-close-button").ClickAsync();
            await page.GetByTestId("account-card-id-2").ClickAsync();
            await page.GetByTestId("account-dialog-generate-token-button").ClickAsync();
            await Expect(page.GetByTestId("generate-token-dialog-token-input")).ToHaveValueAsync("second-account-token");
            await page.GetByTestId("generate-token-dialog-copy-button").ClickAsync();
            await page.WaitForFunctionAsync("() => window.copies.includes('second-account-token')");
        });
    }

    [Test]
    public async Task ShouldGenerateTokenAfterSubmittingTwoFactorCode()
    {
        var app = new BrowserApp(servers: 0);
        app.Get("/api/PlexAccount/generate-token/{id:int}", context =>
        {
            if (context.Request.Query.TryGetValue("verificationCode", out var code) && code.ToString() == "123456")
                return BrowserApp.Result(new { isUnAuthorized = false, needsVerificationCode = false, plexAuthToken = "2fa-token" });
            return BrowserApp.Result(new { isUnAuthorized = false, needsVerificationCode = true, plexAuthToken = "" });
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-dialog-generate-token-button").ClickAsync();
            await Expect(page.GetByTestId("2fa-code-verification-input")).ToBeVisibleAsync();
            var inputs = page.GetByTestId("2fa-code-verification-input").Locator("[data-test='single-input']");
            for (var index = 0; index < 6; index++) await inputs.Nth(index).FillAsync("123456"[index].ToString());
            await Expect(page.GetByTestId("generate-token-dialog-token-input")).ToHaveValueAsync("2fa-token");
            await page.GetByTestId("generate-token-dialog-copy-button").ClickAsync();
        });
    }

    [Test]
    public async Task ShouldShowStoredSubscriptionStatusesWithoutFetchingAccountDetails()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts[0] = app.Accounts[0] with { SubscriptionStatus = PlexSubscriptionStatus.PlexPass };
        app.Accounts.Add(BrowserApp.Account(2) with { DisplayName = "Remote account", Username = "remote", IsMain = false, SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass });
        app.Accounts.Add(BrowserApp.Account(3) with { DisplayName = "Free account", Username = "free", IsMain = false, SubscriptionStatus = PlexSubscriptionStatus.None });
        var detailRequests = 0;
        app.Get("/api/PlexAccount/{id:int}", _ => { detailRequests++; return BrowserApp.Result(app.Accounts[0]); });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await Expect(page.GetByTestId("account-card-id-1")).ToContainTextAsync("Plex Pass");
            await Expect(page.GetByTestId("account-card-id-2")).ToContainTextAsync("Remote Watch Pass");
            await Expect(page.GetByTestId("account-card-id-3")).ToContainTextAsync("No Pass");
            var card = page.GetByTestId("account-card-id-1");
            var size = await card.Locator(".q-chip").Filter(new() { HasText = "Plex Pass" }).BoundingBoxAsync();
            await card.ClickAsync();
            var passes = page.GetByTestId("account-dialog-passes");
            await Expect(passes.GetByTestId("account-subscription-pass-chip-plex-pass")).ToBeVisibleAsync();
            await Expect(passes.GetByTestId("account-subscription-pass-chip-remote-watch-pass")).ToHaveCountAsync(0);
            await Expect(page.Locator(".account-details-table")).ToHaveCountAsync(0);
            await page.WaitForFunctionAsync("([w,h]) => { const el=document.querySelector('[data-cy=account-dialog-passes] .q-chip'); return el && el.offsetWidth===w && el.offsetHeight===h; }", new[] { Math.Round(size!.Width), Math.Round(size.Height) });
            await page.GetByTestId("account-dialog-form").GetByTestId("dialog-close-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await page.GetByTestId("account-card-id-2").ClickAsync();
            await Expect(passes.GetByTestId("account-subscription-pass-chip-remote-watch-pass")).ToContainTextAsync("Remote Watch Pass");
            await Expect(page.GetByTestId("account-subscription-plan")).ToHaveCountAsync(0);
            detailRequests.ShouldBe(0);
        });
    }

    [Test]
    public async Task ShouldShowSubscriptionInTokenValidationDialog()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts.Clear();
        app.Post("/api/PlexAccount/validate/token", async context =>
        {
            var request = (await context.Request.ReadFromJsonAsync<ValidatePlexTokenEndpointRequest>()).ShouldNotBeNull();
            request.PlexAccountId.ShouldBe(0);
            request.DisplayName.ShouldBe("Token Pass User");
            request.ManualAuthenticationToken.ShouldBe("pass-token");
            return new ValidatePlexTokenEndpointResponse
            {
                IsUnAuthorized = false, IsValidated = true, Is2Fa = false, ClientId = "token-client",
                Username = "token-user", Email = "", Title = "", PlexId = 0, Uuid = "",
                CustomAuthenticationToken = request.ManualAuthenticationToken, ValidatedAt = null,
                SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass,
            };
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-passes")).ToHaveCountAsync(0);
            await page.GetByTestId("account-dialog-auth-token-mode-button").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Token Pass User");
            await page.GetByTestId("account-form-auth-token-input").FillAsync("pass-token");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("auth-token-validation-dialog")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("auth-token-validation-dialog").GetByTestId("account-subscription-pass-chip-remote-watch-pass")).ToContainTextAsync("Remote Watch Pass");
            await Expect(page.GetByTestId("account-dialog-passes").GetByTestId("account-subscription-pass-chip-remote-watch-pass")).ToBeVisibleAsync();
            await page.GetByTestId("auth-token-validation-dialog-hide-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-passes").GetByTestId("account-subscription-pass-chip-remote-watch-pass")).ToBeVisibleAsync();
        });
    }
}