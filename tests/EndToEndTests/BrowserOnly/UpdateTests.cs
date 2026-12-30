using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class UpdateTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string CHECK = "/api/Update/Check";
    private const string DOWNLOAD = "/api/Update/DownloadUpdate";
    private const string APPLY = "/api/Update/execute";
    private const string CHANGELOG = "https://www.reaparr.rocks/changelog?ref=update";
    internal static object Release(string version, string notes) => new { currentVersion = "1.0.0", newestVersion = version, isUpdateAvailable = version != "1.0.0",
        releaseNotes = notes.Length == 0 ? [] : new[] { new { version, releaseDate = "2026-10-18T00:00:00Z", notes, isDevRelease = false } } };
    private static ILocator Button(IPage page) => page.GetByTestId("update-button").Filter(new() { Visible = true });
    private static ILocator Dialog(IPage page) => page.GetByTestId("updatedialog-cy");
    private static ILocator DownloadButton(IPage page) => Dialog(page).GetByRole(AriaRole.Button, new() { Name = "Download" });

    [Test]
    public async Task ShouldCheckOncePerRefreshAndShowPublishedRelease()
    {
        var app = new BrowserApp(0) { Platform = "desktop" };
        app.Accounts.Clear();
        var checks = 0;
        app.Get(CHECK, _ => BrowserApp.Result(++checks == 1 ? Release("1.0.0", "") : Release("1.0.1", "Published changes")));
        await app.RunAsync(Browser, async page =>
        {
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/settings/ui"), app.Url(CHECK));
            var button = Button(page);
            await Expect(button).ToHaveAttributeAsync("aria-label", "Reaparr updates");
            await Expect(page.GetByTestId("update-version")).ToHaveCountAsync(0);
            await button.ClickAsync();
            await Expect(page.GetByTestId("update-status")).ToHaveTextAsync("You're up to date");
            await Expect(DownloadButton(page)).ToBeDisabledAsync();
            await Dialog(page).GetByTestId("dialog-close-button").ClickAsync();
            checks.ShouldBe(1);
            await page.RunAndWaitForResponseAsync(() => app.SendAsync("notifications", "RefreshNotification", "UpdateAvailable"), app.Url(CHECK));
            await Expect(page.GetByTestId("update-version")).ToContainTextAsync("1.0.1");
            var reduced = await page.EvaluateAsync<bool>("matchMedia('(prefers-reduced-motion: reduce)').matches");
            await Expect(button).ToHaveCSSAsync("animation-name", reduced ? "none" : "update-button-pulse");
            await Expect(button.Locator(".q-badge")).ToHaveCountAsync(0);
            await button.ClickAsync();
            await Expect(Dialog(page).Locator(".update-dialog__tab-version")).ToHaveTextAsync("1.0.1");
            await Expect(Dialog(page).Locator(".update-dialog__notes:visible")).ToContainTextAsync("Published changes");
            await Expect(page.GetByTestId("update-changelog")).ToHaveAttributeAsync("href", CHANGELOG);
            await Expect(DownloadButton(page)).ToBeVisibleAsync();
            checks.ShouldBe(2);
        });
    }

    [Test]
    public async Task ShouldShowTargetWithoutNotes()
    {
        var app = new BrowserApp(0) { Platform = "desktop" };
        app.Accounts.Clear();
        app.Get(CHECK, _ => BrowserApp.Result(Release("1.0.2", "")));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/ui");
            var version = page.GetByTestId("update-version");
            await Expect(version).ToContainTextAsync("1.0.2");
            await version.ClickAsync();
            var title = Dialog(page).Locator(".update-dialog__title-versions");
            await Expect(title).ToContainTextAsync("1.0.2");
            await Expect(title).Not.ToContainTextAsync("?");
            await Expect(Dialog(page).Locator(".update-dialog__tab-version, .update-dialog__notes")).ToHaveCountAsync(0);
            await Expect(DownloadButton(page)).ToBeEnabledAsync();
        });
    }

    [Test]
    public async Task ShouldOnlyApplyAfterSuccessfulDownloadRetry()
    {
        var app = new BrowserApp(0) { Platform = "desktop" };
        app.Accounts.Clear();
        var downloads = 0;
        var applies = 0;
        app.Get(CHECK, _ => BrowserApp.Result(Release("1.0.1", "Download retry")));
        app.Post(DOWNLOAD, _ => BrowserApp.Result(++downloads == 1 ? BrowserApp.Error(500, "Update package download failed") : null));
        app.Post(APPLY, _ => { applies++; return BrowserApp.Result(null); });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/ui");
            await Button(page).ClickAsync();
            await Expect(Dialog(page)).ToContainTextAsync("1.0.1");
            var download = DownloadButton(page);
            (await page.RunAndWaitForResponseAsync(() => download.ClickAsync(), app.Url(DOWNLOAD))).Status.ShouldBe(500);
            await Expect(download).ToBeEnabledAsync();
            applies.ShouldBe(0);
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            var apply = await page.RunAndWaitForResponseAsync(async () =>
                (await page.RunAndWaitForResponseAsync(() => download.ClickAsync(), app.Url(DOWNLOAD))).Status.ShouldBe(200), app.Url(APPLY));
            apply.Status.ShouldBe(200);
            await Expect(download).ToBeEnabledAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            downloads.ShouldBe(2);
            applies.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldKeepKnownDevReleaseThroughFailedCheckAndClearMobileBadgeAfterRecovery()
    {
        const string current = "0.41.0-dev.9";
        const string newest = "0.41.0-dev.11";
        const string link = "https://github.com/Reaparr/Reaparr/releases/tag/";
        var app = new BrowserApp(0) { Version = current };
        app.Accounts.Clear();
        var checks = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get(CHECK, async ctx =>
        {
            switch (Interlocked.Increment(ref checks))
            {
                case 1: return BrowserApp.Error(429, "Rate limited");
                case 2:
                    await release.Task.WaitAsync(ctx.RequestAborted);
                    return new { currentVersion = current, newestVersion = newest, isUpdateAvailable = true, releaseNotes = new[]
                    {
                        new { version = "v" + newest, releaseDate = "2026-12-05T22:14:08Z", notes = "Dev release notes", isDevRelease = true, releaseUrl = link + "v" + newest },
                        new { version = "v0.41.0-dev.10", releaseDate = "2026-12-04T14:58:49Z", notes = "Earlier changes", isDevRelease = true, releaseUrl = link + "v0.41.0-dev.10" },
                    } };
                case 3: return BrowserApp.Error(500, "Check failed");
                default: return new { currentVersion = current, newestVersion = current, isUpdateAvailable = false, releaseNotes = Array.Empty<object>() };
            }
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/settings/ui"), app.Url(CHECK));
            await Button(page).ClickAsync();
            var status = page.GetByTestId("update-status");
            var error = page.GetByTestId("update-error");
            var retry = page.GetByTestId("check-for-updates");
            await Expect(status).ToHaveTextAsync("Unable to check for updates");
            await Expect(error).ToContainTextAsync("too many requests");
            await Expect(Dialog(page)).Not.ToContainTextAsync("Latest: ?");
            try
            {
                await Expect(retry).ToContainTextAsync("Retry");
                await retry.ClickAsync();
                await Expect(status).ToHaveTextAsync("Checking for updates…");
                await Expect(retry).ToBeDisabledAsync();
            }
            finally { release.TrySetResult(); }
            await Expect(Dialog(page)).ToContainTextAsync(newest);
            await Expect(Dialog(page)).ToContainTextAsync(current);
            await Expect(error).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("update-changelog")).ToHaveAttributeAsync("href", CHANGELOG);
            await Expect(DownloadButton(page)).ToHaveCountAsync(0);
            var tabs = Dialog(page).Locator(".update-dialog__tab-version");
            await Expect(tabs).ToHaveCountAsync(2);
            await tabs.Last.ClickAsync();
            await Expect(Dialog(page).Locator(".update-dialog__notes")).ToHaveCountAsync(1);
            await Expect(Dialog(page).Locator(".update-dialog__notes:visible")).ToContainTextAsync("Earlier changes");
            await Expect(page.GetByTestId("selected-release")).ToHaveAttributeAsync("href", link + "v0.41.0-dev.10");
            await tabs.First.ClickAsync();
            await Expect(Dialog(page).Locator(".update-dialog__notes")).ToHaveCountAsync(1);
            await Expect(Dialog(page).Locator(".update-dialog__notes:visible")).ToContainTextAsync("Dev release notes");
            await Dialog(page).GetByTestId("dialog-close-button").ClickAsync();
            await Expect(page.GetByTestId("update-version")).ToContainTextAsync(newest);
            await page.SetViewportSizeAsync(390, 844);
            await Expect(page.GetByTestId("mobile-update-badge")).ToBeVisibleAsync();
            await page.GetByTestId("more-actions").ClickAsync();
            await Expect(page.GetByTestId("update-menu-item")).ToContainTextAsync(newest);
            await page.GetByTestId("update-menu-item").ClickAsync();
            await Expect(retry).ToContainTextAsync("Check for updates");
            await retry.ClickAsync();
            await Expect(error).ToContainTextAsync("last known update");
            await Expect(Dialog(page)).ToContainTextAsync(newest);
            await Expect(Dialog(page)).ToContainTextAsync("Dev release notes");
            await retry.ClickAsync();
            await Expect(status).ToHaveTextAsync("You're up to date");
            await Expect(error).ToHaveCountAsync(0);
            await Dialog(page).GetByTestId("dialog-close-button").ClickAsync();
            await Expect(page.GetByTestId("mobile-update-badge")).ToHaveCountAsync(0);
            checks.ShouldBe(4);
        });
    }
}
