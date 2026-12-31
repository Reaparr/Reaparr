using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountFreshnessTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldSaveMetadataWithoutRevalidationAndRequireValidationForChangedCredentials()
    {
        var app = new BrowserApp(servers: 0);
        var validationCount = 0;
        app.Accounts[0] = app.Accounts[0] with { Username = "saved-user", Password = "OriginalPassword123!", HasPassword = true, CustomAuthenticationToken = "" };
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            validationCount++;
            var request = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = false, ClientId = "validated-client", Username = "normalized-user", Password = request!.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "", IsValidated = true,
                ValidatedAt = null, Is2Fa = false,
            };
        });
        app.Put("/api/PlexAccount", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<PlexAccountDTO>();
            app.Accounts[0] = request!;
            return app.Accounts[0];
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Metadata renamed");
            await page.GetByTestId("account-dialog-update-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            validationCount.ShouldBe(0);
            await page.ReloadAsync();
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-form-username-input").FillAsync("changed-user");
            await page.GetByTestId("account-form-password-input").FillAsync("ChangedPassword456!");
            await Expect(page.GetByTestId("account-dialog-update-button")).ToBeDisabledAsync();
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-update-button")).ToBeEnabledAsync();
            await Expect(page.GetByTestId("account-form-username-input")).ToHaveValueAsync("normalized-user");
            await page.GetByTestId("account-dialog-update-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            validationCount.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldKeepNewestCredentialsWhenAnOlderValidationReturnsLater()
    {
        var app = new BrowserApp(servers: 0);
        var releaseOld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var validationCount = 0;
        app.Accounts[0] = app.Accounts[0] with { Username = "saved-user", Password = "OriginalPassword123!", HasPassword = true };
        app.Post("/api/PlexAccount/validate/credentials", async context =>
        {
            Interlocked.Increment(ref validationCount);
            var body = await context.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>();
            if (body!.Username == "old-user")
            {
                await releaseOld.Task.WaitAsync(context.RequestAborted);
                return new ValidatePlexCredentialsDTO
                {
                    IsUnAuthorized = false, ClientId = "current-client", Username = "stale-provider-user", Password = body.Password,
                    Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "", IsValidated = true,
                    ValidatedAt = null, Is2Fa = false,
                };
            }
            return new ValidatePlexCredentialsDTO
            {
                IsUnAuthorized = false, ClientId = "current-client", Username = "new-provider-user", Password = body.Password,
                Email = "", Title = "", PlexId = 0, Uuid = "", AuthenticationToken = "", IsValidated = true,
                ValidatedAt = null, Is2Fa = false,
            };
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-form-username-input").FillAsync("old-user");
            await page.GetByTestId("account-form-password-input").FillAsync("OldPassword123!");
            var validate = page.GetByTestId("account-dialog-validate-button");
            try
            {
                var oldRequest = await page.RunAndWaitForRequestAsync(() => validate.ClickAsync(),
                    request => request.Method == "POST" && request.Url == app.Url("/api/PlexAccount/validate/credentials"));
                await page.GetByTestId("account-form-username-input").FillAsync("new-user");
                await page.GetByTestId("account-form-password-input").FillAsync("NewPassword123!");
                await validate.ClickAsync();
                await Expect(page.GetByTestId("account-form-username-input")).ToHaveValueAsync("new-provider-user");
                var oldResponse = await page.RunAndWaitForResponseAsync(() =>
                {
                    releaseOld.SetResult();
                    return Task.CompletedTask;
                }, response => response.Request == oldRequest);
                var payload = (await oldResponse.JsonAsync()).ShouldNotBeNull();
                payload.GetProperty("value").GetProperty("username").GetString().ShouldBe("stale-provider-user");
                await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(resolve))");
            }
            finally { releaseOld.TrySetResult(); }
            await Expect(page.GetByTestId("account-form-username-input")).ToHaveValueAsync("new-provider-user");
            validationCount.ShouldBe(2);
            await Expect(page.GetByTestId("account-dialog-update-button")).ToBeEnabledAsync();
        });
    }
}