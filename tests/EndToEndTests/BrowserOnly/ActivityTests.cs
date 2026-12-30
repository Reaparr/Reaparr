using System.Text.Json;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ActivityTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string JOBS = "/api/BackgroundJobs";
    private const string SYNC = "/api/PlexLibrary/sync-status";
    internal const string Connections = "CheckAllConnectionsStatusByPlexServerJob";
    private const string LIBRARY = "LibrarySyncJob";
    private const string BADGE = "background-activity-button-badge";
    private const string LOADING = "background-activity-button-loading";
    private const string ACTIVITY = "background-activity-button";
    private const string ROWS = "sync-server-media-dialog-library-status";
    private const string SERVERS = "sync-server-media-dialog-server-title";
    private const string LIBRARIES = "sync-server-media-dialog-library-title";
    internal static object Job(string type, string id, object data, string status = "Started") => new
    {
        id, jobType = type, status, jobStartTime = DateTime.UtcNow, jsonString = JsonSerializer.Serialize(data),
    };
    internal static Task Publish(BrowserApp app, string type, string id, object data, string status = "Started") =>
        app.SendAsync("progress", "JobStatusUpdate", Job(type, id, data, status));
    internal static async Task Open(IPage page, string type)
    {
        await page.GetByTestId(ACTIVITY).ClickAsync();
        await page.GetByTestId(type + "activity-button").ClickAsync();
    }
    private static object Row(int id, string status) => new
    {
        plexLibraryId = id, plexServerId = id, priority = 1, status, isServerOffline = false,
        createdAt = DateTime.UtcNow.AddMinutes(-1), completedAt = status is "Completed" or "Cancelled" ? DateTime.UtcNow : (DateTime?)null,
    };
    private static Task SyncJob(BrowserApp app, int id, string status = "Started") =>
        Publish(app, LIBRARY, $"sync-{id}", new { serverId = id, libraryId = id, forceMediaRefresh = false }, status);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRecoverActivityFromTheAuthoritativeSnapshot(bool failure)
    {
        var app = new BrowserApp(3);
        var reads = 0;
        app.Get(JOBS, _ => BrowserApp.Result(Interlocked.Increment(ref reads) != 2 ? Array.Empty<object>() :
            failure ? BrowserApp.Error(500, "Jobs unavailable") : new[] { Job(Connections, "running", new { }) }));
        await app.RunAsync(Browser, async page =>
        {
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/empty"), app.Url(JOBS));
            await Expect(page.GetByTestId(BADGE)).ToHaveCountAsync(0);
            var result = await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url(JOBS));
            result.Status.ShouldBe(failure ? 500 : 200);
            var button = page.GetByTestId(ACTIVITY);
            var empty = page.GetByTestId("no-background-activity-button");
            if (failure)
            {
                var warning = page.GetByTestId("background-activity-sync-warning");
                await Expect(warning).ToBeVisibleAsync();
                await button.ClickAsync();
                await Expect(empty).ToHaveCountAsync(0);
                var retry = page.GetByTestId("background-activity-retry");
                await Expect(retry).ToContainTextAsync("Retry");
                await page.RunAndWaitForResponseAsync(() => retry.ClickAsync(), app.Url(JOBS));
                await Expect(warning).ToHaveCountAsync(0);
            }
            else
            {
                await Expect(page.GetByTestId(BADGE)).ToContainTextAsync("1");
                await Expect(page.GetByTestId(LOADING)).ToBeAttachedAsync();
                await button.ClickAsync();
                await Expect(page.GetByTestId(Connections + "activity-button")).ToBeVisibleAsync();
                await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url(JOBS));
            }
            await Expect(page.GetByTestId(LOADING)).ToHaveCountAsync(0);
            await button.ClickAsync();
            await Expect(empty).ToBeVisibleAsync();
            reads.ShouldBe(3);
        });
    }

    [Test]
    public async Task ShouldClearActivityWhenConnectionJobFinishes()
    {
        var app = new BrowserApp(3);
        var data = new { plexServersWithConnectionIds = Enumerable.Range(1, 3).ToDictionary(i => i, i => new[] { i }) };
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await Expect(page.GetByTestId(ACTIVITY)).ToBeVisibleAsync();
            await Expect(page.GetByTestId(BADGE)).ToHaveCountAsync(0);
            await Expect(page.GetByTestId(LOADING)).ToHaveCountAsync(0);
            await Publish(app, Connections, "check", data);
            await Expect(page.GetByTestId(BADGE)).ToContainTextAsync("1");
            await Expect(page.GetByTestId(LOADING)).ToBeAttachedAsync();
            await Open(page, Connections);
            await Expect(page.GetByTestId("check-server-connection-dialog")).ToBeVisibleAsync();
            await Publish(app, Connections, "check", data, "Completed");
            await Expect(page.GetByTestId(BADGE)).ToHaveCountAsync(0);
            await Expect(page.GetByTestId(LOADING)).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldRestoreQueueOnlySyncWithoutInventingProgress()
    {
        var app = new BrowserApp(3);
        var queued = false;
        app.Get(SYNC, _ => BrowserApp.Result(queued ? new[] { Row(1, "Queued") } : []));
        await app.RunAsync(Browser, async page =>
        {
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/empty"), app.Url(SYNC));
            queued = true;
            await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), app.Url(SYNC));
            await Expect(page.GetByTestId(BADGE)).ToContainTextAsync("1");
            await Expect(page.GetByTestId(LOADING)).ToBeAttachedAsync();
            await Open(page, LIBRARY);
            await Expect(page.GetByTestId(ROWS)).ToContainTextAsync("Queued");
            await Expect(page.GetByTestId(ROWS)).Not.ToContainTextAsync("%");
            await Expect(page.GetByTestId("sync-server-media-dialog-library-eta")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldShowConcurrentSyncProgressAndCompletionForThreeServers()
    {
        var app = new BrowserApp(3);
        var ids = new[] { 1, 2, 3 };
        object[] queue = [];
        app.Get(SYNC, _ => BrowserApp.Result(queue));
        await app.RunAsync(Browser, async page =>
        {
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/empty"), app.Url(SYNC));
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            queue = ids.Select(id => Row(id, "Processing")).ToArray();
            await page.RunAndWaitForResponseAsync(async () => { foreach (var id in ids) await SyncJob(app, id); }, app.Url(SYNC));
            await Open(page, LIBRARY);
            await Expect(page.GetByTestId(SERVERS)).ToContainTextAsync(ids.Select(id => $"Server {id}").ToArray());
            await Expect(page.GetByTestId(LIBRARIES)).ToContainTextAsync(ids.Select(id => $"Library {id}").ToArray());
            foreach (var received in new[] { 0, 250, 500, 750, 1000 })
            {
                foreach (var id in ids)
                    await app.SendAsync("progress", "LibraryProgress", new LibrarySyncProgressDTO
                    {
                        PlexLibraryId = id, TimeRemaining = TimeSpan.Zero, Errors = [],
                        Items = [new LibrarySyncProgressItemDTO { MediaType = PlexMediaType.Movie, Received = received, Total = 1000, TimeRemaining = TimeSpan.Zero }],
                    });
                var bars = page.Locator(".q-tree__node-header:has([data-cy=sync-server-media-dialog-library-title]) .q-linear-progress");
                await Expect(bars).ToHaveCountAsync(3);
                if (received is > 0 and < 1000)
                    await Expect(bars).ToHaveTextAsync(Enumerable.Repeat($"{received / 10}%", 3).ToArray());
            }
            queue = ids.Select(id => Row(id, "Completed")).ToArray();
            foreach (var id in ids) await SyncJob(app, id, "Completed");
            await Expect(page.GetByTestId(ROWS)).ToContainTextAsync(new[] { "Completed", "Completed", "Completed" });
            await page.GetByTestId("sync-server-media-dialog-hide-btn").ClickAsync();
            await Expect(page.GetByTestId("sync-server-media-dialog")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldRemoveOnlyCancelledSyncBeforeAndAfterHeldQueueRefresh()
    {
        var app = new BrowserApp(3);
        var active = false;
        var cancelled = false;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get(SYNC, async ctx =>
        {
            if (!active) return Array.Empty<object>();
            if (cancelled) await release.Task.WaitAsync(ctx.RequestAborted);
            return new[] { Row(1, cancelled ? "Cancelled" : "Queued"), Row(2, "Queued") };
        });
        app.Delete("/api/PlexLibrary/cancel/1", _ => { cancelled = true; return BrowserApp.Result(null); });
        await app.RunAsync(Browser, async page =>
        {
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/empty"), app.Url(SYNC));
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            active = true;
            await page.RunAndWaitForResponseAsync(() => SyncJob(app, 1), app.Url(SYNC));
            await Open(page, LIBRARY);
            await Expect(page.GetByTestId(LIBRARIES)).ToHaveCountAsync(2);
            async Task AssertOther()
            {
                await Expect(page.GetByTestId(SERVERS)).ToHaveCountAsync(1);
                await Expect(page.GetByTestId(SERVERS)).ToContainTextAsync("Server 2");
                await Expect(page.GetByTestId(LIBRARIES)).ToHaveCountAsync(1);
                await Expect(page.GetByTestId(LIBRARIES)).ToContainTextAsync("Library 2");
            }
            var refresh = page.WaitForResponseAsync(app.Url(SYNC));
            try
            {
                var result = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("sync-server-media-dialog-cancel-library-1").ClickAsync(), app.Url("/api/PlexLibrary/cancel/1"));
                result.Status.ShouldBe(200);
                await AssertOther();
            }
            finally { release.TrySetResult(); }
            await refresh;
            await AssertOther();
        });
    }
}
