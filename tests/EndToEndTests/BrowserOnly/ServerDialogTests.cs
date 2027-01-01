using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ServerDialogTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string INFO = "server-information";
    private const string DIALOG = "server-dialog-cy";
    private const string CAPABILITIES = "server-data-capabilities";
    private const string NETWORK = "server-data-network";
    private const string ACCOUNTS = "server-data-accounts";
    private const string SYNC = "server-plex-sync";
    private const string CAP_URL = "/api/PlexServer/{id:int}/capabilities";
    private const string LOCATION = "/api/PlexServer/{id:int}/location";
    private const string EXPORT = "server-stats-export-image";
    internal const string Copy = """
        window.copies = [];
        Object.defineProperty(navigator, 'clipboard', { value: { writeText: async text => { window.copies.push(text); } } });
        document.addEventListener('copy', () => {
            const field = Array.from(document.querySelectorAll('textarea')).find(el => el.selectionEnd > el.selectionStart);
            window.copies.push(field ? field.value.slice(field.selectionStart, field.selectionEnd) : window.getSelection().toString());
        });
        """;
    private static readonly DateTime _now = new(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
    // Playwright's clock replaces native timers and returns plain Date instances from TZDate's super().
    private static Task FixCurrentTime(IPage page) => page.AddInitScriptAsync($$"""
        (() => {
            const now = () => {{new DateTimeOffset(_now).ToUnixTimeMilliseconds()}};
            window.Date = new Proxy(Date, {
                get: (target, key) => key === 'now' ? now : Reflect.get(target, key),
                apply: (target) => new target(now()).toString(),
                construct: (target, args, newTarget) => Reflect.construct(target, args.length ? args : [now()], newTarget),
            });
        })();
        """);
    internal static BrowserApp Servers(int count = 1)
    {
        var app = new BrowserApp(count);
        foreach (var server in app.Servers)
        {
            server.PublicAddress = "192.0.2.5";
            server.CreatedAt = _now.AddDays(-10);
            server.LastSeenAt = _now.AddDays(-5);
            server.Presence = true;
        }
        foreach (var connection in app.Connections)
        {
            connection.LatestConnectionStatus!.LastChecked = _now.AddHours(-2);
        }
        app.Get(LOCATION, _ => BrowserApp.Result(new { countryCode = "NL", city = "Amsterdam", timeZone = "Europe/Amsterdam" }));
        app.Get(CAP_URL, ctx => BrowserApp.Result(Caps(ctx.Request.Query["cachedOnly"] == "true")));
        app.Get("/api/PlexLibrary/access-timeline", _ => BrowserApp.Result(new { events = Array.Empty<object>(), currentState = Array.Empty<object>() }));
        return app;
    }
    private static object Caps(bool cached) => new { video = true, audio = false, allowSync = false, ownerHasPlexPass = true, activeVideoTranscodes = cached ? (int?)null : 0, resolutions = "1080p,720p", updatedAt = "2026-12-24T10:00:00Z" };
    internal static async Task Show(IPage page, int tab = 1, int id = 1)
    {
        await page.GetByTestId($"server-dialog-{id - 1}").Filter(new() { Visible = true }).First.ClickAsync();
        await Expect(page.GetByTestId(DIALOG)).ToBeVisibleAsync();
        if (tab != 1) await Tab(page, tab);
    }
    internal static async Task Close(IPage page)
    {
        await page.GetByTestId("server-dialog-close-btn").ClickAsync();
        await Expect(page.GetByTestId(DIALOG)).ToHaveCountAsync(0);
    }
    private static async Task Tab(IPage page, int id)
    {
        await page.GetByTestId($"server-dialog-tab-{id}").ClickAsync();
        await Expect(page.GetByTestId($"server-dialog-tab-content-{id}")).ToBeVisibleAsync();
    }
    private static Task Expand(IPage page, string id) => page.GetByTestId(id).Locator("[aria-expanded=false]").First.ClickAsync();
    private static ILocator Header(IPage page, string title) => page.GetByTestId(DIALOG).Locator("th").Filter(new() { HasText = title }).First;
    private static ILocator Value(IPage page, string title) => Header(page, title).Locator("xpath=following-sibling::td[1]");

    [Test]
    public async Task ShouldPersistAliasAndPreventDisclosureWhenMasked()
    {
        var app = Servers();
        var preference = PlexServerSettingItemModule.Create("", "server-1");
        app.Settings.ServerSettings.Data.Add(preference);
        var writes = 0;
        app.Put("/api/PlexServer/1/set-server-alias", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<SetServerAliasRequest>())!;
            request.ServerAlias.ShouldBe("Family archive");
            preference.PlexServerName = request.ServerAlias;
            writes++;
            return null;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.AddInitScriptAsync(Copy);
            await page.GotoAsync("/empty");
            await Show(page);
            var title = page.GetByTestId(DIALOG).Locator(".editable-text-item");
            await title.ClickAsync();
            var editor = page.Locator(".q-popup-edit input");
            await Expect(editor).ToHaveValueAsync("Server 1");
            await editor.FillAsync("Family archive");
            await editor.PressAsync("Enter");
            await Expect(title).ToContainTextAsync("Family archive");
            await page.ReloadAsync();
            await Show(page);
            await Expect(title).ToContainTextAsync("Family archive");
            app.Settings.DebugSettings.MaskServerNames = true;
            await page.ReloadAsync();
            await Show(page);
            await Expect(title).ToContainTextAsync("**MASKED**");
            await Expect(title).Not.ToContainTextAsync("Family archive");
            await Header(page, "Machine Identifier").ClickAsync();
            await Expand(page, NETWORK);
            await Expect(page.GetByTestId(NETWORK)).ToContainTextAsync("••••");
            foreach (var text in new[] { "server-1", "192.0.2.5", "Amsterdam" }) await Expect(page.GetByTestId(DIALOG)).Not.ToContainTextAsync(text);
            (await page.EvaluateAsync<string[]>("window.copies")).ShouldBeEmpty();
            await Expect(editor).ToHaveCountAsync(0);
            writes.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldPreserveLibraryIdentityAcrossMaskChanges()
    {
        var app = Servers();
        await app.RunAsync(Browser, async page =>
        {
            foreach (var masked in new[] { true, false })
            {
                app.Settings.DebugSettings.MaskLibraryNames = masked;
                await page.GotoAsync("/empty");
                await Show(page, 4);
                await Expect(page.Locator(".server-library-row:has([data-cy=library-toggle-1]) .help-row-label .q-text")).ToHaveTextAsync(masked ? "**MASKED**" : "Library 1");
            }
        });
    }
    [Test]
    public async Task ShouldUseCachedCapabilitiesOrRegisteredOwnerWhenOffline()
    {
        var app = Servers();
        var cached = true;
        app.Settings.DebugSettings.MaskAccountNames = true;
        app.Settings.DebugSettings.AliasAccountNames = true;
        app.Servers[0].OwnerId = 504;
        app.Accounts[0].PlexId = 504;
        app.Connections[0].LatestConnectionStatus!.IsSuccessful = false;
        app.Get(CAP_URL, ctx =>
        {
            ctx.Request.Query["cachedOnly"].ToString().ShouldBe("true");
            return BrowserApp.Result(cached ? Caps(true) : BrowserApp.Error(404, "Not cached"));
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await Show(page);
            await Expand(page, CAPABILITIES);
            await Expect(Value(page, "Owner")).ToContainTextAsync("Plex Pass");
            await Expect(page.GetByTestId(SYNC)).ToHaveTextAsync("No");
            await Expect(Value(page, "Reaparr download connection")).ToHaveTextAsync("—");
            await Expect(page.GetByTestId("server-capabilities-updated")).ToContainTextAsync("2026");
            var size = await page.GetByTestId(SYNC).EvaluateAsync<string>("el => getComputedStyle(el).fontSize");
            await Close(page);
            cached = false;
            app.Accounts[0].SubscriptionStatus = PlexSubscriptionStatus.PlexPass;
            await page.ReloadAsync();
            await Show(page);
            await Expand(page, CAPABILITIES);
            var warning = page.GetByTestId(CAPABILITIES).Locator(".q-alert--warning").GetByText("This server is offline. Reaparr has no saved capabilities or permissions to show.");
            await Expect(warning).ToBeVisibleAsync();
            await Expect(warning).ToHaveCSSAsync("font-size", size);
            await Expect(Value(page, "Owner")).ToContainTextAsync("Plex Pass");
            await Expect(Value(page, "Personal pass required")).ToHaveTextAsync("No");
            await Expand(page, ACCOUNTS);
            var alias = await page.GetByTestId(ACCOUNTS).Locator("th > span").InnerTextAsync();
            alias.ShouldNotBeOneOf("", "**MASKED**", "Test account");
            await Expect(Value(page, "Owner")).ToContainTextAsync(alias);
            await Expect(page.GetByTestId("remote-coverage")).ToHaveTextAsync("Remote video playback is covered by the server");
        });
    }

    [Test]
    public async Task ShouldNavigateServerDetailsAndCopyIdentity()
    {
        var app = Servers(3);
        await app.RunAsync(Browser, async page =>
        {
            await page.AddInitScriptAsync(Copy);
            await page.GotoAsync("/empty");
            await Show(page);
            var location = page.GetByTestId("server-location");
            await Expect(location).ToContainTextAsync("Netherlands");
            await location.HoverAsync();
            var tip = page.Locator(".q-tooltip");
            foreach (var text in new[] { "Amsterdam,", "Netherlands", "Europe/Amsterdam (UTC+" }) await Expect(tip).ToContainTextAsync(text);
            await Expect(tip).ToHaveCSSAsync("opacity", "1");
            await Expect(tip).ToBeInViewportAsync(new() { Ratio = 1 });
            await page.Mouse.MoveAsync(0, 0);
            await Expect(page.GetByTestId(INFO)).ToContainTextAsync("server-1");
            await Expect(page.GetByTestId(INFO).Locator(".q-text").First).ToHaveCSSAsync("text-align", "right");
            await Header(page, "Machine Identifier").ClickAsync();
            await Expect(page.Locator(".q-notification").First).ToContainTextAsync("Machine identifier copied to clipboard");
            (await page.EvaluateAsync<string[]>("window.copies")).ShouldBe(new[] { "server-1" });
            await page.GetByText("Availability", new() { Exact = true }).ClickAsync();
            var table = page.GetByText("Downloads paused by user").Locator("xpath=ancestor::table[1]");
            await Expect(table).Not.ToContainTextAsync("HTTP status");
            foreach (var date in await table.Locator(".q-text").AllAsync()) await Expect(date).ToHaveCSSAsync("text-align", "right");
            await Expand(page, NETWORK);
            await Expect(page.GetByTestId(NETWORK)).ToContainTextAsync("192.0.2.5");
            await Expect(page.GetByTestId(NETWORK)).ToContainTextAsync("Amsterdam");
            await Expand(page, CAPABILITIES);
            await Expect(page.GetByTestId(NETWORK).Locator("[aria-expanded=false]").First).ToBeAttachedAsync();
            await Expect(page.GetByTestId(SYNC)).ToHaveTextAsync("No");
            await Expect(page.GetByTestId(CAPABILITIES)).ToContainTextAsync("1080p,720p");
            for (var tab = 1; tab <= 6; tab++) await Tab(page, tab);
            await Expect(page.GetByTestId(EXPORT)).ToBeVisibleAsync();
            await Tab(page, 1);
            await Expect(page.GetByTestId(EXPORT)).ToHaveCountAsync(0);
            await Tab(page, 6);
            await Expect(page.GetByTestId(EXPORT)).ToBeVisibleAsync();
            await Close(page);
            await Show(page, 6, 3);
            await Expect(page.GetByTestId(EXPORT)).ToBeVisibleAsync();
            await Close(page);
        });
    }

    [Test]
    public async Task ShouldReflectPreferredLocalRouteWithoutReopening()
    {
        var app = Servers();
        const string url = "http://192.0.2.10:32401";
        var local = BrowserApp.Connection(1, 9001);
        local.Local = true;
        local.ChosenConnection = false;
        local.Url = url;
        local.Port = 32401;
        local.LatestConnectionStatus!.LastChecked = _now.AddHours(-2);
        app.Connections.Add(local);
        app.Get("/api/PlexServer/1/preferred-connection/9001", _ => { app.Servers[0].PreferredConnectionId = 9001; return BrowserApp.Result(null); });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await Show(page);
            await Expect(page.GetByTestId("server-route")).ToContainTextAsync("Direct");
            await Tab(page, 2);
            await page.RunAndWaitForResponseAsync(() => page.Locator(".server-connection-row").Filter(new() { HasText = url }).GetByRole(AriaRole.Radio).ClickAsync(), app.Url("/api/PlexServer/1"));
            await Tab(page, 1);
            var route = page.GetByTestId("server-route");
            await Expect(route).ToContainTextAsync("Local");
            await Expect(route).Not.ToContainTextAsync("Preferred:");
            await route.HoverAsync();
            await Expect(page.Locator(".q-tooltip")).ToContainTextAsync("Preferred: " + url);
            await Expand(page, NETWORK);
            await Expect(Value(page, "Port")).ToHaveTextAsync("32401");
        });
    }

    [Test]
    public async Task ShouldToggleSeparateServerTimestampsAndDistinguishSyncFromDirectAccess()
    {
        var app = Servers();
        await app.RunAsync(Browser, async page =>
        {
            await FixCurrentTime(page);
            await page.GotoAsync("/empty");
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Show(page);
            await Expand(page, NETWORK);
            await Expect(Value(page, "Server local time")).ToContainTextAsync("11:00:00");
            var created = page.GetByTestId(INFO).Locator("button");
            await created.Locator("xpath=ancestor::tr[1]/th").ClickAsync();
            await Expect(created).ToHaveTextAsync("10 days ago");
            await page.GetByText("Availability", new() { Exact = true }).ClickAsync();
            await Header(page, "Last seen by Plex").ClickAsync();
            await Expect(Value(page, "Last seen by Plex")).ToHaveTextAsync("5 days ago");
            await Value(page, "Last checked").ClickAsync(new() { Position = new() { X = 2, Y = 10 } });
            await Expect(Value(page, "Last checked")).ToHaveTextAsync("2 hours ago");
            await Expect(created).ToHaveTextAsync("10 days ago");
            await created.ClickAsync();
            await Expect(created).ToContainTextAsync("2026");
            await Expand(page, CAPABILITIES);
            await Expect(Value(page, "Reaparr download connection")).ToHaveTextAsync("Direct");
            await Expect(Value(page, "Sync allowed in Plex apps")).ToHaveTextAsync("No");
            await page.GetByTestId("server-capabilities-updated").Locator("xpath=preceding-sibling::th").ClickAsync();
            await Expect(page.GetByTestId("server-capabilities-updated")).ToHaveTextAsync("5 days ago");
            await page.GetByText("Advanced network information").ClickAsync();
            await Expect(Header(page, "DNS rebinding protection")).ToHaveCSSAsync("border-bottom-style", "solid");
        });
    }

    [Test]
    public async Task ShouldResolveServerTimeZonesWithFractionalOffsetsAndUtcFallback()
    {
        var app = Servers();
        object? location = null;
        app.Get(LOCATION, _ => BrowserApp.Result(location));
        await app.RunAsync(Browser, async page =>
        {
            await FixCurrentTime(page);
            await page.GotoAsync("/empty");
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            foreach (var (countryCode, city, timeZone, expected) in new[] { (null, null, null, "UTC (UTC+00:00)"), ("US", "Portland", "America/Los_Angeles", "America/Los_Angeles (UTC-08:00)"), ("IN", "Mumbai", "Asia/Kolkata", "Asia/Kolkata (UTC+05:30)") })
            {
                location = new { countryCode, city, timeZone };
                await Show(page);
                await Expand(page, NETWORK);
                await Expect(Value(page, "Time zone")).ToHaveTextAsync(expected);
                await Close(page);
            }
        });
    }

    [Test]
    public async Task ShouldShowRemotePassRequirementsForUnregisteredOwner()
    {
        var app = Servers();
        app.Servers[0].OwnerId = 504;
        app.Accounts[0].PlexId = 501;
        app.Accounts[0].SubscriptionStatus = PlexSubscriptionStatus.None;
        bool? ownerHasPlexPass = null;
        app.Get(CAP_URL, _ => BrowserApp.Result(new { ownerHasPlexPass }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            foreach (var (pass, required, coverage) in new[] { ((bool?)true, "No", "is covered by the server"), (false, "Yes", "requires a pass"), (null, "Unknown", "coverage is unknown") })
            {
                ownerHasPlexPass = pass;
                await Show(page);
                await Expand(page, ACCOUNTS);
                await Expect(Value(page, "Personal pass required")).ToHaveTextAsync(required);
                if (pass == true) await Expect(Value(page, "Owner")).ToContainTextAsync("Plex Pass");
                else await Expect(Value(page, "Owner")).Not.ToContainTextAsync("Plex Pass");
                await Expect(Header(page, "No Pass").GetByTestId("remote-coverage")).ToHaveTextAsync("Remote video playback " + coverage);
                await Close(page);
            }
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldShowOnlyLinkedAccountsAndTheirCurrentGrantDates(bool masked)
    {
        var app = Servers();
        app.Settings.DebugSettings.MaskAccountNames = masked;
        app.Servers[0].OwnerId = masked ? 504 : 501;
        var template = app.Accounts.Single();
        app.Accounts.Clear();
        foreach (var (id, name, pass) in new[] { (1, "Linked account", PlexSubscriptionStatus.RemoteWatchPass), (2, "Disabled account", PlexSubscriptionStatus.PlexPass), (3, "Other account", PlexSubscriptionStatus.None) })
        {
            app.Accounts.Add(template with
            {
                Id = id, PlexId = 500 + id, DisplayName = name, SubscriptionStatus = pass, IsEnabled = id != 2,
                PlexServerAccess = id == 3 ? [] : [.. template.PlexServerAccess], PlexLibraryAccess = [.. template.PlexLibraryAccess],
            });
        }
        app.Get(CAP_URL, _ => BrowserApp.Result(masked ? new { video = true } : new { allowSync = true, ownerHasPlexPass = true }));
        static object Grant(int id, int library, int day, string state = "Granted", int account = 1, int server = 1) => new
            { id, plexLibraryId = library, plexAccountId = account, plexServerId = server, state, createdAt = $"2026-12-{day}T10:00:00Z" };
        app.Get("/api/PlexLibrary/access-timeline", _ => BrowserApp.Result(new { currentState = Array.Empty<object>(), events = new[]
        {
            Grant(5, 1, 26, "Revoked"), Grant(4, 2, 25), Grant(3, 1, 24), Grant(2, 1, 20, "Revoked"), Grant(1, 1, 15), Grant(6, 3, 12, server: 2), Grant(7, 4, 19, account: 2),
        } }));
        await app.RunAsync(Browser, async page =>
        {
            await FixCurrentTime(page);
            await page.GotoAsync("/empty");
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Show(page);
            await Expect(page.GetByTestId(INFO)).Not.ToContainTextAsync("Server Plex Pass");
            await Expect(page.GetByTestId("server-dialog-tab-content-1")).Not.ToContainTextAsync("Ownership");
            await Expand(page, ACCOUNTS);
            var table = page.GetByTestId(ACCOUNTS);
            await Expect(table.Locator("th > span")).ToHaveCountAsync(2);
            await Expect(Header(page, "Remote Watch Pass")).ToContainTextAsync(masked ? "**MASKED**" : "Linked account");
            await Expect(Header(page, "Plex Pass")).ToContainTextAsync(masked ? "**MASKED**" : "Disabled account");
            await Expect(Value(page, "Owner")).Not.ToContainTextAsync("Plex Pass");
            await Expect(Value(page, "Personal pass required")).ToHaveTextAsync(masked ? "Unknown" : "Yes");
            await Expect(page.GetByTestId("remote-coverage")).ToHaveTextAsync(Enumerable.Repeat("Remote video playback is covered by this account", 2).ToArray());
            var dates = table.Locator("td button");
            await Expect(dates).ToHaveCountAsync(2);
            foreach (var date in await dates.AllAsync())
            {
                await Expect(date).ToContainTextAsync("2026");
                await date.Locator("xpath=ancestor::tr[1]/th").ClickAsync();
            }
            await table.GetByText("5 days ago").ClickAsync();
            await Expect(table).ToContainTextAsync("2026");
            await Expect(table).ToContainTextAsync("10 days ago");
            await Expand(page, CAPABILITIES);
            await Expect(page.GetByTestId(SYNC)).ToHaveTextAsync(masked ? "Unknown" : "Yes");
        });
    }
}
