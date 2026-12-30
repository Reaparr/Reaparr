using System.Text.Json;
using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class AuthenticationJourneyTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string STATUS = "/api/Authentication/status";
    private const string LOGIN = "/api/Authentication/login";
    private const string LOGOUT = "/api/Authentication/logout";
    private static object Session(bool active) => active ? new { isLoggedIn = true, userName = "admin", claims = Array.Empty<string>() } : BrowserApp.Error(401, "Unauthorized");

    private static async Task Credentials(IPage page, string name = "admin")
    {
        await page.GetByTestId("login-username-input").FillAsync(name);
        await page.GetByTestId("login-password-input").FillAsync("password");
    }

    private static async Task SignOut(IPage page)
    {
        await page.GetByTestId("account-selector-btn").ClickAsync();
        await page.GetByText("Logout", new() { Exact = true }).ClickAsync();
    }

    [Test]
    public async Task ShouldCoverResizedLoginViewportDespiteStaleCanvasSize()
    {
        var app = new BrowserApp();
        app.Get(STATUS, _ => BrowserApp.Result(Session(false)));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(3840, 2160);
            await page.GotoAsync("/login");
            var submit = page.GetByTestId("login-submit-button");
            await Expect(submit).ToBeVisibleAsync();
            await page.EvaluateAsync("""
                () => {
                    const canvas = document.querySelector('body > .vanta-canvas') ?? document.createElement('canvas');
                    canvas.classList.add('vanta-canvas');
                    canvas.style.cssText = 'position:absolute;top:0;left:0;width:1024px;height:768px';
                    if (!canvas.isConnected) document.body.appendChild(canvas);
                }
                """);
            foreach (var (width, height) in new[] { (3840, 2160), (3440, 1440), (390, 844) })
            {
                await page.SetViewportSizeAsync(width, height);
                await page.WaitForFunctionAsync("""
                    ([w,h]) => {
                        const style = getComputedStyle(document.body);
                        const canvas = document.querySelector('body > .vanta-canvas');
                        const mobile = w === 390;
                        if (mobile ? canvas : !canvas) return false;
                        const rect = (mobile ? document.body : canvas).getBoundingClientRect();
                        return /^url\(["']?data:image\/png[;,]/.test(style.backgroundImage) && style.backgroundSize === 'cover'
                            && style.backgroundAttachment === 'fixed' && rect.left === 0 && rect.top === 0 && rect.width === w && rect.height === h;
                    }
                    """, new[] { width, height });
            }
            await Expect(submit).ToBeVisibleAsync();
        });
    }

    [Test]
    public async Task ShouldPreventDuplicateLoginUntilSettingsFinishLoading()
    {
        var app = new BrowserApp();
        var signedIn = false;
        var attempts = 0;
        var login = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settings = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get(STATUS, _ => BrowserApp.Result(Session(signedIn)));
        app.Post(LOGIN, async ctx =>
        {
            Interlocked.Increment(ref attempts);
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            form["username"].ToString().ShouldBe("admin");
            form["password"].ToString().ShouldBe("password");
            form["rememberMe"].ToString().ShouldBe("true");
            await login.Task.WaitAsync(ctx.RequestAborted);
            signedIn = true;
            return new { username = "admin", password = "password", rememberMe = true };
        });
        app.Get("/api/Settings", async ctx => { await settings.Task.WaitAsync(ctx.RequestAborted); return app.Settings; });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await Expect(page).ToHaveURLAsync(app.Url("/login"));
            await Credentials(page);
            var remember = page.GetByTestId("login-remember-me-input");
            await remember.ClickAsync();
            var submit = page.GetByTestId("login-submit-button");
            try
            {
                await page.RunAndWaitForRequestAsync(() => submit.ClickAsync(), app.Url(LOGIN));
                await Expect(submit).ToBeDisabledAsync();
                await Expect(page.GetByTestId("login-username-input")).ToBeDisabledAsync();
                await Expect(page.GetByTestId("login-password-input")).ToBeDisabledAsync();
                await Expect(remember).ToHaveAttributeAsync("aria-disabled", "true");
                await submit.ClickAsync(new() { Force = true });
                attempts.ShouldBe(1);
                await page.RunAndWaitForRequestAsync(async () =>
                {
                    var result = await page.RunAndWaitForResponseAsync(() => { login.SetResult(); return Task.CompletedTask; }, app.Url(LOGIN));
                    result.Status.ShouldBe(200);
                }, app.Url("/api/Settings"));
                await Expect(submit).ToBeDisabledAsync();
                await submit.EvaluateAsync("button => button.click()");
                attempts.ShouldBe(1);
                var loaded = await page.RunAndWaitForResponseAsync(() => { settings.SetResult(); return Task.CompletedTask; }, app.Url("/api/Settings"));
                loaded.Status.ShouldBe(200);
            }
            finally { login.TrySetResult(); settings.TrySetResult(); }
            await Expect(page).ToHaveURLAsync(app.Url("/"));
            attempts.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldRouteFirstRunToSetup()
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        app.Settings.GeneralSettings.FirstTimeSetup = true;
        await app.RunAsync(Browser, async page =>
        {
            var response = await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/"), app.Url("/api/Settings"));
            var settings = JsonSerializer.Deserialize<ResultDTO<SettingsModelDTO>>(await response.BodyAsync(), DefaultJsonSerializerOptions.ConfigStandard);
            settings!.Value!.GeneralSettings.FirstTimeSetup.ShouldBeTrue();
            await Expect(page.GetByTestId("setup-panel-1")).ToBeVisibleAsync();
            await Expect(page).ToHaveURLAsync(app.Url("/setup"));
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRecoverFromLockoutAndNonblockingHttpErrors(bool connectivityLoss)
    {
        var app = new BrowserApp();
        var signedIn = false;
        var status = 401;
        app.Get(STATUS, _ => BrowserApp.Result(Session(signedIn)));
        app.Post(LOGIN, _ =>
        {
            if (status == 0) return BrowserApp.Result(Results.Json(new { isSuccess = false, statusCode = 403, errors = new[] { new { message = "Domain validation failure", metadata = new { }, reasons = Array.Empty<object>() } }, successes = Array.Empty<object>() }));
            signedIn = status == 200;
            return BrowserApp.Result(signedIn ? true : BrowserApp.Error(status, "Login failure"));
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await Expect(page).ToHaveURLAsync(app.Url("/login"));
            await Credentials(page);
            await page.GetByTestId("login-remember-me-input").ClickAsync();
            var submit = page.GetByTestId("login-submit-button");
            var locked = page.GetByTestId("login-locked-out-alert");
            var invalid = page.GetByTestId("login-invalid-credentials-alert");
            foreach (var code in connectivityLoss ? new[] { 400, 403, 500, 500, 503, 401, 0 } : [401, 401, 401, 403])
            {
                status = code;
                var response = await page.RunAndWaitForResponseAsync(() => submit.ClickAsync(), app.Url(LOGIN));
                response.Status.ShouldBe(code == 0 ? 200 : code);
                await Expect(submit).ToBeEnabledAsync();
                if (code == 401) await Expect(invalid).ToBeVisibleAsync();
                if (code is 403 or 0)
                {
                    await Expect(locked).ToBeVisibleAsync();
                    await Expect(invalid).ToHaveCountAsync(0);
                }
                await Expect(page).ToHaveURLAsync(app.Url("/login"));
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            }
            if (connectivityLoss)
            {
                await page.RouteAsync(app.Url(LOGIN), route => route.AbortAsync(), new() { Times = 1 });
                var failed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                page.RequestFailed += (_, r) => { if (r.Url == app.Url(LOGIN)) failed.TrySetResult(r.Failure); };
                await submit.ClickAsync();
                (await failed.Task.WaitAsync(TimeSpan.FromSeconds(10))).ShouldNotBeNullOrEmpty();
                await Expect(submit).ToBeEnabledAsync();
                await Expect(page.GetByText("Cannot reach the Reaparr backend. Check your connection and try again.")).ToHaveCountAsync(0);
                await Expect(locked).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            }
            status = 200;
            (await page.RunAndWaitForResponseAsync(() => submit.ClickAsync(), app.Url(LOGIN))).Status.ShouldBe(200);
            await Expect(page).ToHaveURLAsync(app.Url("/"));
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldKeepSessionUntilLogoutSucceedsAcrossReloads()
    {
        var app = new BrowserApp();
        var active = true;
        var attempts = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get(STATUS, _ => BrowserApp.Result(Session(active)));
        app.Post(LOGOUT, async ctx =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                await release.Task.WaitAsync(ctx.RequestAborted);
                return BrowserApp.Error(500, "Logout not confirmed");
            }
            active = false;
            return null;
        });
        await app.RunAsync(Browser, async page =>
        {
            (await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/"), app.Url(STATUS))).Status.ShouldBe(200);
            try
            {
                await page.RunAndWaitForRequestAsync(() => SignOut(page), app.Url(LOGOUT));
                await Expect(page).ToHaveURLAsync(app.Url("/"));
                await Expect(page.GetByTestId("login-submit-button")).ToHaveCountAsync(0);
                (await page.RunAndWaitForResponseAsync(() => { release.SetResult(); return Task.CompletedTask; }, app.Url(LOGOUT))).Status.ShouldBe(500);
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(page).ToHaveURLAsync(app.Url("/"));
            (await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url(STATUS))).Status.ShouldBe(200);
            (await page.RunAndWaitForResponseAsync(() => SignOut(page), app.Url(LOGOUT))).Status.ShouldBe(200);
            await Expect(page).ToHaveURLAsync(app.Url("/login"));
            (await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url(STATUS))).Status.ShouldBe(401);
            await Expect(page).ToHaveURLAsync(app.Url("/login"));
            await Expect(page.GetByTestId("login-submit-button")).ToBeEnabledAsync();
            attempts.ShouldBe(2);
        });
    }

    [Test]
    public async Task ShouldClearExpiredSessionAndRetryExpiredInitialization()
    {
        var app = new BrowserApp();
        var session = 0;
        var expire = false;
        app.Get("/api/Debug/logs", _ => BrowserApp.Result(expire && session == 0 ? BrowserApp.Error(401, "Expired") : Array.Empty<object>()));
        app.Get("/api/PlexLibrary", _ => BrowserApp.Result(session == 1 ? BrowserApp.Error(401, "Expired during setup") : app.Libraries));
        app.Post(LOGIN, _ => { session++; app.Libraries[0].Title = "CURRENT-SESSION-LIBRARY"; return BrowserApp.Result(true); });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            var drawer = page.Locator(".navigation-drawer:visible");
            await drawer.GetByText("Settings", new() { Exact = true }).ClickAsync();
            (await page.RunAndWaitForResponseAsync(() => drawer.GetByText("Logs", new() { Exact = true }).ClickAsync(), app.Url("/api/Debug/logs"))).Status.ShouldBe(200);
            var viewer = page.GetByTestId("live-log-viewer");
            expire = true;
            (await page.RunAndWaitForResponseAsync(() => viewer.Locator("button:has(.mdi-refresh)").ClickAsync(), app.Url("/api/Debug/logs"))).Status.ShouldBe(401);
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                await Expect(page).ToHaveURLAsync(app.Url("/login"));
                await Expect(viewer).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("server-drawer-item-1")).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
                var submit = page.GetByTestId("login-submit-button");
                await Expect(submit).ToBeEnabledAsync();
                await Credentials(page);
                var libraries = await page.RunAndWaitForResponseAsync(async () =>
                    (await page.RunAndWaitForResponseAsync(() => submit.ClickAsync(), app.Url(LOGIN))).Status.ShouldBe(200), app.Url("/api/PlexLibrary"));
                libraries.Status.ShouldBe(attempt == 1 ? 401 : 200);
            }
            await Expect(page).ToHaveURLAsync(app.Url("/"));
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await page.GetByTestId("server-drawer-item-1").First.ClickAsync();
            var library = page.GetByTestId("server-drawer-library-1").First;
            await Expect(library).ToContainTextAsync("CURRENT-SESSION-LIBRARY");
            await Expect(library).Not.ToContainTextAsync("Library 1");
        });
    }
}
