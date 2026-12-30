using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using static Reaparr.EndToEndTests.ActivityTests;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ServerConnectionTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string API = "/api/PlexServerConnection";
    private const string PROGRESS = "check-server-connection-dialog-progress";
    private const string HIDE = "check-server-connection-dialog-hide-btn";
    private const string DIALOG = "check-server-connection-dialog";
    private const string RESULT_PREFIX = "check-server-connections-dialog-result-text-";
    private static Task Update(BrowserApp app, int server, int connection, int code) => app.SendAsync("progress", "ServerConnectionCheckStatusProgress", new
    {
        plexServerId = server, plexServerConnectionId = connection, completed = code != 0, connectionSuccessful = code == 200, statusCode = code,
        message = code == 200 ? "Connected" : "Unavailable", retryAttemptCount = 0, retryAttemptIndex = 0, timeToNextRetry = 0,
    });
    private static async Task Begin(BrowserApp app, IPage page, Dictionary<int, int[]> connections, int round)
    {
        foreach (var id in connections.Keys) await Publish(app, "InspectPlexServerJob", $"inspect-{round}-{id}", new { plexServerIds = new[] { id } });
        await Publish(app, Connections, $"check-{round}", new { plexServersWithConnectionIds = connections });
        await Expect(page.GetByTestId("background-activity-button-loading")).ToBeAttachedAsync();
        await Expect(page.GetByTestId(DIALOG)).ToHaveCountAsync(0);
        await Open(page, Connections);
        await Expect(page.GetByTestId(DIALOG)).ToBeVisibleAsync();
        await Expect(page.GetByTestId(PROGRESS)).ToHaveAttributeAsync("data-completed", "false");
    }

    [Test]
    public async Task ShouldStartFreshDialogSessionsWithoutReloading()
    {
        var app = ServerDialogTests.Servers();
        var round = 0;
        var active = true;
        var reads = 0;
        app.Get("/api/Authentication/status", _ => BrowserApp.Result(active ? new { isLoggedIn = true, userName = $"session{round}", claims = Array.Empty<string>() } : BrowserApp.Error(401, "Unauthorized")));
        app.Post("/api/Authentication/logout", _ => { active = false; return BrowserApp.Result(null); });
        app.Post("/api/Authentication/login", _ => { active = true; round++; return BrowserApp.Result(null); });
        app.Get("/api/Update/Check", _ => BrowserApp.Result(UpdateTests.Release($"1.1.{round}", $"Release for session {round}")));
        app.Get("/api/PlexAccount/refresh/1", _ =>
        {
            reads++;
            return BrowserApp.Result(new[] { new { plexAccountId = 1, plexAccountName = $"Account {round}", access = new[] { new { plexServerId = 1,
                plexServerName = $"Access source {round}", isServerOffline = false, libraryRefreshFailed = false, state = "Granted", libraryAccess = Array.Empty<object>() } } } });
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            var original = await page.EvaluateAsync<double>("performance.timeOrigin");
            for (var index = 1; index <= 2; index++)
            {
                await page.GetByTestId("account-selector-btn").ClickAsync();
                await page.GetByText("Logout", new() { Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(app.Url("/login"));
                await page.GetByTestId("login-username-input").FillAsync($"session{index}");
                await page.GetByTestId("login-password-input").FillAsync("fixture-password");
                await page.GetByTestId("login-submit-button").ClickAsync();
                await Expect(page).ToHaveURLAsync(app.Url("/"));
                (await page.EvaluateAsync<double>("performance.timeOrigin")).ShouldBe(original);
                await page.GetByTestId("account-selector-btn").ClickAsync();
                await page.GetByTestId("refresh-account-1-btn").ClickAsync();
                await Expect(page.GetByTestId("refresh-account-access-dialog")).ToHaveCountAsync(1);
                await Expect(page.GetByTestId("access-dialog-title-server-1")).ToHaveTextAsync($"Access source {index}");
                await page.GetByTestId("refresh-account-access-dialog-hide-btn").ClickAsync();
                await Expect(page.GetByTestId("refresh-account-access-dialog")).ToHaveCountAsync(0);
                await page.Keyboard.PressAsync("Escape");
                await page.Locator(".app-bar .update-button:visible").ClickAsync();
                var update = page.GetByTestId("updatedialog-cy");
                await Expect(update).ToContainTextAsync($"Release for session {index}");
                await update.GetByTestId("dialog-close-button").ClickAsync();
                await Expect(update).ToHaveCountAsync(0);
                await ServerDialogTests.Show(page, 3);
                await page.GetByTestId("server-dialog-tab-content-3").Locator("[aria-label=Help]").First.ClickAsync();
                var help = page.GetByTestId("q-card-dialog-cy");
                await Expect(help).ToContainTextAsync("Enable this Plex server");
                await help.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
                await Expect(help).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("server-dialog-cy")).ToBeVisibleAsync();
                await ServerDialogTests.Close(page);
                await Begin(app, page, new() { [1] = [1] }, index);
                await Update(app, 1, 1, 200);
                await Expect(page.GetByTestId(PROGRESS)).ToHaveAttributeAsync("data-completed", "true");
                await Expect(page.GetByTestId(RESULT_PREFIX + "success-1")).ToBeVisibleAsync();
                await page.GetByTestId(HIDE).ClickAsync();
                await Expect(page.GetByTestId(DIALOG)).ToHaveCountAsync(0);
                reads.ShouldBe(index);
            }
        });
    }

    [Test]
    public async Task ShouldSeparateReachableFailedAndPendingServersWithoutAutoOpening()
    {
        var app = new BrowserApp(4);
        app.Connections.RemoveAt(3);
        foreach (var id in new[] { 1, 3 })
        {
            var extra = BrowserApp.Connection(id, id + 10);
            extra.Url = $"http://extra-{id}.invalid";
            extra.ChosenConnection = false;
            app.Connections.Add(extra);
        }
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Begin(app, page, new() { [1] = [1, 11], [2] = [2], [3] = [3, 13] }, 1);
            await Update(app, 1, 1, 200);
            await Update(app, 1, 11, 0);
            await Update(app, 2, 2, 503);
            await Update(app, 3, 3, 503);
            await Update(app, 3, 13, 0);
            for (var id = 1; id <= 3; id++) await Expect(page.GetByTestId($"check-server-connections-dialog-server-title-{id}")).ToBeAttachedAsync();
            await Expect(page.GetByTestId(RESULT_PREFIX + "success-1")).ToBeAttachedAsync();
            await Expect(page.GetByTestId(RESULT_PREFIX + "completed-2")).ToBeAttachedAsync();
            await Expect(page.GetByTestId(RESULT_PREFIX + "completed-3")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId(PROGRESS)).ToHaveAttributeAsync("data-completed", "false");
            await Expect(page.GetByText("Checking 2 of 3 Plex servers connections")).ToBeVisibleAsync();
            foreach (var id in new[] { 3, 13 }) await Expect(page.GetByTestId($"check-server-connections-dialog-{id}").First).ToBeAttachedAsync();
            await Update(app, 1, 11, 503);
            await Update(app, 3, 13, 503);
            await Expect(page.GetByTestId(PROGRESS)).ToHaveAttributeAsync("data-completed", "true");
            foreach (var id in new[] { 1, 2, 3, 11, 13 }) await Expect(page.GetByTestId($"check-server-connections-dialog-{id}")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId(RESULT_PREFIX + "completed-3")).ToBeAttachedAsync();
        });
    }

    [Test]
    public async Task ShouldIgnoreStaleValidationIdentityAndAllowUntestedDraft()
    {
        var app = ServerDialogTests.Servers();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Post(API + "/validate", async ctx =>
        {
            var url = (await ctx.Request.ReadFromJsonAsync<ValidatePlexServerConnectionEndpointRequest>())!.Url;
            url.ShouldBeOneOf("http://a.example", "http://b.example");
            if (url == "http://a.example") await release.Task.WaitAsync(ctx.RequestAborted);
            return new { machineIdentifier = url == "http://a.example" ? "identity-a" : "identity-b", version = "1" };
        });
        app.Post(API, async ctx =>
        {
            var body = (await ctx.Request.ReadFromJsonAsync<PlexServerConnectionDTO>())!;
            body.Url.ShouldBe("http://c.example");
            body.Id = 987;
            body.Type = PlexConnectionTypes.Public;
            body.IsCustom = true;
            app.Connections.Add(body);
            return Results.Json(new { isSuccess = true, statusCode = 201, value = body, errors = Array.Empty<object>(), successes = Array.Empty<object>() }, statusCode: 201);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await ServerDialogTests.Show(page, 2);
            await page.GetByRole(AriaRole.Button, new() { Name = "Add connection" }).ClickAsync();
            var input = page.GetByTestId("draft-connection-url");
            var validate = page.GetByTestId("validation-button").Filter(new() { Visible = true });
            var identity = page.GetByTestId("draft-connection-identity");
            var first = page.WaitForResponseAsync(r => r.Url == app.Url(API + "/validate") && r.Request.PostData!.Contains("a.example"));
            try
            {
                await input.FillAsync("http://a.example");
                await page.RunAndWaitForRequestAsync(() => validate.ClickAsync(), app.Url(API + "/validate"));
                await input.FillAsync("http://b.example");
                await validate.ClickAsync();
                await Expect(identity).ToHaveValueAsync("identity-b");
            }
            finally { release.TrySetResult(); }
            (await (await first).TextAsync()).ShouldContain("identity-a");
            await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
            await Expect(identity).ToHaveValueAsync("identity-b");
            await input.FillAsync("http://c.example");
            await Expect(identity).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Button, new() { Name = "Create Connection" }).ClickAsync();
            await Expect(page.Locator(".server-connection-row").Filter(new() { HasText = "http://c.example" })).ToBeVisibleAsync();
        });
    }

    [Test]
    public async Task ShouldShowTerminalResultForMissingOrEmptyConnections()
    {
        var app = ServerDialogTests.Servers(2);
        app.Connections.RemoveAt(1);
        app.Get(API + "/check/1", _ => BrowserApp.Result(BrowserApp.Error(404, "Missing")));
        app.Get(API + "/check/by-server/2", _ => BrowserApp.Result(BrowserApp.Error(400, "Empty")));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            foreach (var (id, button, text) in new[] { (1, "check-connection-btn-1", "Could not check"), (2, "check-all-connections-btn", "No Connections") })
            {
                await ServerDialogTests.Show(page, 2, id);
                await page.GetByTestId(button).ClickAsync();
                await Expect(page.GetByTestId("check-server-connection-dialog-result")).ToContainTextAsync(text);
                await Expect(page.GetByTestId(PROGRESS)).ToHaveCountAsync(0);
                await page.GetByTestId(HIDE).ClickAsync();
                await ServerDialogTests.Close(page);
            }
        });
    }

    [Test]
    public async Task ShouldUpdateUncheckedRowWithoutReloadingList()
    {
        var app = ServerDialogTests.Servers();
        app.Connections[0].LatestConnectionStatus = null;
        var reads = 0;
        var checks = 0;
        app.Get(API, _ => { reads++; return BrowserApp.Result(app.Connections); });
        app.Get(API + "/check/1", _ =>
        {
            var ok = ++checks == 1;
            var status = new PlexServerStatusDTO
            {
                Id = checks, PlexServerId = 1, PlexServerConnectionId = 1, IsSuccessful = ok,
                LastChecked = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc),
                StatusCode = ok ? 200 : 503, StatusMessage = ok ? "Completed" : "Unavailable",
            };
            app.Connections[0].LatestConnectionStatus = status;
            return BrowserApp.Result(status);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/empty");
            await ServerDialogTests.Show(page, 2);
            var row = page.Locator(".server-connection-row:has([data-cy=check-connection-btn-1])");
            await Expect(row.GetByTestId("status-indicator-unchecked")).ToBeVisibleAsync();
            (await row.GetByTestId("status-indicator-unchecked").GetAttributeAsync("negative")).ShouldBeNull();
            var initial = reads;
            foreach (var online in new[] { true, false })
            {
                var button = page.GetByTestId("check-connection-btn-1");
                var response = await page.RunAndWaitForResponseAsync(() => button.ClickAsync(), app.Url(API + "/check/1"));
                var result = JsonSerializer.Deserialize<ResultDTO<PlexServerStatusDTO>>(await response.BodyAsync(), DefaultJsonSerializerOptions.ConfigStandard);
                result!.Value!.IsSuccessful.ShouldBe(online);
                if (online) await Expect(page.GetByTestId(PROGRESS)).ToHaveAttributeAsync("data-completed", "false");
                await page.GetByTestId(HIDE).ClickAsync();
                await Expect(page.GetByTestId(DIALOG)).ToHaveCountAsync(0);
                var indicator = row.GetByTestId(online ? "status-indicator-online" : "status-indicator-offline");
                await Expect(indicator).ToBeVisibleAsync();
                (await indicator.GetAttributeAsync(online ? "positive" : "negative")).ShouldNotBeNull();
                await Expect(button).ToBeEnabledAsync();
            }
            checks.ShouldBe(2);
            reads.ShouldBe(initial);
        });
    }

    [Test]
    public async Task ShouldValidateAndPersistOnlyHttpsOriginsWhileOffline()
    {
        var app = ServerDialogTests.Servers();
        app.Connections.Clear();
        var writes = 0;
        async Task<object?> Save(HttpContext ctx)
        {
            var edit = ctx.Request.Method == "PATCH";
            var port = edit ? 32401 : 32400;
            var url = $"https://plex.example.test:{port}";
            object expected = edit
                ? new UpdatePlexServerConnectionEndpointRequest { Id = 9001, Protocol = "https", Address = "plex.example.test", Port = port, Url = url, PlexServerId = 1 }
                : new CreatePlexServerConnectionEndpointRequest { Protocol = "https", Address = "plex.example.test", Port = port, Url = url, PlexServerId = 1 };
            var payload = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            JsonElement.DeepEquals(payload, JsonSerializer.SerializeToElement(expected, JsonSerializerOptions.Web)).ShouldBeTrue();
            writes++;
            var connection = payload.Deserialize<PlexServerConnectionDTO>(DefaultJsonSerializerOptions.ConfigStandard)!;
            connection.Id = 9001;
            connection.Type = PlexConnectionTypes.Public;
            connection.IsCustom = true;
            app.Connections.Clear();
            app.Connections.Add(connection);
            return connection;
        }
        app.Post(API, Save);
        app.Patch(API, Save);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await ServerDialogTests.Show(page, 2);
            await page.GetByRole(AriaRole.Button, new() { Name = "Add connection" }).ClickAsync();
            foreach (var edit in new[] { false, true })
            {
                if (edit) await page.Locator(".server-connection-row__edit button").ClickAsync();
                var dialog = page.GetByTestId("q-card-dialog-cy");
                var input = dialog.Locator("input").First;
                var save = dialog.GetByRole(AriaRole.Button, new() { Name = edit ? "Update Connection" : "Create Connection" });
                foreach (var invalid in new[] { "ftp://plex.example.test:32400/path", "not-a-valid-url" })
                {
                    await input.FillAsync(invalid);
                    await input.BlurAsync();
                    await Expect(dialog.Locator(".invalid-icon")).ToBeVisibleAsync();
                    await Expect(save).ToBeDisabledAsync();
                    writes.ShouldBe(edit ? 1 : 0);
                }
                var origin = "https://plex.example.test:" + (edit ? 32401 : 32400);
                await input.FillAsync(origin + "/path");
                await input.BlurAsync();
                await Expect(input).ToHaveValueAsync(origin + "/path");
                await Expect(dialog.Locator(".valid-icon")).ToBeVisibleAsync();
                var result = await page.RunAndWaitForResponseAsync(() => save.ClickAsync(), r => r.Url == app.Url(API) && r.Request.Method == (edit ? "PATCH" : "POST"));
                result.Status.ShouldBe(200);
                await Expect(dialog).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("server-dialog-cy")).ToContainTextAsync(origin);
                writes.ShouldBe(edit ? 2 : 1);
            }
            await Expect(page.GetByTestId("server-dialog-cy")).Not.ToContainTextAsync("https://plex.example.test:32400");
        });
    }
}
