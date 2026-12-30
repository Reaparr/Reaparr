using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountCredentialsRecoveryTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldBlockCredentialEditingWhileLoadingAndAllowCorrectedSaveAfterRejection()
    {
        var app = new BrowserApp(servers: 0);
        var credentials = new AppCredentialsDTO("ExistingUser22", "masked-password", false);
        var reads = 0;
        var saves = 0;
        var firstLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Authentication", async context =>
        {
            var read = Interlocked.Increment(ref reads);
            if (read == 1) await firstLoad.Task.WaitAsync(context.RequestAborted);
            if (read == 2)
            {
                refreshStarted.TrySetResult();
                await releaseRefresh.Task.WaitAsync(context.RequestAborted);
            }
            return credentials;
        });
        app.Put("/api/Authentication", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<UpdateCredentialsEndpointRequest>();
            saves++;
            if (request!.Password is not null) throw new InvalidOperationException("Password must be null when credentials are unchanged");
            if (saves == 1) return BrowserApp.Error(400, "Username contains an invalid character");
            credentials = new AppCredentialsDTO(request.Username!, "masked-password", false);
            return null;
        });
        await app.RunAsync(Browser, async page =>
        {
            try
            {
                await page.GotoAsync("/settings/accounts");
                await Expect(page.GetByTestId("app-username-input")).ToBeDisabledAsync();
                await Expect(page.GetByTestId("app-password-input")).ToBeDisabledAsync();
                await Expect(page.GetByTestId("save-credentials-button")).ToBeDisabledAsync();
            }
            finally { firstLoad.TrySetResult(); }
            await Expect(page.GetByTestId("app-username-input")).ToHaveValueAsync("ExistingUser22");
            await page.GetByTestId("app-username-input").FillAsync("Invalid Username");
            await page.GetByTestId("save-credentials-button").ClickAsync();
            await Expect(page.GetByTestId("app-username-input")).ToHaveValueAsync("Invalid Username");
            await Expect(page.GetByTestId("save-credentials-button")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("base-btn-negative", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await page.GetByTestId("app-username-input").FillAsync("RecoveredUser22");
            try
            {
                await page.GetByTestId("save-credentials-button").ClickAsync();
                await refreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current!.Execution.CancellationToken);
                await Expect(page.GetByTestId("app-username-input")).ToBeDisabledAsync();
                await Expect(page.GetByTestId("save-credentials-button")).ToBeDisabledAsync();
            }
            finally { releaseRefresh.TrySetResult(); }
            await Expect(page.GetByTestId("app-username-input")).ToBeEnabledAsync();
            await Expect(page.GetByTestId("app-username-input")).ToHaveValueAsync("RecoveredUser22");
            await Expect(page.GetByTestId("save-credentials-button")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("base-btn-positive", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            saves.ShouldBe(2);
            reads.ShouldBe(2);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("app-username-input")).ToHaveValueAsync("RecoveredUser22");
        });
    }
}