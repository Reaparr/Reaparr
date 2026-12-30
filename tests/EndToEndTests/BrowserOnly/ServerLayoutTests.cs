using Microsoft.Playwright;
using static Reaparr.EndToEndTests.ServerDialogTests;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ServerLayoutTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldScrollDetailedArtworkWithoutMovingTabsAndFitSummary()
    {
        var app = Servers(3);
        for (var i = 2; i <= 30; i++) app.AddLibrary(3).Title = $"Statistics library {i:D2}";
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await Show(page, 6, 3);
            var detail = page.GetByTestId("server-stats-detailed-tab");
            var content = page.GetByTestId("server-stats-content");
            foreach (var height in new[] { 800, 500 })
            {
                await page.SetViewportSizeAsync(1280, height);
                await detail.ClickAsync();
                await Expect(page.GetByTestId("server-stats-library-grid").Locator("[data-library-id]")).ToHaveCountAsync(30);
                await page.WaitForFunctionAsync("""
                    () => {
                        const el = document.querySelector('[data-cy=server-stats-content]');
                        const width = el.querySelector('[data-cy=server-stats-artwork]').getBoundingClientRect().width;
                        return Math.abs(width - Math.min(el.clientWidth, 1200)) <= 2 && el.scrollHeight > el.clientHeight;
                    }
                    """);
                await detail.ScrollIntoViewIfNeededAsync();
                var top = (await detail.BoundingBoxAsync())!.Y;
                await content.EvaluateAsync("el => el.scrollTop = el.scrollHeight");
                (await content.EvaluateAsync<bool>("""
                    el => {
                        const bounds = el.getBoundingClientRect();
                        const row = el.querySelector('[data-library-id]:last-child').getBoundingClientRect();
                        return row.top >= bounds.top - 1 && row.bottom <= bounds.bottom + 1;
                    }
                    """)).ShouldBeTrue();
                (await detail.BoundingBoxAsync())!.Y.ShouldBe(top);
                await page.GetByTestId("server-stats-summary-tab").ClickAsync();
                await page.WaitForFunctionAsync("""
                    () => {
                        const el = document.querySelector('[data-cy=server-stats-content]');
                        const art = el.querySelector('[data-cy=server-stats-artwork]').getBoundingClientRect();
                        return art.width > 0 && art.width <= el.clientWidth + 1 && art.height <= el.clientHeight + 1;
                    }
                    """);
            }
        });
    }

    [Test]
    [Arguments(320, 568)]
    [Arguments(568, 320)]
    [Arguments(768, 1024)]
    [Arguments(1280, 800)]
    public async Task ShouldKeepAllSettingsTabsReachable(int width, int height)
    {
        var app = Servers(3);
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(width, height);
            await page.GotoAsync("/empty");
            if (width <= 1023)
            {
                var toggle = page.GetByTestId("navigation-drawer-toggle").Filter(new() { Visible = true }).First;
                await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
                await toggle.ClickAsync();
                await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
            }
            await Show(page, 1, 3);
            var tabs = page.Locator(".server-dialog-tabs");
            await Expect(tabs.GetByRole(AriaRole.Tab)).ToHaveCountAsync(6);
            await page.WaitForFunctionAsync("""
                () => {
                    const bar = document.querySelector('.server-dialog-tabs');
                    const [a,b] = Array.from(bar.querySelectorAll('[role=tab]'), t => t.getBoundingClientRect());
                    const bounds = bar.getBoundingClientRect();
                    const dialog = document.querySelector('[data-cy=server-dialog-cy]').getBoundingClientRect();
                    return dialog.left >= 0 && dialog.right <= innerWidth && bounds.left >= dialog.left && bounds.right <= dialog.right &&
                        (innerWidth <= 599 ? Math.abs(b.top-a.top) <= 1 && b.left >= a.right-1 && bounds.height <= 48 :
                            Math.abs(b.left-a.left) <= 1 && b.top >= a.bottom-1);
                }
                """);
            var network = page.GetByTestId("server-data-network");
            await network.Locator("[aria-expanded=false]").First.ClickAsync();
            var city = network.GetByText("Amsterdam", new() { Exact = true });
            await Expect(city).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => { const table = document.querySelector('[data-cy=server-data-network] table'); return table.parentElement.clientHeight >= table.clientHeight; }");
            await city.EvaluateAsync("el => el.scrollIntoView({block: 'center'})");
            await Expect(city).ToBeInViewportAsync();
            for (var tab = 1; tab <= 6; tab++)
            {
                var link = page.GetByTestId($"server-dialog-tab-{tab}");
                (await link.GetAttributeAsync("aria-label")).ShouldNotBeNullOrEmpty();
                await link.ClickAsync();
                await Expect(link).ToHaveAttributeAsync("aria-selected", "true");
                await Expect(page.GetByTestId($"server-dialog-tab-content-{tab}")).ToBeVisibleAsync();
                await page.WaitForFunctionAsync("""
                    () => {
                        const el = document.querySelector('.tab-content');
                        const rect = el.getBoundingClientRect();
                        return rect.height > 0 && rect.left >= 0 && rect.right <= innerWidth && el.scrollWidth <= el.clientWidth + 1;
                    }
                    """);
            }
            if (width <= 599)
            {
                await page.GetByTestId("server-dialog-tab-2").ClickAsync();
                var radio = (await page.Locator(".server-connection-row__radio").First.BoundingBoxAsync())!;
                Math.Min(radio.Width, radio.Height).ShouldBeGreaterThanOrEqualTo(44f);
            }
            if (width <= 1023)
            {
                await page.GetByTestId("server-dialog-tab-5").ClickAsync();
                var commands = page.Locator(".server-command-button:visible");
                await commands.First.ScrollIntoViewIfNeededAsync();
                foreach (var button in await commands.AllAsync()) (await button.BoundingBoxAsync())!.Height.ShouldBeGreaterThanOrEqualTo(43.9f);
            }
            await Close(page);
        });
    }
}
