using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccessReportTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string REFRESH = "/api/PlexAccount/refresh/";
    private const string DIALOG = "refresh-account-access-dialog";
    private const string LOADING = "refresh-account-access-loading";
    private const string ERROR = "refresh-account-access-error";
    private const string HIDE = "refresh-account-access-dialog-hide-btn";
    private const string SERVER = "access-dialog-title-server-1";
    private const string ACCOUNT = "account-selector-btn";
    private static PlexServerAccessRapportDTO Access(int id, string name, bool offline = false, bool failed = false, PlexAccessState state = PlexAccessState.Updated, bool library = true) => new()
    {
        PlexServerId = id, PlexServerName = name, State = state, IsServerOffline = offline, LibraryRefreshFailed = failed,
        LibraryAccess = !library || offline || failed ? [] : [new PlexLibraryAccessRapportDTO { PlexServerId = id, PlexLibraryId = id, PlexLibraryName = $"Library {id}", State = PlexAccessState.Granted }],
    };
    private static RefreshPlexAccountAccessRapportDTO Report(int account, params List<PlexServerAccessRapportDTO> access) =>
        new(account, $"Account {account}") { Access = access };
    private static BrowserApp Accounts()
    {
        var app = new BrowserApp(3);
        for (var id = 2; id <= 3; id++)
        {
            var account = app.Accounts[0] with { Id = id, IsMain = false, Username = $"user{id}", DisplayName = $"Account {id}" };
            app.Accounts.Add(account);
        }
        return app;
    }
    private static async Task Menu(IPage page)
    {
        await page.GotoAsync("/empty");
        await page.GetByTestId(ACCOUNT).ClickAsync();
    }
    private static async Task Close(IPage page)
    {
        await page.GetByTestId(HIDE).ClickAsync();
        await Expect(page.GetByTestId(DIALOG)).ToHaveCountAsync(0);
    }
    private static async Task Backdrop(IPage page)
    {
        await page.WaitForFunctionAsync("() => document.elementFromPoint(5, 5)?.classList.contains('q-dialog__backdrop')");
        await page.Mouse.ClickAsync(5, 5);
        await Expect(page.GetByTestId(DIALOG)).ToBeVisibleAsync();
    }

    [Test]
    [Arguments("repeat")]
    [Arguments("retry")]
    [Arguments("mixed")]
    public async Task ShouldReopenHiddenRefreshWithOnlyCurrentResults(string mode)
    {
        var app = Accounts();
        var id = mode == "repeat" ? 1 : 0;
        var releases = new[] { new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var reads = 0;
        app.Get(REFRESH + id, async ctx =>
        {
            var attempt = Interlocked.Increment(ref reads);
            if (mode == "retry" && attempt == 2) return Array.Empty<object>();
            await releases[attempt - 1].Task.WaitAsync(ctx.RequestAborted);
            if (mode == "retry") return BrowserApp.Error(502, "Plex could not return server access.");
            if (mode == "mixed")             return new List<RefreshPlexAccountAccessRapportDTO> { Report(1, Access(1, "Server 1", true)), Report(2, Access(2, "Server 2")), Report(3, Access(3, "Server 3")) };
            return new[] { Report(1, Access(1, $"Source {attempt}")) };
        });
        await app.RunAsync(Browser, async page =>
        {
            await Menu(page);
            for (var round = 1; round <= (mode == "repeat" ? 2 : 1); round++)
            {
                var response = page.WaitForResponseAsync(app.Url(REFRESH + id));
                try
                {
                    await page.GetByTestId($"refresh-account-{id}-btn").ClickAsync();
                    await Expect(page.GetByTestId(DIALOG)).ToHaveCountAsync(1);
                    await Expect(page.GetByTestId(LOADING)).ToContainTextAsync("Refreshing Plex account access");
                    await Expect(page.GetByTestId("refresh-account-access-tab-1")).ToHaveCountAsync(0);
                    await Expect(page.GetByTestId(SERVER)).ToHaveCountAsync(0);
                    if (mode == "retry") await Backdrop(page);
                    await Close(page);
                }
                finally { releases[round - 1].TrySetResult(); }
                (await response).Status.ShouldBe(mode == "retry" ? 502 : 200);
                await Expect(page.GetByTestId(DIALOG)).ToBeVisibleAsync();
                reads.ShouldBe(round);
                if (mode == "retry")
                {
                    await Expect(page.GetByTestId(ERROR)).ToContainTextAsync("HTTP 502");
                    await Expect(page.GetByTestId(ERROR)).ToContainTextAsync("Plex could not return server access.");
                    var retry = page.GetByTestId("refresh-account-access-retry");
                    (await page.RunAndWaitForResponseAsync(() => retry.PressAsync("Enter"), app.Url(REFRESH + id))).Status.ShouldBe(200);
                    await Expect(page.GetByTestId("refresh-account-access-empty")).ToContainTextAsync("no access reports");
                    await Expect(retry).ToHaveCountAsync(0);
                    await Expect(page.GetByTestId(ERROR)).ToHaveCountAsync(0);
                }
                else if (mode == "mixed")
                {
                    await Expect(page.GetByTestId("access-dialog-server-offline-text-1")).ToBeVisibleAsync();
                    await page.GetByTestId("refresh-account-access-tab-2").ClickAsync();
                    await Expect(page.GetByTestId("access-dialog-title-server-2")).ToHaveTextAsync("Server 2");
                }
                else
                {
                    await Expect(page.GetByTestId(SERVER)).ToHaveTextAsync($"Source {round}");
                    await Backdrop(page);
                    await Expect(page.GetByTestId(SERVER)).ToBeVisibleAsync();
                }
                await Close(page);
            }
            reads.ShouldBe(mode == "mixed" ? 1 : 2);
        });
    }

    [Test]
    public async Task ShouldRetainSuccessfulReportsAlongsidePartialFailure()
    {
        var app = Accounts();
        app.Get(REFRESH + 0, _ => BrowserApp.Result(Results.Json(new
        {
            isSuccess = false, statusCode = 502, value = new[] { Report(1, Access(1, "Server 1")) },
            errors = new[] { new { message = "Plex unavailable", metadata = new { }, reasons = Array.Empty<string>() } }, successes = Array.Empty<string>(),
        }, statusCode: 502)));
        await app.RunAsync(Browser, async page =>
        {
            await Menu(page);
            await page.GetByTestId("refresh-account-0-btn").ClickAsync();
            await Expect(page.GetByTestId(ERROR)).ToContainTextAsync("Some Plex accounts");
            await Expect(page.GetByTestId(ERROR)).ToContainTextAsync("Plex unavailable");
            await Expect(page.GetByTestId(SERVER)).ToHaveTextAsync("Server 1");
            await Close(page);
        });
    }

    [Test]
    public async Task ShouldKeepFailedLibraryListOfflineAndHealthyStatusesDistinctAcrossAccountTabs()
    {
        var app = Accounts();
        var reports = Enumerable.Range(1, 3).Select(id => Report(id, Access(1, "Server 1", failed: true), Access(2, "Server 2", true), Access(3, "Server 3"))).ToArray();
        app.Get(REFRESH + "{id:int}", ctx =>
        {
            var id = int.Parse(ctx.Request.RouteValues["id"]!.ToString()!);
            return BrowserApp.Result(id == 0 ? reports : new[] { reports[id - 1] });
        });
        await app.RunAsync(Browser, async page =>
        {
            await Menu(page);
            for (var id = 0; id <= 3; id++)
            {
                await page.GetByTestId($"refresh-account-{id}-btn").ClickAsync();
                foreach (var account in id == 0 ? new[] { 1, 2, 3 } : [id])
                {
                    await page.GetByTestId($"refresh-account-access-tab-{account}").ClickAsync();
                    var tree = page.GetByTestId($"refresh-account-access-tree-{account}");
                    for (var server = 1; server <= 3; server++)
                        await Expect(tree.GetByTestId($"access-row-server-{server}").GetByTestId($"access-dialog-title-server-{server}")).ToHaveTextAsync($"Server {server}");
                    var failed = tree.GetByTestId("access-row-server-1");
                    await Expect(failed.GetByTestId("status-indicator-library-refresh-failed-1")).ToBeVisibleAsync();
                    await Expect(failed.GetByTestId("status-indicator-online")).ToHaveCountAsync(0);
                    await Expect(failed.GetByTestId("status-indicator-offline")).ToHaveCountAsync(0);
                    await Expect(tree.GetByTestId("access-dialog-library-refresh-failed-text-1")).ToBeVisibleAsync();
                    await Expect(tree.GetByTestId("access-row-server-2").GetByTestId("status-indicator-offline")).ToBeVisibleAsync();
                    await Expect(tree.GetByTestId("access-dialog-server-offline-text-2")).ToBeVisibleAsync();
                    await Expect(tree.GetByTestId("access-row-server-3").GetByTestId("status-indicator-online")).ToBeVisibleAsync();
                    await Expect(tree.GetByTestId("access-row-server-3-lib-3").GetByTestId("access-dialog-title-server-3-lib-3")).ToContainTextAsync("Library 3");
                }
                await Close(page);
            }
        });
    }

    [Test]
    public async Task ShouldDistinguishSameNamedRegistrationsWithKeyboardAndPointerTooltips()
    {
        var app = new BrowserApp(3);
        for (var i = 0; i < 3; i++)
        {
            app.Servers[i].Name = "DragonFlix";
            app.Servers[i].IsEnabled = i != 0;
            app.Servers[i].Presence = i == 0;
            app.Servers[i].LastSeenAt = i == 0 ? DateTime.Parse("2026-12-14T22:16:28Z") : DateTime.Parse("2026-02-12T10:53:24Z");
        }
        app.Get(REFRESH + 1, _ => BrowserApp.Result(new[] { Report(1, Access(1, "DragonFlix", library: false), Access(2, "DragonFlix", true), Access(3, "DragonFlix", state: PlexAccessState.Revoked, library: false)) }));
        await app.RunAsync(Browser, async page =>
        {
            await Menu(page);
            await page.GetByTestId("refresh-account-1-btn").ClickAsync();
            await Expect(page.GetByTestId("access-dialog-server-disabled-text-1")).ToContainTextAsync("Disabled in Reaparr. Refresh skipped.");
            await Expect(page.GetByTestId("access-row-server-1").GetByTestId("status-indicator-online")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("access-row-server-3").GetByTestId("status-indicator-unchecked")).ToBeVisibleAsync();
            foreach (var (id, state, time) in new[] { (1, "disabled", "22:16:28 - 14/12/2026"), (2, "offline", "10:53:24 - 12/02/2026") })
            {
                await Expect(page.GetByTestId($"access-dialog-title-server-{id}")).ToHaveTextAsync("DragonFlix");
                await Expect(page.GetByTestId($"access-row-server-{id}").GetByTestId("status-indicator-" + state)).ToBeVisibleAsync();
                var status = page.GetByTestId($"access-server-status-{id}");
                if (id == 1) await status.FocusAsync(); else await status.HoverAsync();
                var tip = page.GetByTestId($"access-server-tooltip-{id}");
                await Expect(tip).ToContainTextAsync($"Server ID: {id}");
                await Expect(tip).ToContainTextAsync("Last seen by Plex:");
                await Expect(tip).ToContainTextAsync(time);
                await Expect(tip).ToBeInViewportAsync(new() { Ratio = 1 });
                if (id == 1) await status.PressAsync("Escape"); else await page.Mouse.MoveAsync(0, 0);
                await Expect(tip).ToHaveCountAsync(0);
            }
            await Close(page);
        });
    }

    [Test]
    [Arguments("account")]
    [Arguments("server")]
    [Arguments("library")]
    [Arguments("none")]
    public async Task ShouldIndependentlyMaskReportNames(string mask)
    {
        var app = new BrowserApp();
        app.Settings.DebugSettings.MaskAccountNames = mask == "account";
        app.Settings.DebugSettings.MaskServerNames = mask == "server";
        app.Settings.DebugSettings.MaskLibraryNames = mask == "library";
        app.Get(REFRESH + 1, _ => BrowserApp.Result(new[] { Report(1, Access(1, "Report Server")) }));
        await app.RunAsync(Browser, async page =>
        {
            await Menu(page);
            await page.GetByTestId("refresh-account-1-btn").ClickAsync();
            await Expect(page.GetByTestId("refresh-account-access-tab-1")).ToHaveTextAsync(mask == "account" ? "**MASKED**" : "Account 1");
            await Expect(page.GetByTestId(SERVER)).ToHaveTextAsync(mask == "server" ? "**MASKED**" : "Report Server");
            await Expect(page.GetByTestId(SERVER + "-lib-1")).ToHaveTextAsync(mask == "library" ? "**MASKED**" : "Library 1");
        });
    }

    [Test]
    public async Task ShouldKeepSidebarRefreshPendingWhenReportIsHidden()
    {
        var app = new BrowserApp();
        app.Libraries.Clear();
        app.Accounts[0] = app.Accounts[0] with { PlexLibraryAccess = [] };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        app.Post("/api/PlexServer/1/refresh-access", async ctx =>
        {
            calls++;
            await release.Task.WaitAsync(ctx.RequestAborted);
            return new[] { Report(1, Access(1, "Server 1", library: false)) };
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await page.GetByTestId("server-drawer-item-1").First.ClickAsync();
            var refresh = page.GetByTestId("server-drawer-item-1-no-libraries").First;
            var all = page.GetByTestId("refresh-account-0-btn");
            try
            {
                await refresh.ClickAsync();
                await Expect(page.GetByTestId(LOADING)).ToBeVisibleAsync();
                await Close(page);
                await Expect(page.GetByTestId("server-drawer-item-1-refresh-loading").First).ToBeVisibleAsync();
                await page.GetByTestId(ACCOUNT).ClickAsync();
                await Expect(all).ToBeDisabledAsync();
                await Expect(page.GetByTestId("refresh-account-1-btn")).ToBeDisabledAsync();
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId(SERVER)).ToHaveTextAsync("Server 1");
            calls.ShouldBe(1);
            await Close(page);
            await Expect(all).ToBeEnabledAsync();
            await page.Keyboard.PressAsync("Escape");
            await refresh.ClickAsync();
            await Expect(page.GetByTestId(SERVER)).ToHaveTextAsync("Server 1");
            calls.ShouldBe(2);
            await Close(page);
        });
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldMarkOnlyInaccessibleDrawerEntries(bool splitGrants)
    {
        var app = new BrowserApp();
        if (splitGrants)
        {
            var other = app.Accounts[0] with { Id = 2, IsMain = false, PlexServerAccess = [] };
            app.Accounts.Add(other);
        }
        else app.Accounts[0] = app.Accounts[0] with { PlexServerAccess = [] };
        app.Accounts[0] = app.Accounts[0] with { PlexLibraryAccess = [] };
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            var name = page.GetByTestId("server-drawer-item-1").First.Locator(".server-name-text");
            if (!splitGrants)
            {
                await Expect(name).ToContainClassAsync("inaccessible-item-text");
                await Expect(name).ToHaveCSSAsync("text-decoration-line", "line-through");
                return;
            }
            await Expect(name).Not.ToContainClassAsync("inaccessible-item-text");
            await name.ClickAsync();
            var library = page.GetByTestId("server-drawer-library-1").First;
            await Expect(library).ToContainClassAsync("inaccessible-item-text");
            await library.ClickAsync();
            await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/movies/1");
            await Expect(page.GetByTestId("media-overview-inaccessible-library-banner")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("media-overview-bar-header").Locator(".inaccessible-library-title")).ToContainTextAsync("Library 1");
        });
    }
}
