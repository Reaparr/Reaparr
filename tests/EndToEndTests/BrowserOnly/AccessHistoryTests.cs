using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AccessHistoryTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string ROUTE = "/library/access-history";
    private const string TIMELINE = "/api/PlexLibrary/access-timeline";
    private readonly DateTime _now = DateTime.UtcNow;
    private readonly List<object> _events = [];
    private int _reads;

    private BrowserApp History(int servers = 0, bool masked = false)
    {
        var app = new BrowserApp(servers);
        app.Accounts.Clear();
        app.Settings.DebugSettings.MaskServerNames = masked;
        app.Settings.DebugSettings.MaskLibraryNames = masked;
        app.Get(TIMELINE, ctx =>
        {
            ctx.Request.Query.Count.ShouldBe(0);
            Interlocked.Increment(ref _reads);
            return BrowserApp.Result(new { currentState = Array.Empty<object>(), events = _events });
        });
        return app;
    }

    private void Interval(int account, int server, int library, DateTime start, DateTime? end = null)
    {
        void Add(string state, DateTime createdAt) => _events.Add(new
        {
            id = _events.Count + 1, refreshRunId = $"history-{_events.Count}", state, createdAt,
            plexAccountId = account, plexAccountName = $"Account {account}",
            plexServerId = server, plexServerName = server == 700 ? "Retired server" : $"Server {server}",
            plexLibraryId = library, plexLibraryName = library switch { 701 => "Archived movies", 702 => "Archived shows", _ => $"Library {library}" },
        });
        Add("Granted", start);
        if (end.HasValue) Add("Revoked", end.Value);
    }

    private static ILocator Chart(IPage page) => page.GetByTestId("library-access-timeline-gantt");
    private static ILocator Row(IPage page, string id) => Chart(page).Locator($"[data-row-id='{id}']");
    private static async Task Rows(IPage page, params string[] ids)
    {
        await Expect(Chart(page).Locator("[data-row-id]")).ToHaveCountAsync(ids.Length);
        foreach (var id in ids) await Expect(Row(page, id)).ToHaveCountAsync(1);
    }

    private static async Task<ILocator> Bar(IPage page, string id)
    {
        var label = await Row(page, id).GetAttributeAsync("id");
        label.ShouldNotBeNull().ShouldContain("child_");
        return Chart(page).Locator($"[id='{label.Replace("child_", "taskbar_")}']");
    }

    private static async Task Select(IPage page, string field, string option)
    {
        await page.GetByTestId($"library-access-timeline-{field}-filter").ClickAsync();
        await page.GetByRole(AriaRole.Option).Filter(new() { HasText = option }).ClickAsync();
    }

    private static async Task Zoom(IPage page, string preset)
    {
        await page.GetByTestId("library-access-timeline-zoom-filter").GetByRole(AriaRole.Button, new() { Name = preset, Exact = true }).ClickAsync();
        await Expect(Chart(page)).ToHaveAttributeAsync("data-zoom-preset", preset);
    }

    [Test]
    public async Task ShouldAdvanceOnlyOpenGrantsAtTheHourBoundary()
    {
        var app = History(1);
        Interval(101, 1, 1, _now.AddMinutes(-59));
        Interval(202, 1, 1, _now.AddHours(-3), _now.AddHours(-1));
        await app.RunAsync(Browser, async page =>
        {
            await page.Clock.InstallAsync(new() { TimeDate = _now });
            await page.GotoAsync(ROUTE);
            await Expect(Chart(page)).ToContainTextAsync("0h active");
            await Expect(Chart(page)).ToContainTextAsync("2h");
            await page.Clock.FastForwardAsync(60000);
            await Expect(Chart(page)).ToContainTextAsync("1h active");
            await Expect(Chart(page)).ToContainTextAsync("2h");
            await Expect(Row(page, "account-202-server-1-library-1")).ToHaveCountAsync(1);
            _reads.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldKeepTwoRetainedAccountsPairedWithTheirOwnIntervals()
    {
        var app = History(1);
        var intervals = new[] { (101, _now.AddDays(-5), _now.AddDays(-3)), (202, _now.AddDays(-4), _now.AddDays(-2)) };
        foreach (var (account, start, end) in intervals) Interval(account, 1, 1, start, end);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(ROUTE);
            await Rows(page, "account-101-server-1-library-1", "account-202-server-1-library-1");
            foreach (var (account, start, end) in intervals)
            {
                var id = $"account-{account}-server-1-library-1";
                var bar = await Bar(page, id);
                await bar.DispatchEventAsync("mouseover");
                var tip = page.Locator(".JSGanttToolTip:visible").Filter(new() { HasText = $"Account: Account {account}" });
                foreach (var text in new[] { $"Account: Account {account}", "Server: Server 1", "Library: Library 1", $"Granted: {start:yyyy-MM-dd HH:mm}", $"Revoked: {end:yyyy-MM-dd HH:mm}" })
                    await Expect(tip).ToContainTextAsync(text);
                await bar.DispatchEventAsync("mouseout");
                await Row(page, id).ClickAsync();
                await Expect(bar).ToHaveClassAsync("gtaskblue");
                await Expect(Chart(page).Locator(".gtaskblue")).ToHaveCountAsync(1);
            }
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSelectHistoricalInventoryAndBoundZoomColumns(bool masked)
    {
        var app = History(masked: masked);
        var start = _now.AddDays(-800);
        Interval(10, 700, 701, start);
        Interval(10, 700, 702, start);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(ROUTE);
            await page.GetByTestId("library-access-timeline-server-filter").ClickAsync();
            var options = page.GetByRole(AriaRole.Option);
            await Expect(options).ToHaveCountAsync(1);
            await Expect(options).ToContainTextAsync(masked ? "**MASKED**" : "Retired server");
            await options.ClickAsync();
            await page.GetByTestId("library-access-timeline-library-filter").ClickAsync();
            await Expect(options).ToHaveCountAsync(2);
            await Expect(options.First).ToContainTextAsync(masked ? "**MASKED**" : "Archived movies");
            await options.First.ClickAsync();
            const string id = "account-10-server-700-library-701";
            await Rows(page, id);
            var columns = page.Locator(".gchartlbl .gminorheading");
            foreach (var (preset, maximum) in new[] { ("30d", 8), ("90d", 6) })
            {
                await Zoom(page, preset);
                await Expect(columns.Nth(1)).ToBeAttachedAsync();
                await Expect(columns.Nth(maximum)).Not.ToBeAttachedAsync();
                var bar = await Bar(page, id);
                await bar.DispatchEventAsync("mouseover");
                await Expect(page.Locator(".JSGanttToolTip:visible").Last).ToContainTextAsync($"Granted: {start:yyyy-MM-dd HH:mm}");
                await bar.DispatchEventAsync("mouseout");
            }
            await Zoom(page, "All");
            await Expect(columns.Nth(20)).ToBeAttachedAsync();
            if (masked)
            {
                await Expect(page.Locator("body")).Not.ToContainTextAsync("Archived movies");
                await Expect(page.Locator("body")).Not.ToContainTextAsync("Retired server");
            }
            _reads.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldOfferRetiredLibrariesOnlyInsideTheSelectedWindow()
    {
        var app = History();
        Interval(10, 700, 701, _now.AddDays(-20), _now.AddDays(-10));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(ROUTE);
            await Select(page, "server", "Retired server");
            var library = page.GetByTestId("library-access-timeline-library-filter");
            var combobox = library.GetByRole(AriaRole.Combobox);
            await library.ClickAsync();
            await Expect(combobox).ToBeFocusedAsync();
            await Expect(combobox).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(page.GetByRole(AriaRole.Option).Filter(new() { HasText = "Archived movies" })).ToHaveCountAsync(0);
            await page.Keyboard.PressAsync("Escape");
            await Zoom(page, "30d");
            await Select(page, "library", "Archived movies");
            await Expect(library).ToContainTextAsync("Archived movies");
            await Rows(page, "account-10-server-700-library-701");
        });
    }

    [Test]
    public async Task ShouldApplyLocalFiltersUntilReload()
    {
        var app = History(2);
        app.AddLibrary(1);
        app.AddLibrary(1);
        Interval(101, 1, 1, _now.AddDays(-5), _now.AddDays(-3));
        Interval(102, 1, 3, _now.AddDays(-20), _now.AddDays(-10));
        Interval(103, 2, 2, _now.AddDays(-4), _now.AddDays(-2));
        Interval(101, 1, 4, _now.AddDays(-40));
        const string recent = "account-101-server-1-library-1", older = "account-102-server-1-library-3",
            other = "account-103-server-2-library-2", active = "account-101-server-1-library-4";
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(ROUTE);
            await Rows(page, recent, other, active);
            await Select(page, "server", "Server 1");
            await Rows(page, recent, active);
            await Select(page, "library", "Library 4");
            await Rows(page, active);
            await Select(page, "library", "Library 1");
            await Rows(page, recent);
            await Zoom(page, "All");
            await Rows(page, recent);
            await Select(page, "library", "Library 3");
            await Rows(page, older);
            await page.GetByTestId("library-access-timeline-zoom-filter").GetByText("7d", new() { Exact = true }).ClickAsync();
            await Rows(page);
            await Select(page, "server", "Server 2");
            await Rows(page, other);
            await Expect(Chart(page)).ToHaveAttributeAsync("data-zoom-preset", "7d");
            _reads.ShouldBe(1);
            await page.ReloadAsync();
            await Rows(page, recent, other, active);
            _reads.ShouldBe(2);
        });
    }
}
