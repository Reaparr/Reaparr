using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class SettingsLogsTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldRenderLogsInConfiguredTimezoneAndCopySelectedEventsInDisplayedOrder()
    {
        var app = new BrowserApp(0);
        app.Settings.DateTimeSettings.TimeZone = "Asia/Tokyo";
        app.Settings.DateTimeSettings.TimeFormat = "HH:mm:ss";
        app.Settings.DateTimeSettings.ShortDateFormat = "yyyy-MM-dd";
        app.Get("/api/Debug/logs", _ => BrowserApp.Result(new[]
        {
            new { sequence = 10, timestamp = "2026-10-18T22:13:00Z", level = "Error", message = "First error" },
            new { sequence = 11, timestamp = "2026-10-18T12:00:00Z", level = "Error", message = "Retry outcome" },
        }));
        await app.RunAsync(Browser, async page =>
        {
            await page.AddInitScriptAsync(ServerDialogTests.Copy);
            await page.GotoAsync("/settings/logs");
            var viewer = page.GetByTestId("live-log-viewer");
            await Expect(viewer).ToBeVisibleAsync();
            await Expect(viewer.Locator(".live-log-viewer__row").Filter(new() { HasText = "First error" }).Locator(".live-log-viewer__timestamp")).ToHaveTextAsync("07:13:00 - 2026-10-19");
            await viewer.Locator(".live-log-viewer__entry-checkbox[aria-label$=' 10']").ClickAsync();
            await viewer.Locator("input[type='text']").First.FillAsync("Retry");
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveCountAsync(1);
            await viewer.Locator(".live-log-viewer__entry-checkbox[aria-label$=' 11']").ClickAsync();
            await viewer.Locator("button").Filter(new() { Has = page.Locator(".mdi-sort-ascending") }).ClickAsync();
            await viewer.GetByRole(AriaRole.Button).Filter(new() { HasText = "Copy selected (2)" }).ClickAsync();
            var copied = await page.EvaluateAsync<string[]>("window.copies");
            copied.ShouldHaveSingleItem();
            copied[0].ShouldContain("Retry outcome");
            copied[0].ShouldContain("First error");
            copied[0].IndexOf("Retry outcome", StringComparison.Ordinal).ShouldBeLessThan(copied[0].IndexOf("First error", StringComparison.Ordinal));
            await viewer.Locator("button").Filter(new() { Has = page.Locator(".mdi-delete-sweep") }).ClickAsync();
            await Expect(viewer.GetByRole(AriaRole.Button).Filter(new() { HasText = "Copy selected" })).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldLoadHistoryOnceAndRenderOnlyTheVisibleWindowOnNarrowScreens()
    {
        var app = new BrowserApp(0);
        var requests = 0;
        var snapshot = Enumerable.Range(1, 1000).Select(sequence => new
        {
            sequence,
            timestamp = "2026-10-18T12:00:00Z",
            level = "Information",
            message = $"Log entry #{sequence}",
        }).ToArray();
        app.Get("/api/Debug/logs", _ =>
        {
            Interlocked.Increment(ref requests);
            return BrowserApp.Result(snapshot);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync("/settings/logs");
            var viewer = page.GetByTestId("live-log-viewer");
            await Expect(viewer.GetByText("Log entry #1000", new() { Exact = true })).ToBeInViewportAsync();
            (await viewer.Locator(".live-log-viewer__row").CountAsync()).ShouldBeLessThan(100);
            await viewer.Locator("input[type='text']").First.FillAsync("#345");
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveTextAsync(["Log entry #345"]);
            requests.ShouldBe(1);
        });
    }
    [Test]
    public async Task ShouldMergeOverlappingSnapshotsWithoutDroppingDistinctSameTextEvents()
    {
        var app = new BrowserApp(0);
        var cached = new { sequence = 100, timestamp = "2026-10-18T12:00:00Z", level = "Information", message = "Library sync started" };
        var firstLive = new { sequence = 101, timestamp = "2026-10-18T12:00:00Z", level = "Information", message = "Library sync finished" };
        var secondLive = new { sequence = 102, timestamp = "2026-10-18T12:00:00Z", level = "Information", message = "Library sync finished" };
        object[] snapshot = [cached];
        app.Get("/api/Debug/logs", _ => BrowserApp.Result(snapshot));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/logs");
            var viewer = page.GetByTestId("live-log-viewer");
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveCountAsync(1);
            await app.SendAsync("logs", "LogEvent", firstLive);
            await app.SendAsync("logs", "LogEvent", secondLive);
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveCountAsync(3);
            await page.EvaluateAsync("() => window.scrollTo(0, 0)");
            snapshot = [cached, firstLive];
            var refresh = viewer.Locator("button").Filter(new() { Has = page.Locator(".mdi-refresh") });
            await page.RunAndWaitForResponseAsync(() => refresh.ClickAsync(), response => response.Url.Contains("/api/Debug/logs") && response.Status == 200);
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveCountAsync(3);
            await page.RunAndWaitForResponseAsync(() => refresh.ClickAsync(), response => response.Url.Contains("/api/Debug/logs") && response.Status == 200);
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveCountAsync(3);
            snapshot = [cached, firstLive, secondLive];
            await page.ReloadAsync();
            await Expect(viewer.Locator(".live-log-viewer__message")).ToHaveCountAsync(3);
            var messages = await viewer.Locator(".live-log-viewer__message").AllTextContentsAsync();
            messages.ShouldBe(["Library sync started", "Library sync finished", "Library sync finished"]);
        });
    }
}
