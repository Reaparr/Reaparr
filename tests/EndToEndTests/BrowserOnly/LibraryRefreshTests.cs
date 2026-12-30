using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class LibraryRefreshTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string REFRESH = "media-overview-refresh-library-btn";
    private const string BANNER = "media-overview-library-sync-queued-banner";
    private const string PANEL = "media-overview-library-sync-queued-panel";
    private const string PROCESSING = "refresh-library-container";
    private const string STATUS = "/api/PlexLibrary/sync-status";
    private readonly Dictionary<int, LibrarySyncJobQueueDTO> _jobs = [];
    private int _attempt;
    private int _reads;
    private int _mediaReads;

    private LibrarySyncJobQueueDTO Queue(int library, string status, bool offline = false) => _jobs[library] = new()
    {
        PlexLibraryId = library, PlexServerId = 1, Priority = 1, Status = Enum.Parse<LibrarySyncJobStatus>(status), IsServerOffline = offline,
        CreatedAt = DateTime.UtcNow.AddMinutes(-1), StartedAt = null, CompletedAt = status == "Completed" ? DateTime.UtcNow : null,
        ErrorMessage = status == "Failed" ? "Plex refresh failed" : null,
    };

    private BrowserApp Setup(string type = "Movie", bool second = false, bool offline = false)
    {
        var app = new BrowserApp(mediaType: type);
        if (second)
        {
            app.AddLibrary(1);
            Queue(1, "Processing");
        }
        var library = second ? 2 : 1;
        app.Get(STATUS, _ =>
        {
            Interlocked.Increment(ref _reads);
            return BrowserApp.Result(_jobs.Values.ToArray());
        });
        app.Post($"/api/PlexLibrary/refresh/{library}", async ctx =>
        {
            var body = (await ctx.Request.ReadFromJsonAsync<RefreshLibraryMediaEndpointRequest>()).ShouldNotBeNull();
            body.ForceLibrarySync.ShouldBeTrue();
            body.ForceMediaRefresh.ShouldBeFalse();
            _attempt++;
            return Queue(library, "Queued", offline);
        });
        var item = BrowserApp.Item(1, type, "Retained title", library);
        item.PlexServerId = 1;
        app.Media.Add(item);
        app.Get("/api/PlexMedia", _ =>
        {
            Interlocked.Increment(ref _mediaReads);
            return BrowserApp.Result(BrowserApp.Stats(app.Media));
        });
        return app;
    }

    private Task Publish(BrowserApp app, int library, string status) => app.SendAsync("progress", "JobStatusUpdate", new
    {
        id = $"sync-{library}-{(library == 2 ? _attempt : 0)}", jobType = "LibrarySyncJob", status = status == "Processing" ? "Started" : "Completed",
        jobStartTime = DateTime.UtcNow, jsonString = JsonSerializer.Serialize(Queue(library, status), DefaultJsonSerializerOptions.ConfigStandard),
    });

    private static Task Progress(BrowserApp app, int library, IReadOnlyList<LibrarySyncProgressItemDTO> items) =>
        app.SendAsync("progress", "LibraryProgress", new LibrarySyncProgressDTO
        {
            PlexLibraryId = library, Items = items, TimeRemaining = TimeSpan.Zero, Errors = [],
        });

    private static async Task Start(IPage page, int library = 1, string button = REFRESH)
    {
        await page.GetByTestId(button).ClickAsync();
        var admission = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("refresh-mode-incremental-button").ClickAsync(),
            r => r.Request.Method == "POST" && new Uri(r.Url).AbsolutePath == $"/api/PlexLibrary/refresh/{library}");
        admission.Status.ShouldBe(200);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepEveryProgressRowUntilTheJobCompletes(bool tv)
    {
        var app = Setup(tv ? "TvShow" : "Movie");
        var stages = tv ? new[] { (PlexMediaType.TvShow, 100), (PlexMediaType.Season, 50), (PlexMediaType.Episode, 100) }
            : [(PlexMediaType.Movie, 1000)];
        app.Libraries[0].Count = stages[0].Item2;
        if (tv)
        {
            app.Libraries[0].SeasonCount = 50;
app.Libraries[0].EpisodeCount = 100;
        }
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(tv ? "/tvshows/1" : "/movies/1");
            await Start(page);
            await Expect(page.GetByTestId(PROCESSING)).ToHaveCountAsync(0);
            await Publish(app, 1, "Processing");
            await Expect(page.GetByTestId(PROCESSING)).ToBeVisibleAsync();
            await Expect(page.GetByTestId(REFRESH)).ToHaveCountAsync(0);
            for (var stage = 0; stage < stages.Length; stage++)
            for (var step = 1; step <= 10; step++)
            {
                var items = stages.Select((entry, index) => new LibrarySyncProgressItemDTO
                {
                    MediaType = entry.Item1, Total = entry.Item2,
                    Received = index < stage ? entry.Item2 : index == stage ? entry.Item2 * step / 10 : 0,
                    TimeRemaining = TimeSpan.FromSeconds(index < stage ? 0 : 10 - step),
                }).ToArray();
                await Progress(app, 1, items);
                foreach (var item in items)
                    await Expect(page.GetByTestId($"library-media-sync-progress-row-{item.MediaType}-count")).ToContainTextAsync($"{item.Received}/{item.Total}");
                if (tv && stage == 0) await Expect(page.GetByText("Updating database with all new data, please wait")).ToHaveCountAsync(0);
            }
            await Expect(page.GetByTestId(PROCESSING)).ToBeVisibleAsync();
            await Publish(app, 1, "Completed");
            await Expect(page.GetByTestId(PROCESSING)).ToHaveCountAsync(0);
            await Expect(page.GetByTestId(REFRESH)).ToBeVisibleAsync();
        });
    }

    [Test]
    public async Task ShouldKeepQueuedMediaAcrossReloadAndRefreshOnlyAfterSuccessfulRetry()
    {
        var app = Setup(second: true);
        app.Get("/api/PlexLibrary/2/metadata-filter", _ => BrowserApp.Result(_jobs.GetValueOrDefault(2)?.Status == LibrarySyncJobStatus.Completed ? BrowserApp.Filters("nld") : BrowserApp.Filters()));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/2");
            await Expect(page.GetByTestId("poster-table")).ToBeVisibleAsync();
            await page.GetByTestId("change-view-mode-btn").ClickAsync();
            await page.GetByTestId("view-mode-table-btn").ClickAsync();
            await Expect(page.GetByTestId("media-table")).ToBeVisibleAsync();
            await Publish(app, 1, "Processing");
            await Start(page, 2);
            var banner = page.GetByTestId(BANNER);
            await Expect(banner).ToContainTextAsync("Refresh queued");
            await Expect(banner).ToContainTextAsync("Waiting for Library 1 to finish refreshing on Server 1.");
            await Expect(page.GetByTestId("media-table")).ToBeVisibleAsync();
            await Expect(page.GetByTestId(REFRESH)).ToBeDisabledAsync();
            await page.ReloadAsync();
            await Expect(banner).ToBeVisibleAsync();
            var results = page.Locator(".media-overview-results");
            await Expect(results).ToBeVisibleAsync();
            var reads = _mediaReads;
            await Progress(app, 2, [new() { MediaType = PlexMediaType.Movie, Received = 1, Total = 1, TimeRemaining = TimeSpan.Zero }]);
            await Expect(banner).ToBeVisibleAsync();
            await Expect(page.GetByTestId(PROCESSING)).ToHaveCountAsync(0);
            await page.GetByTestId("background-activity-button").ClickAsync();
            await page.GetByTestId("LibrarySyncJobactivity-button").ClickAsync();
            await Expect(page.GetByTestId("sync-server-media-dialog")).ToBeVisibleAsync();
            var label = page.GetByTestId("sync-server-media-dialog-library-status").Filter(new() { HasText = "Library 1" });
            await Expect(label).ToContainTextAsync("Waiting for");
            await Expect(label).Not.ToContainTextAsync("%");
            await Expect(page.GetByTestId("sync-server-media-dialog-library-eta")).ToHaveCountAsync(0);
            await page.GetByTestId("sync-server-media-dialog-hide-btn").ClickAsync();
            await Publish(app, 1, "Completed");
            await Publish(app, 2, "Processing");
            await Expect(page.GetByTestId(PROCESSING)).ToBeVisibleAsync();
            await Publish(app, 2, "Failed");
            var failure = page.GetByTestId("media-overview-library-sync-failed");
            await Expect(failure).ToContainTextAsync("Plex refresh failed");
            await Expect(results).ToBeVisibleAsync();
            _mediaReads.ShouldBe(reads);
            await Start(page, 2, "retry-library-sync-button");
            await Expect(banner).ToBeVisibleAsync();
            await Expect(failure).ToHaveCountAsync(0);
            await page.RunAndWaitForResponseAsync(() => Publish(app, 2, "Completed"), r => r.Url.Contains("/api/PlexMedia?"));
            await Expect(banner).ToHaveCountAsync(0);
            await Expect(page.GetByTestId(REFRESH)).ToBeVisibleAsync();
            await Expect(results).ToBeVisibleAsync();
            await page.GetByTestId("media-overview-filter-btn").Filter(new() { Visible = true }).ClickAsync();
            await page.GetByTestId("media-filter-menu-category-subtitleLanguage").ClickAsync();
            await Expect(page.GetByTestId("media-filter-language-subtitleLanguage-nld")).ToContainTextAsync("Dutch");
            _mediaReads.ShouldBe(reads + 1);
        });
    }

    [Test]
    public async Task ShouldCancelFirstSyncAndRetainTheOtherActiveJob()
    {
        var app = Setup(second: true);
        app.Libraries[1].SyncedAt = null;
        app.Libraries[1].Count = 0;
        app.Media.Clear();
        app.Delete("/api/PlexLibrary/cancel/2", _ =>
        {
            Queue(2, "Cancelled");
            return BrowserApp.Result(null);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/2");
            var unsynced = page.GetByText("The library media data has not yet been synced");
            await Expect(unsynced).ToBeVisibleAsync();
            await Publish(app, 1, "Processing");
            await Start(page, 2);
            await Expect(page.GetByTestId(PANEL)).ToBeVisibleAsync();
            await Expect(unsynced).ToHaveCountAsync(0);
            var reads = _mediaReads;
            var snapshot = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("cancel-queued-library-sync-button").ClickAsync(), app.Url(STATUS));
            var jobs = JsonSerializer.Deserialize<ResultDTO<LibrarySyncJobQueueDTO[]>>(await snapshot.BodyAsync(), DefaultJsonSerializerOptions.ConfigStandard)!.Value!;
            jobs.Single(x => x.PlexLibraryId == 2).Status.ShouldBe(LibrarySyncJobStatus.Cancelled);
            await Publish(app, 2, "Cancelled");
            await Expect(page.GetByTestId(PANEL)).ToHaveCountAsync(0);
            await Expect(unsynced).ToBeVisibleAsync();
            await Expect(page.GetByTestId("background-activity-button-badge")).ToContainTextAsync("1");
            await Publish(app, 1, "Completed");
            await Expect(page.GetByTestId("background-activity-button-badge")).ToHaveCountAsync(0);
            await Expect(unsynced).ToBeVisibleAsync();
            _mediaReads.ShouldBe(reads);
        });
    }

    [Test]
    public async Task ShouldUseEnableResponseWithoutRefetchWhileProcessing()
    {
        var app = Setup();
        var library = app.Libraries[0];
        library.IsEnabled = false;
        app.Get("/api/PlexLibrary/1", _ =>
        {
            library.IsEnabled.ShouldBeFalse();
            return BrowserApp.Result(library);
        });
        app.Put("/api/PlexLibrary/1/set-library-enabled", _ =>
        {
            Queue(1, "Processing");
            library.IsEnabled = true;
            return BrowserApp.Result(library);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/1");
            var disabled = page.GetByTestId("media-overview-disabled-library");
            await Expect(disabled).ToBeVisibleAsync();
            var reads = _reads;
            await disabled.GetByRole(AriaRole.Button, new() { Name = "Enable library" }).ClickAsync();
            await Expect(page.GetByTestId(PROCESSING)).ToBeVisibleAsync();
            await Expect(disabled).ToHaveCountAsync(0);
            _reads.ShouldBeGreaterThan(reads);
        });
    }

    [Test]
    public async Task ShouldKeepDisabledRestrictionsDuringOfflineQueue()
    {
        var app = Setup(offline: true);
        app.Connections[0].LatestConnectionStatus!.IsSuccessful = false;
        app.Libraries[0].IsEnabled = false;
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/1");
            var disabled = page.GetByTestId("media-overview-disabled-library");
            await Expect(disabled).ToBeVisibleAsync();
            await Start(page);
            await Expect(page.GetByTestId(BANNER)).ToContainTextAsync("Refresh queued");
            await Expect(page.GetByTestId(BANNER)).ToContainTextAsync("Waiting for the server to come online.");
            await Expect(disabled).ToBeVisibleAsync();
        });
    }
}
