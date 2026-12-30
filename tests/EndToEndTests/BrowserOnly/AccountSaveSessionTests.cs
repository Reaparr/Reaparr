using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountSaveSessionTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldKeepNewerDialogPendingWhileEarlierAccountSaveCompletes()
    {
        var app = new BrowserApp(servers: 0);
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new[] { new TaskCompletionSource<PlexAccountDTO>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource<PlexAccountDTO>(TaskCreationOptions.RunContinuationsAsynchronously) };
        app.Accounts.Add(BrowserApp.Account(2) with { DisplayName = "Second", Username = "second-user", Password = "Password123!", HasPassword = true, IsMain = false });
        app.Put("/api/PlexAccount", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<PlexAccountDTO>();
            var id = request!.Id;
            requests[id - 1].SetResult(request);
            var gate = id == 1 ? firstRelease : secondRelease;
            await gate.Task.WaitAsync(context.RequestAborted);
            var current = app.Accounts.Single(x => x.Id == id);
            app.Accounts[id - 1] = request;
            return current;
        });
        await app.RunAsync(Browser, async page =>
        {
            async Task Finish(TaskCompletionSource gate)
            {
                var refreshes = new[] { "PlexAccount", "PlexServer", "PlexLibrary" }.Select(name => page.WaitForResponseAsync(r => r.Request.Method == "GET" && r.Url == app.Url("/api/" + name))).ToArray();
                gate.SetResult();
                foreach (var response in await Task.WhenAll(refreshes)) response.Status.ShouldBe(200);
            }
            try
            {
            await page.RouteAsync("**/api/PlexAccount", async route =>
            {
                if (route.Request.Method != "PUT") await route.ContinueAsync();
                else await route.FulfillAsync(new() { Response = await route.FetchAsync() });
            });
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("First saved account");
            await page.GetByTestId("account-dialog-update-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-update-button").Locator(".q-spinner")).ToBeVisibleAsync();
            (await requests[0].Task.WaitAsync(TimeSpan.FromSeconds(10))).DisplayName.ShouldBe("First saved account");
            await page.GetByTestId("dialog-close-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await page.GetByTestId("account-card-id-2").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Second saved account");
            await page.GetByTestId("account-dialog-update-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-update-button").Locator(".q-spinner")).ToBeVisibleAsync();
            (await requests[1].Task.WaitAsync(TimeSpan.FromSeconds(10))).DisplayName.ShouldBe("Second saved account");
            await Finish(firstRelease);
            await Expect(page.GetByTestId("account-form-username-input")).ToHaveValueAsync("second-user");
            await Expect(page.GetByTestId("account-form-display-name-input")).ToHaveValueAsync("Second saved account");
            await Expect(page.GetByTestId("account-dialog-update-button").Locator(".q-spinner")).ToBeVisibleAsync();
            await Finish(secondRelease);
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("account-card-id-1")).ToContainTextAsync("First saved account");
            await Expect(page.GetByTestId("account-card-id-2")).ToContainTextAsync("Second saved account");
            }
            finally { firstRelease.TrySetResult(); secondRelease.TrySetResult(); }
        });
    }
}