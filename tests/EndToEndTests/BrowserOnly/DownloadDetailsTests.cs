using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class DownloadDetailsTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private readonly BrowserApp _app = new(servers: 2);
    private readonly DownloadTaskDTO _first = TaskDetail("10101010-1010-4010-8010-101010101010", "First download details", 1);
    private readonly DownloadTaskDTO _second = TaskDetail("20202020-2020-4020-8020-202020202020", "Second download details", 2);
    private string Logs => $"/api/Download/logs/{_first.Id}";
    private string SecondLogs => $"/api/Download/logs/{_second.Id}";

    public DownloadDetailsTests()
    {
        object Server(DownloadTaskDTO detail) => new
        {
            id = detail.PlexServerId, downloadableTasksCount = 1,
            downloads = new[] { Progress(detail.Id, detail.Title, "Downloading", 5, 5, 100) },
        };
        _app.Get("/api/Download", _ => BrowserApp.Result(new { downloads = new[] { Server(_first), Server(_second) }, patchSequenceByServer = new { } }));
        _app.Get($"/api/Download/detail/{_first.Id}", _ => BrowserApp.Result(_first));
        _app.Get($"/api/Download/detail/{_second.Id}", _ => BrowserApp.Result(_second));
    }

    private static void CheckOwner(HttpContext context, int server)
    {
        var query = context.Request.Query;
        query["type"].ToString().ShouldBe("Movie");
        query["plexLibraryId"].ToString().ShouldBe(server.ToString());
        query["plexServerId"].ToString().ShouldBe(server.ToString());
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static Task Open(IPage page, DownloadTaskDTO task) => page.GetByTestId($"column-actions-details-{task.Id}").ClickAsync();
    private static Task ShowLogs(IPage page) => page.GetByTestId("download-details-dialog-tab-2").ClickAsync();
    private static async Task HideLogs(IPage page)
    {
        await page.GetByTestId("download-details-dialog-tab-1").ClickAsync();
        await Expect(page.GetByTestId("download-details-dialog-tab-content-1")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("download-details-dialog-tab-content-2")).ToHaveCountAsync(0);
    }

    private static async Task Visit(IPage page)
    {
        await page.GotoAsync("/downloads");
        await Expect(page.Locator("[data-cy^='column-actions-details-']").First).ToBeVisibleAsync();
        // Control interval polling without freezing the dialog's transition and focus timers.
        await page.EvaluateAsync("window.renderTimers = { setTimeout, clearTimeout, requestAnimationFrame, cancelAnimationFrame }");
        var now = DateTime.UtcNow;
        await page.Clock.InstallAsync(new() { TimeDate = now });
        await page.Clock.PauseAtAsync(now.AddMinutes(1));
        await page.EvaluateAsync("() => { Object.assign(window, window.renderTimers); delete window.renderTimers; }");
    }

    private static async Task ReleaseResponse(IPage page, TaskCompletionSource release, string path)
    {
        var response = await page.RunAndWaitForResponseAsync(() =>
        {
            release.TrySetResult();
            return Task.CompletedTask;
        }, r => new Uri(r.Url).AbsolutePath == path);
        await response.FinishedAsync();
    }

    [Test]
    public async Task ShouldShowTheCurrentOriginWhenReopeningDownloadDetails()
    {
        var detail = _first;
        _app.Get($"/api/Download/detail/{_first.Id}", _ => BrowserApp.Result(detail));
        _app.Get(Logs, _ => BrowserApp.Result(Array.Empty<object>()));
        await _app.RunAsync(Browser, async page =>
        {
            await Visit(page);
            foreach (var (origin, expected) in new[]
            {
                (new DownloadTaskOriginDTO(null, null), "Manual"),
                (new DownloadTaskOriginDTO(IntegrationType.Radarr, "Local Dev Radarr"), "Radarr — Local Dev Radarr"),
                (new DownloadTaskOriginDTO(IntegrationType.Sonarr, "TV Automation"), "Sonarr — TV Automation"),
                (new DownloadTaskOriginDTO(IntegrationType.Sonarr, null), "Sonarr — Integration unavailable"),
            })
            {
                detail = _first with { Origin = origin };
                await Open(page, _first);
                await Expect(page.GetByTestId("download-details-dialog-origin")).ToHaveTextAsync(expected);
                await page.GetByTestId("dialog-close-button").ClickAsync();
                await Expect(page.Locator(".q-dialog")).ToHaveCountAsync(0);
            }
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldIgnorePreviousOpeningWhenItsResponseArrivesLast(bool delayLogs)
    {
        var held = Gate();
        var release = Gate();
        var secondReads = 0;
        var path = delayLogs ? Logs : $"/api/Download/detail/{_first.Id}";
        var cancelled = Gate();
        _app.Get(path, async ctx =>
        {
            held.TrySetResult();
            await release.Task.WaitAsync(ctx.RequestAborted);
            return delayLogs ? new[] { Log(999, "Wrong first log") } : _first;
        });
        _app.Get(SecondLogs, ctx =>
        {
            CheckOwner(ctx, 2);
            ctx.Request.Query["take"].ToString().ShouldBe("50");
            Interlocked.Increment(ref secondReads);
            return BrowserApp.Result(new[] { Log(202, "Second download log") });
        });
        await _app.RunAsync(Browser, async page =>
        {
            page.RequestFailed += (_, request) =>
            {
                if (new Uri(request.Url).AbsolutePath == path && request.Failure == "net::ERR_ABORTED") cancelled.TrySetResult();
            };
            await Visit(page);
            try
            {
                await Open(page, _first);
                await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if (delayLogs)
                {
                    await Expect(page.GetByTestId("download-details-dialog-title")).ToHaveTextAsync("First download details");
                    await page.GetByTestId("dialog-close-button").ClickAsync();
                }
                else await page.Keyboard.PressAsync("Escape");
                await Expect(page.Locator(".q-dialog")).ToHaveCountAsync(0);
                await page.RunAndWaitForResponseAsync(() => Open(page, _second), r => new Uri(r.Url).AbsolutePath == SecondLogs);
                await Expect(page.GetByTestId("download-details-dialog-title")).ToHaveTextAsync("Second download details");
                await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId("download-details-dialog-title")).ToHaveTextAsync("Second download details");
            await Expect(page.GetByTestId("download-details-dialog-file-name")).ToContainTextAsync("Second download details.mkv");
            await Expect(page.GetByTestId("download-details-dialog-status")).ToContainTextAsync("Downloading");
            await ShowLogs(page);
            await Expect(page.Locator(".logs-panel")).ToContainTextAsync("Second download log");
            await Expect(page.Locator(".logs-panel")).Not.ToContainTextAsync("Wrong first log");
            secondReads.ShouldBe(1);
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldMergeOverlappingInitialLogReads(bool pollFirst)
    {
        var starts = new[] { Gate(), Gate() };
        var releases = new[] { Gate(), Gate() };
        var reads = 0;
        _app.Get(Logs, async ctx =>
        {
            var index = Interlocked.Increment(ref reads) - 1;
            if (index >= 2)
            {
                ctx.Request.Query["sinceId"].ToString().ShouldBe("103");
                return Array.Empty<object>();
            }
            ctx.Response.Headers.CacheControl = "no-store";
            starts[index].TrySetResult();
            await releases[index].Task.WaitAsync(ctx.RequestAborted);
            return new[] { Log(101 + index, $"row {101 + index}"), Log(102 + index, $"row {102 + index}") };
        });
        await _app.RunAsync(Browser, async page =>
        {
            // Chromium serializes identical in-flight GETs. Forward both independently to the fixture.
            await page.RouteAsync($"**{Logs}?*", async route =>
            {
                var response = await route.FetchAsync();
                await route.FulfillAsync(new() { Response = response });
            });
            await Visit(page);
            try
            {
                await Open(page, _first);
                await ShowLogs(page);
                await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Copy all logs" })).ToBeVisibleAsync();
                await starts[0].Task.WaitAsync(TimeSpan.FromSeconds(10));
                reads.ShouldBe(1);
                await page.Clock.FastForwardAsync(1000);
                await starts[1].Task.WaitAsync(TimeSpan.FromSeconds(10));
                await ReleaseResponse(page, releases[pollFirst ? 1 : 0], Logs);
                await Expect(page.Locator(".logs-panel")).ToContainTextAsync(pollFirst ? "row 103" : "row 101");
                await Expect(page.Locator(".logs-panel")).Not.ToContainTextAsync(pollFirst ? "row 101" : "row 103");
                await ReleaseResponse(page, releases[pollFirst ? 0 : 1], Logs);
            }
            finally { foreach (var gate in releases) gate.TrySetResult(); }
            await Expect(page.Locator(".logs-panel .log-row")).ToHaveCountAsync(3);
            foreach (var id in new[] { 101, 102, 103 }) await Expect(page.Locator($"#download-log-entry-{id}")).ToHaveCountAsync(1);
            await page.RunAndWaitForResponseAsync(() => page.Clock.FastForwardAsync(1000), r => new Uri(r.Url).AbsolutePath == Logs);
            reads.ShouldBe(3);
        });
    }

    [Test]
    public async Task ShouldStopPollingHiddenLogsAndCatchUpOnReturn()
    {
        var started = Gate();
        var release = Gate();
        var reads = 0;
        _app.Get(Logs, async ctx =>
        {
            var index = Interlocked.Increment(ref reads);
            if (index == 1) return new[] { Log(101, "Before hiding") };
            if (index > 2) return new[] { Log(102, "While hidden"), Log(103, "Caught up") };
            started.TrySetResult();
            await release.Task.WaitAsync(ctx.RequestAborted);
            return new[] { Log(102, "While hidden") };
        });
        await _app.RunAsync(Browser, async page =>
        {
            await Visit(page);
            try
            {
                await Open(page, _first);
                await ShowLogs(page);
                await Expect(page.Locator(".logs-panel")).ToContainTextAsync("Before hiding");
                await page.Clock.FastForwardAsync(1000);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await HideLogs(page);
                await ReleaseResponse(page, release, Logs);
            }
            finally { release.TrySetResult(); }
            await page.Clock.FastForwardAsync(10000);
            reads.ShouldBe(2);
            await ShowLogs(page);
            await Expect(page.Locator(".logs-panel")).ToContainTextAsync("Caught up");
            await Expect(page.Locator(".logs-panel .log-row")).ToHaveCountAsync(3);
            reads.ShouldBe(3);
        });
    }

    [Test]
    public async Task ShouldRetainLogsOnFailedDeleteAndRejectDelayedPollAfterSuccessfulDelete()
    {
        var attempts = 0;
        var started = Gate();
        var release = Gate();
        _app.Get(Logs, async ctx =>
        {
            var since = ctx.Request.Query["sinceId"].ToString();
            if (attempts == 2) return since.Length > 0 ? Array.Empty<object>() : new[] { Log(104, "New after clear") };
            if (since.Length == 0) return new[] { Log(101, "Original log") };
            since.ShouldBe("101");
            started.TrySetResult();
            await release.Task.WaitAsync(ctx.RequestAborted);
            return new[] { Log(102, "Deleted delayed log") };
        });
        _app.Delete(Logs, _ => Interlocked.Increment(ref attempts) == 1
            ? Task.FromResult<object?>(BrowserApp.Error(503, "Delete unavailable")) : BrowserApp.Result(1));
        await _app.RunAsync(Browser, async page =>
        {
            async Task Clear()
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Delete all logs" }).ClickAsync();
                await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            }
            await Visit(page);
            await Open(page, _first);
            await ShowLogs(page);
            var panel = page.Locator(".logs-panel");
            await Expect(panel).ToContainTextAsync("Original log");
            await Clear();
            await Expect(page.Locator(".q-notification").Filter(new() { HasText = "Could not confirm log deletion. Reopen the download details" })).ToBeVisibleAsync();
            await Expect(panel).ToContainTextAsync("Original log");
            await Expect(page.GetByText("Logs deleted")).ToHaveCountAsync(0);
            try
            {
                await page.Clock.FastForwardAsync(1000);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                attempts.ShouldBe(1);
                await Clear();
                await Expect(page.Locator(".q-notification").Filter(new() { HasText = "Logs deleted" })).ToBeVisibleAsync();
                await ReleaseResponse(page, release, Logs);
            }
            finally { release.TrySetResult(); }
            await page.Clock.FastForwardAsync(1000);
            await Expect(panel).ToContainTextAsync("New after clear");
            await Expect(panel).Not.ToContainTextAsync("Original log");
            await Expect(panel).Not.ToContainTextAsync("Deleted delayed log");
        });
    }

    [Test]
    public async Task ShouldCopyAllPersistedLogsAfterTabChangeAndHandleExportAndClipboardFailures()
    {
        var rows = Enumerable.Range(1, 57).Select(i => Log(i, $"Persisted entry {i}")).ToArray();
        var exports = 0;
        var started = Gate();
        var release = Gate();
        _app.Get(Logs, async ctx =>
        {
            CheckOwner(ctx, 1);
            if (ctx.Request.Query.ContainsKey("take")) return rows.Take(50).ToArray();
            ctx.Request.Query.Count.ShouldBe(3);
            var attempt = Interlocked.Increment(ref exports);
            if (attempt == 1) return BrowserApp.Error(503, "Export unavailable");
            if (attempt == 3)
            {
                started.TrySetResult();
                await release.Task.WaitAsync(ctx.RequestAborted);
            }
            return rows;
        });
        await _app.RunAsync(Browser, async page =>
        {
            await page.AddInitScriptAsync("""
                window.clipboardWrites = [];
                Object.defineProperty(navigator, 'clipboard', { value: { writeText: async text => {
                    if (window.clipboardWrites.push(text) === 1) throw new Error('Clipboard denied');
                } } });
                """);
            await Visit(page);
            await Open(page, _first);
            await ShowLogs(page);
            var copy = page.GetByRole(AriaRole.Button, new() { Name = "Copy all logs" });
            await copy.ClickAsync();
            await Expect(page.GetByText("Could not copy the full log history. Please retry.")).ToBeVisibleAsync();
            (await page.EvaluateAsync<int>("window.clipboardWrites.length")).ShouldBe(0);
            await copy.ClickAsync();
            await page.WaitForFunctionAsync("() => window.clipboardWrites.length === 1");
            await Expect(page.GetByText("Logs copied to clipboard")).ToHaveCountAsync(0);
            try
            {
                await copy.ClickAsync();
                await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await HideLogs(page);
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByText("Logs copied to clipboard")).ToBeVisibleAsync();
            var writes = await page.EvaluateAsync<string[]>("window.clipboardWrites");
            writes.Length.ShouldBe(2);
            writes[1].Split('\n').Select(x => x[x.IndexOf("Persisted entry", StringComparison.Ordinal)..]).ShouldBe(Enumerable.Range(1, 57).Select(i => $"Persisted entry {i}"));
            exports.ShouldBe(3);
        });
    }

    [Test]
    public async Task ShouldUseKeyboardControlsAndRequireConfirmationBeforeDeletingLogs()
    {
        var deleteCount = 0;
        _app.Get(Logs, _ => BrowserApp.Result(new[] { Log(101, "Older toolbar log"), Log(102, "Newer toolbar log") }));
        _app.Delete(Logs, ctx => { CheckOwner(ctx, 1); deleteCount++; return BrowserApp.Result(2); });
        await _app.RunAsync(Browser, async page =>
        {
            await Visit(page);
            await Open(page, _first);
            await ShowLogs(page);
            ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
            var first = page.Locator(".logs-panel .log-row").First;
            await Expect(Button("Copy all logs")).ToBeVisibleAsync();
            await Expect(first).ToContainTextAsync("Older toolbar log");
            await Button("Oldest first").PressAsync("Enter");
            await Expect(Button("Newest first")).ToBeVisibleAsync();
            await Expect(first).ToContainTextAsync("Newer toolbar log");
            await Button("Filter by log level").PressAsync("Enter");
            await Expect(page.Locator(".q-menu:visible")).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");
            await Expect(page.Locator(".q-menu")).ToHaveCountAsync(0);
            var dialog = page.GetByTestId("confirmation-dialog");
            await Button("Delete all logs").PressAsync("Enter");
            await Expect(dialog).ToContainTextAsync("Are you sure you want to delete all logs for this download task?");
            deleteCount.ShouldBe(0);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).PressAsync("Enter");
            await Expect(dialog).ToHaveCountAsync(0);
            deleteCount.ShouldBe(0);
            await Expect(first).ToContainTextAsync("Newer toolbar log");
            await Button("Delete all logs").PressAsync("Enter");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirm" }).PressAsync("Enter");
            await Expect(page.GetByTestId("download-details-dialog-tab-content-2")).ToContainTextAsync("No logs found for this download task.");
            deleteCount.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldRecoverFromFailedOpeningAndShowDownloadMetadata()
    {
        var reads = 0;
        var path = $"/api/Download/detail/{_second.Id}";
        _app.Get(path, _ => Interlocked.Increment(ref reads) == 1
            ? Task.FromResult<object?>(BrowserApp.Error(404, "Current task unavailable")) : BrowserApp.Result(_second));
        _app.Get(SecondLogs, _ => BrowserApp.Result(Array.Empty<object>()));
        await _app.RunAsync(Browser, async page =>
        {
            await Visit(page);
            (await page.RunAndWaitForResponseAsync(() => Open(page, _second), _app.Url(path))).Status.ShouldBe(404);
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await page.Keyboard.PressAsync("Escape");
            await Expect(page.Locator(".q-dialog")).ToHaveCountAsync(0);
            await page.RunAndWaitForResponseAsync(() => Open(page, _second), r => new Uri(r.Url).AbsolutePath == SecondLogs);
            await Expect(page.GetByTestId("download-details-dialog-title")).ToHaveTextAsync("Second download details");
            await Expect(page.GetByTestId("download-details-dialog-status")).ToContainTextAsync("Downloading");
            await Expect(page.GetByTestId("download-details-dialog-file-name")).ToContainTextAsync("Second download details.mkv");
            await Expect(page.GetByTestId("download-details-dialog-download-path")).ToContainTextAsync("/downloads");
            await Expect(page.GetByTestId("download-details-dialog-destination-path")).ToContainTextAsync("/media/Movie");
            await Expect(page.GetByTestId("download-details-dialog-download-url")).ToContainTextAsync("http://plex.invalid/file.mkv");
            await Expect(page.GetByText("Current task unavailable")).ToHaveCountAsync(0);
            reads.ShouldBe(2);
        });
    }

    private static object Progress(Guid id, string title, string status, decimal percentage, long received, long total) => new
    {
        id, title, mediaType = "Movie", status, percentage, dataReceived = received, dataTotal = total,
        downloadSpeed = 0, timeRemaining = 0, mediaId = (int?)null, plexLibraryId = (int?)null,
        children = Array.Empty<object>(),
    };

    private static DownloadTaskDTO TaskDetail(string id, string title, int server) => new()
    {
        Id = Guid.Parse(id), RatingKey = 1, Title = title, FullTitle = title, MediaType = PlexMediaType.Movie,
        DownloadTaskType = DownloadTaskType.Movie, Status = DownloadStatus.Downloading, AudioQuality = AudioQuality.None,
        Percentage = 5, DataReceived = 5, DataTotal = 100, CreatedAt = new DateTime(2026, 11, 4, 10, 0, 0, DateTimeKind.Utc),
        FileName = title + ".mkv", TimeRemaining = 10, DownloadDirectory = "/downloads", DestinationDirectory = "/media/Movie",
        FileLocationUrl = "/library/parts/1/file.mkv", DownloadSpeed = 1024, FileTransferSpeed = 0,
        DownloadUrl = "http://plex.invalid/file.mkv", PlexServerId = server, PlexLibraryId = server,
        ParentId = Guid.Empty, Children = [], Origin = new DownloadTaskOriginDTO(null, null),
    };

    private static object Log(int id, string message) => new
    {
        id, message, logLevel = "Information", status = "Downloading", createdAt = "2026-11-04T10:00:00Z",
    };
}
