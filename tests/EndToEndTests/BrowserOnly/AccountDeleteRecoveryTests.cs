namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccountDeleteRecoveryTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldCloseDialogAndRetainOtherAccountWhenRefreshFailsAfterCommittedDeletion()
    {
        var app = new BrowserApp(servers: 0);
        app.Accounts.Add(BrowserApp.Account(2) with { DisplayName = "Retained account", Username = "retained", IsMain = false });
        app.Delete("/api/PlexAccount/{id:int}", context =>
        {
            var id = int.Parse(context.Request.RouteValues["id"]!.ToString()!);
            app.Accounts.RemoveAll(x => x.Id == id);
            return BrowserApp.Result(true);
        });
        var accountRefreshes = 0;
        app.Get("/api/PlexAccount", _ =>
        {
            accountRefreshes++;
            return accountRefreshes == 1 ? BrowserApp.Result(app.Accounts) : BrowserApp.Result(BrowserApp.Error(500, "Account refresh failed"));
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/accounts");
            await page.GetByTestId("account-card-id-1").ClickAsync();
            await page.GetByTestId("account-dialog-delete-button").ClickAsync();
            await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-card-id-1")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("account-card-id-2")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            accountRefreshes.ShouldBe(2);
        });
    }
}