using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class TelemetryTests
{
    private const string IDENTITY = "c8b4b3fa-a606-477a-9079-79833ea61558";
    private const string TOKEN = "phc_playwright";
    private const string EXCEPTION_SECRET = "isolated-native-exception-secret";

    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static object Bootstrap() => new
    {
        isSuccess = true, statusCode = 200, errors = Array.Empty<object>(), successes = Array.Empty<object>(),
        value = new
        {
            apiHost = "https://posthog.isolated.test", projectToken = TOKEN, distinctId = IDENTITY,
            releaseVersion = "0.41.0-dev.1", buildDate = "2026-11-29T12:34:56Z", releaseChannel = "dev",
            runtimeEnvironment = "Production", runtimeMode = "docker", runtimeIdentifier = "browser", platform = "browser",
        },
    };

    private static void ConfigureTelemetry(BrowserApp app) => app.Get("/api/Telemetry/bootstrap", _ => Task.FromResult<object?>(Results.Json(Bootstrap())));

    private async Task StartAsync(Func<IPage, BrowserApp, TelemetryReceiver, Task> journey, Action<BrowserApp>? configure = null,
        Action<TelemetryReceiver>? assertCaptures = null)
    {
        var app = new BrowserApp(servers: 0);
        app.Settings.GeneralSettings.ShareUsageAndErrorReports = true;
        ConfigureTelemetry(app);
        configure?.Invoke(app);
        var receiver = new TelemetryReceiver();
        app.Get("/telemetry-finished", _ => BrowserApp.Result(Results.Content("<!doctype html>", "text/html")));
        // Unload beacons can outlive the page and its Playwright routes.
        app.Post("/e/{**capture}", async ctx =>
        {
            try
            {
                using var body = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(body, ctx.RequestAborted);
                receiver.Receive(body.ToArray(), ctx.Request.Path.Value!, TOKEN);
            }
            catch (Exception ex) { receiver.Fail(ex); throw; }
            return Results.Json(new { status = 1 });
        });
        var direct = new ConcurrentQueue<string>();
        await app.RunAsync(Browser, async page =>
        {
            await page.AddInitScriptAsync("""
                Object.defineProperty(navigator, 'webdriver', { value: false });
                Object.defineProperty(navigator, 'userAgent', { value: navigator.userAgent.replace('HeadlessChrome/', 'Chrome/') });
                const userAgentData = navigator.userAgentData;
                if (userAgentData) {
                    const brands = userAgentData.brands.filter(({ brand }) => brand !== 'HeadlessChrome');
                    Object.defineProperty(userAgentData, 'brands', { value: brands });
                    Object.defineProperty(navigator, 'userAgentData', { value: userAgentData });
                }

                // Playwright can miss requests dispatched as the document unloads.
                const countUpload = url => {
                    const target = new URL(url, location.href);
                    if (target.origin === location.origin && target.pathname.startsWith('/e/'))
                        sessionStorage.telemetryUploads = Number(sessionStorage.telemetryUploads ?? 0) + 1;
                };
                const sendBeacon = navigator.sendBeacon.bind(navigator);
                navigator.sendBeacon = (url, data) => {
                    const accepted = sendBeacon(url, data);
                    if (accepted) countUpload(url);
                    return accepted;
                };
                const fetch = window.fetch.bind(window);
                window.fetch = (input, init) => {
                    const response = fetch(input, init);
                    if ((init?.method ?? input.method)?.toUpperCase() === 'POST')
                        countUpload(input instanceof Request ? input.url : input);
                    return response;
                };
                """);
            await page.Context.RouteAsync(url =>
            {
                var host = new Uri(url).Host;
                return host is "posthog.isolated.test" or "posthog.com" || host.EndsWith(".posthog.com", StringComparison.Ordinal);
            }, async route =>
            {
                direct.Enqueue(route.Request.Url);
                await route.AbortAsync();
            });
            await page.RouteAsync("**/e/{static,array}/**", async route =>
            {
                var url = new Uri(route.Request.Url);
                var path = url.AbsolutePath;
                try
                {
                    url.Port.ShouldBe(new Uri(app.Url("/")).Port);
                    if (path.StartsWith("/e/static/", StringComparison.Ordinal))
                    {
                        var filename = Path.GetFileName(path);
                        filename.ShouldBeOneOf("lazy-recorder.js", "tracing-headers.js", "exception-autocapture.js", "dead-clicks-autocapture.js", "web-vitals.js", "web-vitals-with-attribution.js", "web-vitals-soft-navs.js", "web-vitals-with-attribution-soft-navs.js");
                        await route.FulfillAsync(new() { ContentType = "application/javascript", Path = Path.Combine(Browser.ClientRoot, "../../node_modules/posthog-js/dist", filename) });
                    }
                    else if (path.EndsWith("/config.js", StringComparison.Ordinal)) await route.FulfillAsync(new() { Status = 404 });
                    else if (path.StartsWith("/e/array/", StringComparison.Ordinal) && path.Contains("/config"))
                        await route.FulfillAsync(new() { Json = new { hasFeatureFlags = false, autocapture_opt_out = false, heatmaps = true, captureDeadClicks = true, capturePerformance = new { web_vitals = true, network_timing = true }, sessionRecording = new { minimumDurationMilliseconds = 0 } } });
                    else throw new InvalidOperationException($"Unexpected telemetry request: {path}");
                }
                catch (Exception ex)
                {
                    receiver.Fail(ex);
                    await route.AbortAsync();
                }
            });
            await journey(page, app, receiver);
            var leaves = receiver.Events("$pageleave").Count();
            await page.GotoAsync(new Uri(new Uri(page.Url), "/telemetry-finished").AbsoluteUri);
            var sent = await page.EvaluateAsync<int>("() => Number(sessionStorage.telemetryUploads)");
            await receiver.WaitForAsync(() => receiver.Events("$pageleave").Count() > leaves
                && receiver.ValidatedRequests == sent);
            receiver.Check();
            direct.ShouldBeEmpty();
            assertCaptures?.Invoke(receiver);
        });
    }

    [Test]
    public async Task ShouldNotExposeTelemetryDiagnosticsPageOrMakeAnalyticsRequests()
    {
        var direct = new ConcurrentQueue<string>();
        var app = new BrowserApp(servers: 0);
        await app.RunAsync(Browser, async page =>
        {
            await page.RouteAsync("**/*", async route =>
            {
                var url = new Uri(route.Request.Url);
                if (url.Host.Contains("posthog", StringComparison.Ordinal) || url.AbsolutePath.StartsWith("/e/", StringComparison.Ordinal))
                {
                    direct.Enqueue(route.Request.Url);
                    await route.AbortAsync();
                }
                else await route.ContinueAsync();
            });
            await page.GotoAsync("/debug-pages/telemetry");
            await Expect(page.Locator("body")).ToContainTextAsync("Page not found: /debug-pages/telemetry");
            await Expect(page.GetByTestId("telemetry-diagnostic-page")).ToHaveCountAsync(0);
            direct.ShouldBeEmpty();
        });
    }

    [Test]
    public async Task ShouldEmbedQuasarStylesheetInNativeReplaySnapshots()
    {
        await StartAsync(async (page, _, captures) =>
        {
            await page.GotoAsync("/");
            await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
            await page.GetByTestId("account-selector-btn").ClickAsync();
            await page.WaitForFunctionAsync("() => document.styleSheets.length > 0 && [...document.styleSheets].some(s => { try { return [...s.cssRules].some(r => r.cssText.includes('.q-layout')); } catch { return false; } })");
            await captures.WaitForAsync(() => captures.Replay.SelectMany(e => e.Nodes).Any(n => n.Attributes?.CssText?.Contains(".q-layout") == true));
        });
    }

    [Test]
    public async Task ShouldRetainNetworkMetadataWithoutHeadersOrBodiesAndSanitizePageContext()
    {
        static IEnumerable<(string? Name, JsonElement Raw)> Requests(TelemetryReceiver captures) => captures.Replay.SelectMany(e => e.Requests);
        await StartAsync(async (page, app, captures) =>
        {
            var url = new UriBuilder(app.Url("/?utm_source=private-campaign&search=private-query"));
            if (url.Host == "127.0.0.1") url.Host = "reaparr.localhost";
            await page.GotoAsync(url.Uri.AbsoluteUri);
            await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
            await page.GetByTestId("account-selector-btn").ClickAsync();
            await captures.WaitForAsync(() => captures.Replay.Any());
            await page.EvaluateAsync("""
                () => { const r = new XMLHttpRequest(); r.open('POST','/api/plex/debug-network?sort=safe-plex-query-marker&search=private-search-marker&token=network-credential-sentinel');
                    r.setRequestHeader('content-type','application/json');
                    r.setRequestHeader('authorization','Bearer network-credential-sentinel');r.setRequestHeader('x-debug-request','safe-plex-header-marker');
                    r.send(JSON.stringify({search:'safe-plex-body-marker',manualAuthenticationToken:'network-credential-sentinel'})); }
                """);
            await captures.WaitForAsync(() => Requests(captures).Any(r => r.Name?.Contains("/api/plex/debug-network") == true));
        }, app => app.Post("/api/plex/debug-network", ctx =>
        {
            ctx.Response.Headers["x-debug-response"] = "safe-plex-header-marker";
            return BrowserApp.Result(new { result = "safe-plex-response-marker", customAuthenticationToken = "network-credential-sentinel" });
        }), assertCaptures: captures =>
        {
            var serialized = string.Join("\n", Requests(captures).Select(r => r.Raw.GetRawText()));
            var probe = Requests(captures).First(r => r.Name?.Contains("/api/plex/debug-network") == true);
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(probe.Name!).Query);
            query["sort"].ToString().ShouldBe("safe-plex-query-marker");
            query["search"].ToString().ShouldBe("[redacted]");
            query["token"].ToString().ShouldBe("[redacted]");
            serialized.ShouldNotContain("private-search-marker");
            serialized.ShouldNotContain("safe-plex-body-marker");
            serialized.ShouldNotContain("safe-plex-response-marker");
            serialized.ShouldNotContain("safe-plex-header-marker");
            serialized.ShouldNotContain("network-credential-sentinel");
            var properties = captures.Events("$pageview").First();
            properties.CurrentUrl.ShouldBe("/");
            properties.GeoipDisable.ShouldBe(false);
            foreach (var capture in captures.Captures.Where(c => c.Event != "$snapshot"))
            {
                capture.Properties.ShouldExclude("private-campaign");
                capture.Properties.ShouldExclude("private-query");
                foreach (var key in new[] { "$host", "$referrer", "$referring_domain", "$raw_user_agent", "title" })
                    capture.Properties.Extra.ContainsKey(key).ShouldBeFalse();
            }
            foreach (var key in new[] { "release", "environment", "$internal_or_test_user" }) properties.Extra.ContainsKey(key).ShouldBeFalse();
            properties.ReleaseChannel.ShouldBe("dev");
            properties.RuntimeEnvironment.ShouldBe("Production");
            properties.Platform.ShouldBe("browser");
            properties.AppVersion.ShouldBe("0.41.0-dev.1");
            properties.BuildDate.ShouldBe("2026-11-29T12:34:56Z");
        });
    }

    [Test]
    public async Task ShouldCaptureDeadClickAfterNativeObservationWindow()
    {
        await StartAsync(async (page, _, captures) =>
        {
            await page.GotoAsync("/");
            await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
            await page.EvaluateAsync("() => { const b=document.createElement('button'); b.dataset.cy='native-dead-click-probe'; b.textContent='Dead click probe'; b.style.cssText='position:fixed;top:80px;left:20px;z-index:10000'; document.body.append(b); }");
            await captures.WaitForAsync(() => captures.Events("$pageview").Any());
            await page.GetByTestId("native-dead-click-probe").ClickAsync();
            await captures.WaitForAsync(() => captures.Events("$dead_click").Any() && captures.Replay.Any(e => e.Type == 2));
            var dead = captures.Events("$dead_click").First();
            dead.DistinctId.ShouldBe(IDENTITY);
            dead.SessionId.ShouldNotBeNullOrWhiteSpace();
        });
    }

    [Test]
    public async Task ShouldPreserveNativeIdentityAndSessionAcrossAuthenticatedReload()
    {
        await StartAsync(async (page, _, captures) =>
        {
            await page.GotoAsync("/");
            await page.GetByTestId("account-selector-btn").ClickAsync();
            await captures.WaitForAsync(() => captures.Events("$pageview").Any());
            var session = captures.Events("$pageview").Single().SessionId;
            session.ShouldNotBeNullOrWhiteSpace();
            bool RecordedLoadedPage(int start) => captures.Replay.Skip(start).SkipWhile(e => e.Type != 2)
                .SelectMany(e => e.Nodes).Any(node => node.Attributes?.TestId == "page-load-completed");
            await captures.WaitForAsync(() => RecordedLoadedPage(0));
            var beforeReload = captures.Replay.Count();
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.Commit });
            await captures.WaitForAsync(() => captures.Events("$pageview").Count() >= 2 && captures.Events("$pageleave").Any()
                && RecordedLoadedPage(beforeReload));
            await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
            var pageviews = captures.Events("$pageview").ToArray();
            pageviews.Length.ShouldBe(2);
            foreach (var view in pageviews)
            {
                view.DistinctId.ShouldBe(IDENTITY);
                view.SessionId.ShouldBe(session);
            }
            captures.Events("$pageleave").ShouldNotBeEmpty();
        });
    }

    [Test]
    public async Task ShouldPreserveIdentityAndMaskReplayInputAfterLogout()
    {
        var authenticated = true;
        await StartAsync(async (page, _, captures) =>
        {
            await page.GotoAsync("/");
            await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
            await page.GetByTestId("account-selector-btn").ClickAsync();
            await captures.WaitForAsync(() => captures.Events("$pageview").Any());
            var session = captures.Events("$pageview").Single().SessionId;
            session.ShouldNotBeNullOrWhiteSpace();
            await page.GetByText("Logout", new() { Exact = true }).ClickAsync();
            await Expect(page.GetByTestId("login-username-input")).ToBeVisibleAsync();
            await page.GetByTestId("login-username-input").FillAsync("post-logout-input-secret");
            await page.GetByTestId("login-username-input").BlurAsync();
            await captures.WaitForAsync(() => captures.Masked("login-username-input", "post-logout-input-secret") && captures.Events("$pageview").Last().CurrentUrl == "/login");
            foreach (var snapshot in captures.Events("$snapshot")) snapshot.ShouldExclude("post-logout-input-secret");
            foreach (var view in captures.Events("$pageview"))
            {
                view.DistinctId.ShouldBe(IDENTITY);
                view.SessionId.ShouldBe(session);
            }
        }, app =>
        {
            app.Get("/api/Authentication/status", _ => BrowserApp.Result(authenticated ? new { isLoggedIn = true, userName = "admin", claims = new[] { "Admin" } } : BrowserApp.Error(401, "Unauthorized")));
            app.Post("/api/Authentication/logout", _ => { authenticated = false; return BrowserApp.Result(null); });
        });
    }

    [Test]
    public async Task ShouldCollectMaskedNativeSignalsFromPublicBootstrapBeforeLogin()
    {
        var authenticated = false;
        await StartAsync(async (page, _, captures) =>
        {
            await page.GotoAsync("/login");
            await Expect(page.GetByTestId("login-submit-button")).ToBeVisibleAsync();
            await captures.WaitForAsync(() => captures.Events("$pageview").Any());
            await page.GetByTestId("login-username-input").ClickAsync();
            await captures.WaitForAsync(() => captures.Replay.Any());
            var initial = captures.Events("$pageview").Single();
            initial.CurrentUrl.ShouldBe("/login");
            initial.DistinctId.ShouldBe(IDENTITY);
            var expected = new { name = "NativeTelemetryProbeError", message = EXCEPTION_SECRET };
            await page.EvaluateAsync("expected => { const error = new Error(expected.message); error.name = expected.name; window.dispatchEvent(new ErrorEvent('error', {error, message:expected.message, filename:location.href, lineno:1, colno:1})); }", expected);
            await page.GetByTestId("login-username-input").FillAsync("login-username-secret");
            await page.GetByTestId("login-password-input").FillAsync("login-password-secret");
            await page.GetByTestId("login-submit-button").ClickAsync();
            await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
            await page.EvaluateAsync("""
                () => {
                    const probe = document.createElement('div');
                    probe.dataset.cy = 'native-interaction-probe'; probe.dataset.probeSecret = 'native-attribute-secret';
                    probe.id = 'native-dynamic-id-secret'; probe.setAttribute('data-ph-capture-attribute-private-label','native-augment-secret');
                    probe.setAttribute('aria-label','native-label-secret'); probe.setAttribute('role','button'); probe.textContent = 'native-rendered-text-secret';
                    probe.style.cssText='position:fixed;top:80px;left:20px;z-index:10000;cursor:pointer';
                    const rage = document.createElement('button'); rage.dataset.cy = 'native-rage-probe'; rage.textContent = 'rage probe';
                    rage.style.cssText='position:fixed;top:120px;left:20px;z-index:10000';document.body.append(probe,rage);
                }
                """);
            int Clicks() => captures.Events("$autocapture").Count(p => p.EventType == "click");
            var before = Clicks();
            await page.GetByTestId("native-interaction-probe").ClickAsync();
            await captures.WaitForAsync(() => Clicks() > before);
            await page.GetByTestId("native-rage-probe").ClickAsync(new() { ClickCount = 3 });
            await captures.WaitForAsync(() => captures.Events("$rageclick").Any() && captures.Events("$$heatmap").Any() && captures.Events("$exception").Any() && captures.Events("$web_vitals").Any(p => p.FcpValue.HasValue));
            await captures.WaitForAsync(() => captures.Masked("login-username-input", "login-username-secret") && captures.Masked("login-password-input", "login-password-secret"));
            var interactions = captures.Events("$autocapture").ToArray();
            interactions.ShouldContain(p => p.ElementsChain.ValueKind != JsonValueKind.Undefined || (p.Elements != null && p.Elements.Length > 0));
            foreach (var interaction in interactions)
            {
                interaction.DistinctId.ShouldBe(IDENTITY);
                interaction.SessionId.ShouldNotBeNullOrWhiteSpace();
                foreach (var secret in new[] { "native-rendered-text-secret", "native-attribute-secret", "native-augment-secret", "native-dynamic-id-secret", "native-label-secret" }) interaction.ShouldExclude(secret);
            }
            foreach (var snapshot in captures.Events("$snapshot"))
            {
                snapshot.ShouldExclude("login-username-secret");
                snapshot.ShouldExclude("login-password-secret");
            }
            var exception = captures.Events("$exception").First(p => p.Exceptions.Any(e => e.Type == expected.name));
            exception.DistinctId.ShouldBe(IDENTITY);
            exception.SessionId.ShouldNotBeNullOrWhiteSpace();
            exception.ShouldExclude(EXCEPTION_SECRET);
            var routes = captures.Events("$$heatmap").SelectMany(p => p.HeatmapData.Keys).ToArray();
            routes.ShouldNotBeEmpty();
            foreach (var path in routes) path.ShouldBeOneOf("/", "/login");
            var vitals = captures.Events("$web_vitals").First(p => p.FcpValue.HasValue);
            vitals.FcpValue.ShouldNotBeNull().ShouldBeGreaterThan(0);
            var fcp = vitals.FcpEvent.ShouldNotBeNull();
            fcp.CurrentUrl.ValueKind.ShouldBe(JsonValueKind.Undefined);
            fcp.NavigationUrl.ValueKind.ShouldBe(JsonValueKind.Undefined);
        }, app =>
        {
            app.Get("/api/Authentication/status", _ => BrowserApp.Result(authenticated ? new { isLoggedIn = true, userName = "admin", claims = new[] { "Admin" } } : BrowserApp.Error(401, "Unauthorized")));
            app.Post("/api/Authentication/login", _ => { authenticated = true; return BrowserApp.Result(null); });
        });
    }
}
