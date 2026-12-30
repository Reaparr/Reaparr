using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class NotificationTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string PATH = "/api/Notification";
    private static ILocator Bell(IPage page) => page.GetByTestId("notifications-button").Filter(new() { Visible = true });
    private static object Notice(int id) => new { id, level = "Information", createdAt = "2026-10-19T00:00:00Z", message = $"Notification {id}", hidden = false };
    private static async Task Open(IPage page)
    {
        await page.GotoAsync("/settings/ui");
        await Expect(Bell(page)).ToHaveAttributeAsync("aria-label", "Notifications: 2");
        await Bell(page).FocusAsync();
        await Expect(Bell(page)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Space");
        await Expect(page.GetByTestId("notification-1")).ToBeVisibleAsync();
    }

    [Test]
    public async Task ShouldKeepBellAccessibleAboveMobileDrawerAndDismissViaBackdrop()
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        app.Get(PATH, _ => BrowserApp.Result(new[] { Notice(1), Notice(2) }));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(599, 800);
            await Open(page);
            const string backdrop = ".q-drawer-container:has(.notification-drawer) > .q-drawer__backdrop";
            var drawer = page.Locator(".notification-drawer");
            await page.WaitForFunctionAsync("""
                selector => {
                    const content = document.querySelector('.notification-drawer');
                    const rect = content.closest('aside').getBoundingClientRect();
                    const header = document.querySelector('.q-header').getBoundingClientRect();
                    return Math.abs(rect.top - header.bottom) <= 1 && Math.abs(rect.bottom - 800) <= 1 &&
                        Math.abs(content.getBoundingClientRect().top - rect.top) <= 1 && getComputedStyle(content).backdropFilter === 'none' &&
                        Math.abs(document.querySelector(selector).getBoundingClientRect().top - header.bottom) <= 1;
                }
                """, backdrop);
            await Bell(page).ClickAsync();
            await Expect(drawer).ToBeHiddenAsync();
            await Expect(page.Locator(backdrop)).ToBeHiddenAsync();
            await Bell(page).ClickAsync();
            await Expect(drawer).ToBeVisibleAsync();
            await page.Locator(backdrop).ClickAsync(new() { Position = new() { X = 10, Y = 20 } });
            await Expect(drawer).ToBeHiddenAsync();
            await Expect(page.Locator(backdrop)).ToBeHiddenAsync();
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldOnlyRemoveNotificationsAfterSuccessfulRetry(bool clear)
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        var notices = new List<object> { Notice(1), Notice(2) };
        app.Get(PATH, _ => BrowserApp.Result(notices));
        var calls = 0;
        if (clear) app.Delete(PATH + "/clear", _ =>
        {
            if (++calls == 1) return BrowserApp.Result(BrowserApp.Error(500, "Clear failed"));
            notices.Clear();
            return BrowserApp.Result(new { count = 2 });
        });
        else app.Patch(PATH, async ctx =>
        {
            var expected = new SetNotificationVisibilityEndpointRequest { Id = 1, Hidden = true };
            JsonElement.DeepEquals(await ctx.Request.ReadFromJsonAsync<JsonElement>(), JsonSerializer.SerializeToElement(expected, JsonSerializerOptions.Web)).ShouldBeTrue();
            if (++calls == 1) return BrowserApp.Error(500, "Hide failed");
            notices.RemoveAt(0);
            return null;
        });
        await app.RunAsync(Browser, async page =>
        {
            await Open(page);
            var action = page.GetByTestId(clear ? "clear-notifications" : "notification-1");
            var url = app.Url(clear ? PATH + "/clear" : PATH);
            (await page.RunAndWaitForResponseAsync(() => action.ClickAsync(), url)).Status.ShouldBe(500);
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("notification-1")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("notification-2")).ToBeVisibleAsync();
            await Expect(Bell(page)).ToHaveAttributeAsync("aria-label", "Notifications: 2");
            (await page.RunAndWaitForResponseAsync(() => action.ClickAsync(), url)).Status.ShouldBe(200);
            await Expect(Bell(page)).ToHaveAttributeAsync("aria-label", clear ? "Notifications" : "Notifications: 1");
            if (clear)
            {
                await Expect(page.Locator(".notification-drawer")).ToBeHiddenAsync();
                await Bell(page).ClickAsync();
                await Expect(page.Locator(".notification-drawer")).ToBeVisibleAsync();
                await Expect(page.GetByTestId("clear-notifications")).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("notification-2")).ToHaveCountAsync(0);
            }
            else await Expect(page.GetByTestId("notification-2")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("notification-1")).ToHaveCountAsync(0);
            calls.ShouldBe(2);
        });
    }

    [Test]
    public async Task ShouldRetainHistoryWhenReconnectFailsAndRecoverMissedNotifications()
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        var reads = 0;
        app.Get(PATH, _ => BrowserApp.Result(Interlocked.Increment(ref reads) switch
        {
            1 => new[] { Notice(1), Notice(2) },
            2 => BrowserApp.Error(500, "History unavailable"),
            _ => new[] { Notice(1), Notice(2), Notice(3) },
        }));
        await app.RunAsync(Browser, async page =>
        {
            await Open(page);
            foreach (var code in new[] { 500, 200 })
            {
                (await page.RunAndWaitForResponseAsync(() => app.DisconnectAsync("notifications"), app.Url(PATH))).Status.ShouldBe(code);
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("notification-1")).ToBeVisibleAsync();
                await Expect(page.GetByTestId("notification-2")).ToBeVisibleAsync();
                if (code == 500) await Expect(page.GetByTestId("notification-3")).ToHaveCountAsync(0);
                else await Expect(page.GetByTestId("notification-3")).ToContainTextAsync("Notification 3");
                reads.ShouldBe(code == 500 ? 2 : 3);
            }
            await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url(PATH));
            await Bell(page).ClickAsync();
            await Expect(page.GetByTestId("notification-3")).ToContainTextAsync("Notification 3");
        });
    }
}
