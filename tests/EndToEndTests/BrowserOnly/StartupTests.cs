using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class StartupTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string AUTH = "/api/Authentication/status";
    private static Task French(IPage page, BrowserApp app) => page.Context.AddCookiesAsync([new Microsoft.Playwright.Cookie { Url = app.Url("/"), Name = "i18n_redirected", Value = "fr-FR" }]);
    private sealed record Commands(string Refresh);
    private sealed record General(Commands Commands);
    private sealed record Locale([property: JsonPropertyName("loading-messages")] Dictionary<string, string> LoadingMessages, General General);

    private Locale Messages(string locale) => JsonSerializer.Deserialize<Locale>(File.ReadAllText(Path.Combine(Browser.ClientRoot, "../../src/lang", locale + ".json")), JsonSerializerOptions.Web)!;

    [Test]
    [Arguments("/")]
    [Arguments("/downloads")]
    public async Task ShouldResizeWithoutObserverLoops(string path)
    {
        var app = new BrowserApp();
        app.Libraries[0].Count = 30;
        for (var i = 1; i <= 30; i++)
        {
            var movie = BrowserApp.Item(i, "Movie", $"Movie {i:D2}");
            movie.SortIndex = i;
            app.Media.Add(movie);
        }
        var queue = DownloadQueueTests.Queue((Guid.NewGuid(), "First", "Queued", 0, 0, 100), (Guid.NewGuid(), "Second", "Downloading", 50, 50, 100));
        app.Get("/api/Download", _ => BrowserApp.Result(queue));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(path == "/" ? 1280 : 390, 844);
            await page.AddInitScriptAsync("window.resizeErrors = []; addEventListener('error', e => { if (e.message.startsWith('ResizeObserver loop')) window.resizeErrors.push(e.message) });");
            await page.GotoAsync(path);
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            if (path == "/downloads") await Expect(page.GetByTestId("download-mobile-list").First).ToBeVisibleAsync();
            foreach (var width in new[] { 390, 1024, 1280, 390 })
            {
                await page.SetViewportSizeAsync(width, 844);
                await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
                (await page.Locator("header.app-bar").EvaluateAsync<double>("el => el.getBoundingClientRect().height")).ShouldBeInRange(44, 80);
            }
            (await page.EvaluateAsync<string[]>("window.resizeErrors")).ShouldBeEmpty();
        });
    }

    [Test]
    public async Task ShouldKeepOriginalLocalizedSplashUntilAuthenticationFinishes()
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get(AUTH, async ctx => { await release.Task.WaitAsync(ctx.RequestAborted); return BrowserApp.Error(401, "Unauthorized"); });
        var lines = Messages("fr-FR").LoadingMessages;
        var keys = lines.Keys.Where(key => key.StartsWith("line-", StringComparison.Ordinal)).ToArray();
        var choice = (Array.IndexOf(keys, "line-12") + 0.5) / keys.Length;
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await French(page, app);
            await page.AddInitScriptAsync($$"""
                Math.random = () => {{choice.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
                window.removals = 0;
                document.addEventListener('DOMContentLoaded', () => {
                    const loader = document.querySelector('#__nuxt-loader');
                    const remove = loader.remove.bind(loader);
                    loader.remove = () => { window.removals++; remove(); };
                }, { once:true });
                """);
            try
            {
                var response = await page.APIRequest.GetAsync(app.Url("/login"));
                var source = await page.EvaluateAsync<string[]>("""
                    html => {
                        const doc = new DOMParser().parseFromString(html, 'text/html');
                        const messages = doc.querySelectorAll('[data-cy="page-load-message"]');
                        return [String(messages.length), messages[0].textContent.trim(), doc.querySelector('#__nuxt-loader').textContent];
                    }
                    """, await response.TextAsync());
                source[0].ShouldBe("1");
                source[1].ShouldBe(Messages("en-US").LoadingMessages["line-1"]);
                source[2].ShouldContain(lines["line-12"]);
                await page.GotoAsync("/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Expect(page.GetByTestId("page-load-refresh")).ToBeHiddenAsync();
                var message = page.GetByTestId("page-load-message");
                await Expect(message).ToBeVisibleAsync();
                await Expect(message).ToHaveTextAsync(lines["line-12"]);
                await Expect(message).ToHaveAttributeAsync("lang", "fr-FR");
                (await message.EvaluateAsync<bool>("""
                    el => {
                        const rect = el.getBoundingClientRect(), style = getComputedStyle(el);
                        return window.removals === 0 && rect.top > el.previousElementSibling.getBoundingClientRect().bottom &&
                            rect.left > 0 && rect.right < 320 && style.borderTopColor === 'rgb(255, 0, 0)' && style.boxShadow.includes('rgb(255, 0, 0)') &&
                            Math.abs(el.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom) - parseFloat(style.lineHeight)) <= 1;
                    }
                    """)).ShouldBeTrue();
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId("login-submit-button")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("page-load-message")).ToHaveCountAsync(0);
            (await page.EvaluateAsync<int>("window.removals")).ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldRetryStaleModuleOnceThenOfferLocalizedRefresh()
    {
        var app = new BrowserApp();
        app.Accounts.Clear();
        var french = Messages("fr-FR");
        await app.RunAsync(Browser, async page =>
        {
            var url = app.Url("/settings/advanced");
            var html = await (await page.APIRequest.GetAsync(url)).TextAsync();
            var entry = await page.EvaluateAsync<string>("html => new DOMParser().parseFromString(html, 'text/html').head.querySelector('script[type=module][src]').getAttribute('src')", html);
            const string obsolete = "/_nuxt/obsolete.js";
            var stale = html.Replace(entry, obsolete, StringComparison.Ordinal);
            var failures = 0;
            await page.RouteAsync(app.Url(obsolete), route => route.FulfillAsync(new() { ContentType = "text/html", Body = html }));
            async Task ServeStale(IRoute route)
            {
                failures++;
                await route.FulfillAsync(new() { ContentType = "text/html", Headers = new Dictionary<string, string> { ["cache-control"] = "no-store" }, Body = stale });
            }
            await page.RouteAsync(url, ServeStale, new() { Times = 1 });
            await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit });
            var schedule = page.GetByTestId("schedule-enable");
            await Expect(schedule).ToBeVisibleAsync(new() { Timeout = 15000 });
            await Expect(page).ToHaveURLAsync(url);
            await Expect(page.GetByTestId("page-load-message")).ToHaveCountAsync(0);
            failures.ShouldBe(1);
            await French(page, app);
            await page.RouteAsync(url, ServeStale, new() { Times = 2 });
            await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit });
            await Expect(page.GetByTestId("page-load-message")).ToHaveTextAsync(french.LoadingMessages["failed"]);
            failures.ShouldBe(3);
            var refresh = page.GetByTestId("page-load-refresh");
            await Expect(refresh).ToHaveTextAsync(french.General.Commands.Refresh);
            await refresh.ClickAsync();
            await Expect(schedule).ToBeVisibleAsync(new() { Timeout = 10000 });
            await Expect(refresh).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(schedule).ToBeVisibleAsync(new() { Timeout = 10000 });
        });
    }

    [Test]
    public async Task ShouldAvoidPopupsDuringStartupFailuresAndRecoverOnReload()
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        var attempts = 0;
        app.Get(AUTH, ctx =>
        {
            ctx.Response.Headers["x-reaparr-version"] = "v0.31.0";
            ctx.Response.Headers["x-reaparr-platform"] = "Linux";
            return BrowserApp.Result(++attempts == 1 ? BrowserApp.Error(500, "Startup failed <script>alert(\"unsafe\")</script>") : BrowserApp.Error(401, "Unauthorized"));
        });
        await app.RunAsync(Browser, async page =>
        {
            (await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/login?report-test=do-not-share"), app.Url(AUTH))).Status.ShouldBe(500);
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("login-submit-button")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldSurviveElevenStartupFailuresAndRecoverOnReload()
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        var failures = new Dictionary<string, int>
        {
            ["PlexAccount"] = 400, ["BackgroundJobs"] = 403, ["Download"] = 404, ["FolderPath"] = 409,
            ["PlexLibrary"] = 422, ["PlexLibrary/sync-status"] = 429, ["Debug/logs"] = 500, ["Notification"] = 502,
            ["PlexServerConnection"] = 503, ["PlexServer"] = 504, ["Integration"] = 500,
        };
        await app.RunAsync(Browser, async page =>
        {
            var requests = new ConcurrentDictionary<string, int>();
            foreach (var (path, status) in failures)
                await page.RouteAsync(app.Url("/api/" + path) + "*", async route =>
                {
                    if (new Uri(route.Request.Url).AbsolutePath != "/api/" + path) { await route.FallbackAsync(); return; }
                    await route.FulfillAsync(new() { Status = status, Json = new { isSuccess = false, statusCode = status, errors = new[] { new { message = "Startup failure: " + path, metadata = new { }, reasons = Array.Empty<object>() } }, successes = Array.Empty<string>() } });
                });
            page.Response += (_, response) =>
            {
                if (response.Request.Method == "GET" && response.Status >= 400) requests[new Uri(response.Url).AbsolutePath] = response.Status;
            };
            var responses = failures.Keys.Select(path => page.WaitForResponseAsync(r => new Uri(r.Url).AbsolutePath == "/api/" + path)).ToArray();
            await page.GotoAsync("/setup");
            await Task.WhenAll(responses);
            foreach (var (path, code) in failures) requests["/api/" + path].ShouldBe(code);
            await Expect(page).ToHaveURLAsync(app.Url("/setup"));
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await page.UnrouteAllAsync();
            (await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url("/api/Integration"))).Status.ShouldBe(200);
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
        });
    }
}
