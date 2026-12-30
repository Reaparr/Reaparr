using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountRecoveryTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldKeepCredentialsAndEditorOpenAfterCreateFailureThenSaveOnRetry()
    {
        var app = new BrowserApp(servers: 0);
        var creates = 0;
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = false, ClientId = "validated-client", Username = request!.Username, Password = request.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "validated-token",
                IsValidated = true, ValidatedAt = null, Is2Fa = false,
            };
        });
        app.Post("/api/PlexAccount", async context =>
        {
            creates++;
            if (creates == 1) return BrowserApp.Error(500, "Save failed");
            var request = await context.Request.ReadFromJsonAsync<CreatePlexAccountEndpointRequest>();
            var account = BrowserApp.Account(2) with
            {
                DisplayName = request!.DisplayName, Username = request.Username, Password = request.Password,
                IsEnabled = request.IsEnabled, IsMain = request.IsMain, IsValidated = request.IsValidated,
                ClientId = request.ClientId, AuthenticationToken = request.AuthenticationToken,
                CustomAuthenticationToken = request.CustomAuthenticationToken,
            };
            app.Accounts.Add(account);
            return account;
        });
        app.Accounts.Clear();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Retry account");
            await page.GetByTestId("account-form-username-input").FillAsync("retry-user");
            await page.GetByTestId("account-form-password-input").FillAsync("account-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-save-button")).ToBeEnabledAsync();
            await page.GetByTestId("account-dialog-save-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("account-form-username-input")).ToHaveValueAsync("retry-user");
            await page.GetByTestId("account-dialog-save-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("account-card-id-2")).ToContainTextAsync("Retry account");
            creates.ShouldBe(2);
        });
    }

    [Test]
    public async Task ShouldRetainTwoFactorChallengeAfterFailedCodeAndAllowSuccessfulRetry()
    {
        var app = new BrowserApp(servers: 0);
        var calls = 0;
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            calls++;
            if (calls == 2) return BrowserApp.Error(500, "Incorrect code");
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = false, ClientId = "two-factor-client", Username = request!.Username, Password = request.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "",
                IsValidated = calls > 2, ValidatedAt = null, Is2Fa = calls == 1,
            };
        });
        app.Accounts.Clear();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Two factor");
            await page.GetByTestId("account-form-username-input").FillAsync("factor-user");
            await page.GetByTestId("account-form-password-input").FillAsync("factor-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("2fa-code-verification-dialog")).ToBeVisibleAsync();
            var code = page.GetByTestId("2fa-code-verification-dialog").Locator("[data-test='single-input']").First;
            await code.FillAsync("111111");
            await Expect(page.GetByTestId("2fa-code-verification-error")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("account-dialog-save-button")).ToBeDisabledAsync();
            await code.FillAsync("123456");
            await Expect(page.GetByTestId("2fa-code-verification-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-dialog-save-button")).ToBeEnabledAsync();
            calls.ShouldBe(3);
        });
    }

    [Test]
    public async Task ShouldDeleteOnlyAfterConfirmationAndPreserveOtherAccounts()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts.Add(BrowserApp.Account(2) with { DisplayName = "Keep me", Username = "keep", IsMain = false });
        app.Delete("/api/PlexAccount/{id:int}", context =>
        {
            var id = int.Parse(context.Request.RouteValues["id"]!.ToString()!);
            app.Accounts.RemoveAll(x => x.Id == id);
            return BrowserApp.Result(true);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-dialog-delete-button").ClickAsync();
            await page.GetByTestId("confirmation-dialog-cancel-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToBeVisibleAsync();
            await page.GetByTestId("account-dialog-delete-button").ClickAsync();
            await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            await Expect(page.GetByTestId("account-card-id-1")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-card-id-2")).ToContainTextAsync("Keep me");
            await page.ReloadAsync();
            await Expect(page.GetByTestId("account-card-id-2")).ToContainTextAsync("Keep me");
        });
    }

}