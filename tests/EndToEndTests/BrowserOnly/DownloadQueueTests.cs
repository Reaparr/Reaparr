using Reaparr.SignalR;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class DownloadQueueTests
{
    private static Task Refresh(BrowserApp app) => app.SendAsync("notifications", "RefreshNotification", "DownloadTasks");
    private static Task Patch(BrowserApp app, long sequence, Guid id, DownloadStatus status, long received = 50, long total = 100) =>
        app.SendAsync("download", "DownloadPatch", new DownloadPatchMessagePackDTO
        {
            ServerId = 1, Sequence = sequence, DeletedIds = [],
            Upserts = [new DownloadPatchEntryMessagePackDTO
            {
                Id = id, ParentId = Guid.Empty, Status = status, Percentage = 100m * received / total,
                DataReceived = received, DataTotal = total, DownloadSpeed = status == DownloadStatus.Downloading ? 1024 : 0, TimeRemaining = 0,
            }],
        });

    private static Task Remove(BrowserApp app, Guid id) => app.SendAsync("download", "DownloadPatch", new DownloadPatchMessagePackDTO
        { ServerId = 1, Sequence = 1, Upserts = [], DeletedIds = [id] });

    private static object Server(int id, params object[] tasks) => new { id, downloadableTasksCount = tasks.Length, downloads = tasks };
    private static object Snapshot(params object[] servers) => new { downloads = servers, patchSequenceByServer = new Dictionary<int, long>() };
    internal static object Queue(params (Guid Id, string Title, string Status, decimal Percentage, long Received, long Total)[] tasks) =>
        Snapshot(Server(1, tasks.Select(x => Progress(x.Id, x.Title, x.Status, x.Percentage, x.Received, x.Total)).ToArray()));

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldShowEmptyQueueOnlyAfterSnapshotRecovers(BrowserSession browser)
    {
        var app = new BrowserApp();
        var reads = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Download", async ctx =>
        {
            if (Interlocked.Increment(ref reads) != 1) return Snapshot();
            await release.Task.WaitAsync(ctx.RequestAborted);
            return BrowserApp.Error(503, "Queue unavailable");
        });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            try
            {
                await Expect(page.GetByTestId("downloads-loading")).ToBeVisibleAsync();
                await Expect(page.GetByTestId("downloads-empty")).ToHaveCountAsync(0);
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId("downloads-load-failed")).ToContainTextAsync("Could not load the download queue.");
            await Expect(page.GetByTestId("downloads-empty")).ToHaveCountAsync(0);
            await page.GetByTestId("downloads-retry").ClickAsync();
            await Expect(page.GetByTestId("downloads-empty")).ToContainTextAsync("There are currently no downloads in progress");
            await Expect(page.GetByTestId("downloads-load-failed")).ToHaveCountAsync(0);
            reads.ShouldBe(2);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRefreshOnceAndReconcileRemoteClearAcrossReload(BrowserSession browser)
    {
        var app = new BrowserApp();
        var removed = Guid.NewGuid();
        var active = Guid.NewGuid();
        var reads = 0;
        var snapshot = Queue((removed, "Done", "Completed", 100, 100, 100), (active, "Active", "Queued", 0, 0, 100));
        app.Get("/api/Download", _ => { Interlocked.Increment(ref reads); return BrowserApp.Result(snapshot); });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var status = page.GetByTestId($"column-status-{active}");
            await Expect(page.GetByTestId($"column-status-{removed}")).ToHaveTextAsync("Completed");
            await Expect(status).ToHaveTextAsync("Queued");
            snapshot = Queue((active, "Active", "Paused", 10, 10, 100));
            await Refresh(app);
            await Expect(status).ToHaveTextAsync("Paused");
            await Expect(page.GetByTestId($"column-title-{removed}")).ToHaveCountAsync(0);
            reads.ShouldBe(2);
            await page.ReloadAsync();
            await Expect(status).ToHaveTextAsync("Paused");
            await Expect(page.GetByTestId($"column-title-{removed}")).ToHaveCountAsync(0);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldShowStorageErrorStartAndRestartAsDistinctActions(BrowserSession browser)
    {
        var app = new BrowserApp();
        var id = Guid.NewGuid();
        var status = "StorageError";
        app.Get("/api/Download", _ => BrowserApp.Result(Queue((id, "Storage movie", status, status == "Queued" ? 0 : 50, status == "Queued" ? 0 : 50, 100))));
        app.Put($"/api/Download/start/{id}", _ => { status = "Downloading"; return BrowserApp.Result(null); });
        app.Put($"/api/Download/restart/{id}", _ => { status = "Queued"; return BrowserApp.Result(null); });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var start = page.GetByTestId($"column-actions-start-{id}");
            var restart = page.GetByTestId($"column-actions-restart-{id}");
            var label = page.GetByTestId($"column-status-{id}");
            var percent = page.GetByTestId($"column-percentage-{id}");
            await Expect(label).ToHaveTextAsync("Storage Error");
            await Expect(percent).ToHaveTextAsync("50%");
            await Expect(start).ToHaveAttributeAsync("aria-label", "Start: Storage movie");
            await Expect(restart).ToHaveAttributeAsync("aria-label", "Restart: Storage movie");
            await page.RunAndWaitForResponseAsync(() => start.ClickAsync(), app.Url($"/api/Download/start/{id}"));
            await Refresh(app);
            await Expect(label).ToHaveTextAsync("Downloading");
            await Expect(percent).ToHaveTextAsync("50%");
            status = "StorageError";
            await Refresh(app);
            await page.RunAndWaitForResponseAsync(() => restart.ClickAsync(), app.Url($"/api/Download/restart/{id}"));
            await Refresh(app);
            await Expect(label).ToHaveTextAsync("Queued");
            await Expect(percent).ToHaveTextAsync("0%");
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldNavigateFromSourcedDownloadAndKeepUnavailableSourcePlain(BrowserSession browser)
    {
        var app = new BrowserApp();
        var sourcedId = Guid.Parse("60606060-6060-4060-8060-606060606060");
        var missingId = Guid.Parse("70707070-7070-4070-8070-707070707070");
        var libraryId = app.Libraries[0].Id;
        var movie = BrowserApp.Item(84, "Movie", "Exact download source", libraryId);
        app.Get("/api/Download", _ => BrowserApp.Result(new
        {
            downloads = new[] { new { id = 1, downloadableTasksCount = 2, downloads = new[]
            {
                Progress(sourcedId, "Exact download source", "Downloading", 20, 20, 100, 84, libraryId),
                Progress(missingId, "Missing source", "Queued", 0, 0, 100),
            } } },
            patchSequenceByServer = new Dictionary<int, long>(),
        }));
        app.Media.Add(movie);
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var title = page.GetByTestId($"column-title-{sourcedId}");
            await Expect(title).ToHaveAttributeAsync("href", "/movies/1/details/84");
            await title.ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url("/movies/1/details/84"));
            await Expect(page.Locator("body")).ToContainTextAsync("Exact download source");
            await page.GoBackAsync();
            var plain = page.GetByTestId($"column-title-{missingId}");
            await Expect(plain).ToHaveJSPropertyAsync("tagName", "SPAN");
            await plain.ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url("/downloads"));
            await Expect(page.Locator(".q-notification")).ToHaveCountAsync(0);
            await title.ClickAsync();
            await page.Locator("button[aria-label='Back']:visible").First.ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url("/downloads"));
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRecoverQueueOnRealHubReconnectAndKeepNewerPatch(BrowserSession browser)
    {
        var app = new BrowserApp();
        var id = Guid.Parse("80808080-8080-4080-8080-808080808080");
        var removed = Guid.NewGuid();
        var snapshot = Queue((id, "Reconnect movie", "Stopped", 0, 0, 100), (removed, "Missed removal", "Stopped", 0, 0, 100));
        var reads = 0;
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Download", async ctx =>
        {
            var response = snapshot;
            if (Interlocked.Increment(ref reads) == 2)
            {
                held.TrySetResult();
                await release.Task.WaitAsync(ctx.RequestAborted);
            }
            return response;
        });
        app.Delete("/api/Download/clear/1", _ => { snapshot = Snapshot(); return BrowserApp.Result(new { count = 1 }); });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var status = page.GetByTestId($"column-status-{id}");
            await Expect(status).ToHaveTextAsync("Stopped");
            await Expect(page.GetByTestId($"column-title-{removed}")).ToBeVisibleAsync();
            await Patch(app, 99, id, DownloadStatus.Downloading, 75);
            await Expect(status).ToHaveTextAsync("Downloading");
            snapshot = Queue((id, "Reconnect movie", "Paused", 50, 50, 100));
            try
            {
                await app.DisconnectAsync("download");
                await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Patch(app, 1, id, DownloadStatus.Completed, 100);
                await Expect(status).ToHaveTextAsync("Completed");
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId($"column-title-{removed}")).ToHaveCountAsync(0);
            await Expect(status).ToHaveTextAsync("Completed");
            reads.ShouldBe(2);
            await page.GetByTestId("clear-completed-by-server-button").ClickAsync();
            await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToHaveCountAsync(0);
            await Refresh(app);
            await Expect(page.GetByTestId("downloads-empty")).ToBeVisibleAsync();
            await page.ReloadAsync();
            await Expect(page.GetByTestId("downloads-empty")).ToBeVisibleAsync();
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldNavigateMobileEpisodeToContainingShow(BrowserSession browser)
    {
        var app = new BrowserApp(mediaType: "TvShow");
        var showId = Guid.Parse("c3c3c3c3-c3c3-43c3-83c3-c3c3c3c3c3c3");
        var seasonId = Guid.Parse("d4d4d4d4-d4d4-44d4-84d4-d4d4d4d4d4d4");
        var episodeId = Guid.Parse("e5e5e5e5-e5e5-45e5-85e5-e5e5e5e5e5e5");
        var library = app.Libraries[0].Id;
        var show = BrowserApp.Item(84, "TvShow", "Original source show", library);
        var episode = Progress(episodeId, "Long episode title wraps across mobile card", "Completed", 100, 100, 100, 84, library, "Episode");
        var season = new { id = seasonId, title = "Season 1", mediaType = "Season", status = "Completed", percentage = 100, dataReceived = 100, dataTotal = 100, downloadSpeed = 0, timeRemaining = 0, mediaId = 84, plexLibraryId = library, children = new[] { episode } };
        var series = new { id = showId, title = show.Title, mediaType = "TvShow", status = "Downloading", percentage = 10, dataReceived = 10, dataTotal = 100, downloadSpeed = 0, timeRemaining = 0, mediaId = 84, plexLibraryId = library, children = new[] { season } };
        app.Get("/api/Download", _ => BrowserApp.Result(Snapshot(Server(1, series))));
        app.Media.Add(show);
        await app.RunAsync(browser, async page =>
        {
            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync(app.Url("/downloads"));
            foreach (var id in new[] { showId, seasonId, episodeId })
                (await page.GetByTestId($"column-title-{id}").EvaluateAsync<bool>("el => el.getBoundingClientRect().width > el.closest('article').clientWidth * 0.75")).ShouldBeTrue();
            await Expect(page.GetByTestId($"column-status-{showId}")).ToHaveTextAsync("Downloading");
            await Expect(page.GetByTestId($"column-status-{episodeId}")).ToHaveTextAsync("Completed");
            var title = page.GetByTestId($"column-title-{episodeId}");
            await Expect(title).ToBeVisibleAsync();
            await title.ClickAsync();
            await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/tvshows/1/details/84$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await Expect(page.Locator("body")).ToContainTextAsync("Original source show");
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRetryResumeAcrossServersWithoutStartingPausedFiles(BrowserSession browser)
    {
        var app = new BrowserApp(servers: 3);
        var server = app.Servers[0];
        app.Servers[0].Name = "Living room media server";
        app.Servers[0].IsDownloadsPausedByUser = true;
        app.Servers[1].IsDownloadsPausedByUser = true;
        app.Servers[2].IsDownloadsPausedByUser = true;
        app.Servers[2].IsEnabled = false;
        var id = Guid.Parse("f6f6f6f6-f6f6-46f6-86f6-f6f6f6f6f6f6");
        var snapshot = Snapshot(Server(1, Progress(id, "Paused file", "Paused", 0, 0, 100)),
            Server(2, Progress(Guid.NewGuid(), "Other", "Paused", 0, 0, 100)), Server(3, Progress(Guid.NewGuid(), "Disabled", "Paused", 0, 0, 100)));
        var attempts = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Download", _ => BrowserApp.Result(snapshot));
        app.Put("/api/PlexServer/server/resume/1", async ctx =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                await release.Task.WaitAsync(ctx.RequestAborted);
                return BrowserApp.Error(500, "Resume failed");
            }
            server.IsDownloadsPausedByUser = false;
            return null;
        });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var resume = page.GetByTestId("resume-server-1");
            var other = page.GetByTestId("resume-server-2");
            await Expect(resume).ToHaveAttributeAsync("aria-label", "Resume Living room media server");
            await Expect(page.Locator(".download-server-header").Filter(new() { HasText = "Server 3" })).ToContainTextAsync("Paused");
            await Expect(page.GetByTestId("resume-server-3")).ToHaveCountAsync(0);
            try
            {
                await resume.ClickAsync();
                await Expect(resume).ToBeDisabledAsync();
                await Expect(other).ToBeEnabledAsync();
            }
            finally { release.TrySetResult(); }
            await Expect(page.Locator(".q-notification")).ToContainTextAsync("Could not confirm that downloads resumed on Living room media server");
            await Expect(page.GetByTestId($"column-status-{id}")).ToHaveTextAsync("Paused");
            await page.SetViewportSizeAsync(390, 844);
            await Expect(page.GetByTestId("download-mobile-list").First).ToBeVisibleAsync();
            await resume.ClickAsync();
            await Expect(resume).ToHaveCountAsync(0);
            await Expect(other).ToBeEnabledAsync();
            await Expect(page.GetByTestId($"column-status-{id}")).ToHaveTextAsync("Paused");
            await page.ReloadAsync();
            await Expect(other).ToBeVisibleAsync();
            await Expect(resume).ToHaveCountAsync(0);
            await Expect(page.GetByTestId($"column-status-{id}")).ToHaveTextAsync("Paused");
            attempts.ShouldBe(2);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldExplainRejectedStartThenAllowManualRetryAfterResume(BrowserSession browser)
    {
        var app = new BrowserApp();
        app.Settings.DebugSettings.MaskServerNames = true;
        var server = app.Servers[0];
        server.IsDownloadsPausedByUser = true;
        var id = Guid.NewGuid();
        var starts = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Download", _ => BrowserApp.Result(Queue((id, "Paused file", "Paused", 0, 0, 100))));
        app.Put($"/api/Download/start/{id}", async ctx =>
        {
            Interlocked.Increment(ref starts);
            if (!server.IsDownloadsPausedByUser) return null;
            await release.Task.WaitAsync(ctx.RequestAborted);
            return BrowserApp.Error(400, "Paused");
        });
        app.Put("/api/PlexServer/server/resume/1", _ => { server.IsDownloadsPausedByUser = false; return BrowserApp.Result(null); });
        await app.RunAsync(browser, async page =>
        {
            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync("/downloads");
            var start = page.GetByTestId($"column-actions-start-{id}");
            var stop = page.GetByTestId($"column-actions-stop-{id}");
            await Expect(page.Locator(".download-server-header__name .title")).ToHaveTextAsync("**MASKED**");
            try
            {
                await start.ClickAsync();
                await Expect(start.Locator(".q-spinner")).ToBeVisibleAsync();
                await Expect(stop).ToBeDisabledAsync();
            }
            finally { release.TrySetResult(); }
            await Expect(page.Locator(".q-notification")).ToContainTextAsync("Downloads are paused on **MASKED**. Resume downloads");
            await Expect(page.Locator(".q-notification")).Not.ToContainTextAsync("Server 1");
            await Expect(stop).ToBeEnabledAsync();
            await page.GetByTestId("resume-server-1").ClickAsync();
            await Expect(page.GetByTestId("resume-server-1")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId($"column-status-{id}")).ToHaveTextAsync("Paused");
            starts.ShouldBe(1);
            var response = await page.RunAndWaitForResponseAsync(() => start.ClickAsync(), app.Url($"/api/Download/start/{id}"));
            response.Status.ShouldBe(200);
            await Patch(app, 1, id, DownloadStatus.Downloading, 20);
            await Expect(page.GetByTestId($"column-status-{id}")).ToHaveTextAsync("Downloading");
            await Expect(page.GetByText("Could not confirm the change")).ToHaveCountAsync(0);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRemoveEmptyTvBranchWhenLastFileIsDeleted(BrowserSession browser)
    {
        var app = new BrowserApp(mediaType: "TvShow");
        var showId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var retainedId = Guid.NewGuid();
        var file = Progress(fileId, "Episode.mkv", "Queued", 0, 0, 100, mediaType: "Episode");
        var episode = Progress(Guid.NewGuid(), "Episode", "Queued", 0, 0, 100, mediaType: "Episode", children: [file]);
        var season = Progress(Guid.NewGuid(), "Season", "Queued", 0, 0, 100, mediaType: "Season", children: [episode]);
        var show = Progress(showId, "Removed show", "Queued", 0, 0, 100, mediaType: "TvShow", children: [season]);
        var retained = Progress(retainedId, "Retained show", "Paused", 0, 0, 100, mediaType: "TvShow");
        var snapshot = Snapshot(Server(1, show, retained));
        app.Get("/api/Download", _ => BrowserApp.Result(snapshot));
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var removed = page.GetByTestId($"column-title-{showId}");
            var other = page.GetByTestId($"column-title-{retainedId}");
            await Expect(removed).ToHaveTextAsync("Removed show");
            await Expect(other).ToHaveTextAsync("Retained show");
            snapshot = Snapshot(Server(1, retained));
            await Remove(app, fileId);
            await Expect(removed).ToHaveCountAsync(0);
            await Expect(other).ToBeVisibleAsync();
            await page.ReloadAsync();
            await Expect(other).ToBeVisibleAsync();
            await Expect(removed).ToHaveCountAsync(0);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldKeepSnapshotAheadOfLatePatchesAndAcceptNewerOnes(BrowserSession browser)
    {
        var app = new BrowserApp();
        var id = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        app.Get("/api/Download", async ctx =>
        {
            if (Interlocked.Increment(ref reads) == 1) return Queue((id, "Movie", "Queued", 0, 0, 100));
            held.TrySetResult();
            await release.Task.WaitAsync(ctx.RequestAborted);
            return new { downloads = new[] { Server(1, Progress(id, "Movie", "Completed", 100, 100, 100),
                Progress(otherId, "Other movie", "Queued", 0, 0, 100)) },
                patchSequenceByServer = new Dictionary<int, long> { [1] = 10 } };
        });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            var status = page.GetByTestId($"column-status-{id}");
            await Expect(status).ToHaveTextAsync("Queued");
            try
            {
                await Refresh(app);
                await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Patch(app, 10, id, DownloadStatus.Downloading);
                await Expect(status).ToHaveTextAsync("Downloading");
            }
            finally { release.TrySetResult(); }
            await Expect(status).ToHaveTextAsync("Completed");
            var otherStatus = page.GetByTestId($"column-status-{otherId}");
            await Expect(otherStatus).ToHaveTextAsync("Queued");
            await Patch(app, 10, id, DownloadStatus.Paused);
            await Patch(app, 11, otherId, DownloadStatus.Downloading);
            await Expect(otherStatus).ToHaveTextAsync("Downloading");
            await Expect(page.GetByTestId($"column-actions-clear-{id}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-actions-restart-{id}")).ToBeVisibleAsync();
            await Expect(status).ToHaveTextAsync("Completed");
            await Patch(app, 12, id, DownloadStatus.Downloading);
            await Expect(status).ToHaveTextAsync("Downloading");
            await Expect(page.GetByTestId($"column-actions-pause-{id}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-actions-stop-{id}")).ToBeVisibleAsync();
            reads.ShouldBe(2);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldKeepCollapsedQueueTotalsAndEtaLiveOnDesktopAndMobile(BrowserSession browser)
    {
        var app = new BrowserApp();
        var active = Guid.NewGuid();
        var done = Guid.NewGuid();
        var snapshot = Snapshot(Server(1,
            Progress(active, "Active", "Downloading", 91, 20_000_000_000, 22_000_000_000, speed: 10_000_000, seconds: 200),
            Progress(Guid.NewGuid(), "Waiting", "Queued", 0, 0, 58_000_000_000),
            Progress(done, "Done", "Completed", 100, 20_000_000_000, 20_000_000_000)));
        app.Get("/api/Download", _ => BrowserApp.Result(snapshot));
        await app.RunAsync(browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/downloads");
            var summary = page.GetByTestId("server-queue-summary-1");
            await Expect(summary).ToBeVisibleAsync();
            (await summary.EvaluateAsync<bool>("""
                el => {
                    const header = el.closest('.download-server-header');
                    const bounds = header.getBoundingClientRect();
                    const name = header.querySelector('.download-server-header__name').getBoundingClientRect();
                    const progress = el.getBoundingClientRect();
                    const buttons = header.querySelector('.server-download-status__buttons').getBoundingClientRect();
                    return Math.abs(name.left - bounds.left) <= 1 && name.right <= buttons.left
                        && Math.abs(progress.left - bounds.left) <= 1 && progress.right <= bounds.right + 1
                        && progress.top >= Math.max(name.bottom, buttons.bottom) && progress.bottom <= bounds.bottom + 1;
                }
                """)).ShouldBeTrue();
            await page.GetByTestId($"tree-select-{active}").ClickAsync();
            await page.GetByTestId("toggle-download-table-button").ClickAsync();
            await Expect(summary).ToContainTextAsync("40 GB / 100 GB");
            await Expect(summary).ToContainTextAsync("ETA ~1h 40m");
            await Remove(app, done);
            await Expect(summary).ToContainTextAsync("20 GB / 80 GB");
            await Expect(summary).ToContainTextAsync("ETA ~1h 40m");
            await page.SetViewportSizeAsync(375, 750);
            await Patch(app, 2, active, DownloadStatus.Paused, 21_000_000_000, 22_000_000_000);
            await Expect(summary).ToContainTextAsync("21 GB / 80 GB downloaded");
            await Expect(summary).ToContainTextAsync("ETA ~1h 38m if resumed");
            await page.WaitForFunctionAsync("""
                el => {
                    const bounds = el.getBoundingClientRect();
                    return innerWidth === 375 && bounds.width > 0 && bounds.left >= 0 && bounds.right <= innerWidth;
                }
                """, await summary.ElementHandleAsync());
            await Expect(page.GetByTestId("download-mobile-list")).ToBeHiddenAsync();
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRenderEachTaskFromQueuedThroughCompleted(BrowserSession browser)
    {
        var app = new BrowserApp();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var snapshot = Snapshot(Server(1, ids.Select(id => Progress(id, $"Movie {id}", "Stopped", 0, 0, 1000)).ToArray()));
        app.Get("/api/Download", _ => BrowserApp.Result(snapshot));
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            await Expect(page.GetByTestId($"column-status-{ids[0]}")).ToHaveTextAsync("Stopped");
            foreach (var id in ids)
            {
                ILocator Column(string name) => page.GetByTestId($"column-{name}-{id}");
                for (var step = 0; step <= 10; step++)
                {
                    var status = step switch { 0 => DownloadStatus.Queued, 10 => DownloadStatus.Completed, _ => DownloadStatus.Downloading };
                    await app.SendAsync("download", "ServerDownloadProgress", new ServerDownloadProgressMessagePackDTO
                    {
                        Id = 1, DownloadableTasksCount = ids.Length,
                        Downloads = [new DownloadProgressMessagePackDTO
                        {
                            Id = id, Title = $"Movie {id}", MediaType = PlexMediaType.Movie, Status = status, Percentage = step * 10,
                            DataReceived = step * 100, DataTotal = 1000, DownloadSpeed = step == 0 ? 0 : 100,
                            TimeRemaining = step == 0 ? 0 : 10 - step, Children = [],
                        }],
                    });
                    await Task.WhenAll(
                        Expect(Column("status")).ToHaveTextAsync(status.ToString()),
                        Expect(Column("percentage")).ToHaveTextAsync($"{step * 10}%"),
                        Expect(Column("dataReceived")).ToHaveTextAsync(step switch { 0 => "-", 10 => "1 kB", _ => $"{step * 100} B" }),
                        Expect(Column("dataTotal")).ToHaveTextAsync("1 kB"),
                        Expect(Column("downloadSpeed")).ToHaveTextAsync(step == 0 ? "-" : "100 B/s"),
                        Expect(Column("timeRemaining")).ToHaveTextAsync(step is 0 or 10 ? "-" : $"00:{10 - step:D2}"),
                        Expect(Column("actions-details")).ToBeVisibleAsync());
                    if (step == 0) continue;
                    await Expect(Column(step == 10 ? "actions-clear" : "actions-pause")).ToBeVisibleAsync();
                    await Expect(Column(step == 10 ? "actions-restart" : "actions-stop")).ToBeVisibleAsync();
                }
            }
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldDeleteOnlySelectedLeavesOnEachServerAcrossLayoutChanges(BrowserSession browser)
    {
        var app = new BrowserApp(servers: 2);
        var parent = Guid.NewGuid();
        var active = Guid.NewGuid();
        var retained = Guid.NewGuid();
        var completed = Guid.NewGuid();
        var other = Guid.NewGuid();
        var keep = Progress(retained, "Retained", "Paused", 25, 25, 100);
        object Parent(params object[] children) => Progress(parent, "Parent", "Downloading", 50, 50, 100, children: children);
        var first = Server(1, Parent(Progress(active, "Active", "Downloading", 50, 50, 100), keep), Progress(completed, "Completed", "Completed", 100, 100, 100));
        var second = Server(2, Progress(other, "Other server", "Completed", 100, 100, 100));
        var attempts = 0;
        app.Get("/api/Download", _ => BrowserApp.Result(Snapshot(first, second)));
        app.Delete("/api/Download/delete", async ctx =>
        {
            var ids = (await ctx.Request.ReadFromJsonAsync<Guid[]>()).ShouldNotBeNull();
            var attempt = Interlocked.Increment(ref attempts);
            ids.ShouldBe(attempt == 3 ? [other] : new[] { active, completed });
            if (attempt == 1) return BrowserApp.Error(503, "Delete unavailable");
            if (attempt == 2) first = Server(1, Parent(keep));
            else second = Server(2);
            return null;
        });
        await app.RunAsync(browser, async page =>
        {
            await page.GotoAsync("/downloads");
            ILocator Select(Guid id) => page.GetByTestId($"tree-select-{id}");
            var actions = page.GetByTestId("delete-selected-downloads");
            var button = page.Locator(".downloads-table").Filter(new() { Has = Select(parent) }).GetByTestId("delete-selected-downloads");
            var dialog = page.GetByTestId("confirmation-dialog");
            var confirm = page.GetByTestId("confirmation-dialog-confirmation-button");
            async Task CheckPosition()
            {
                await Expect(button).ToBeVisibleAsync();
                await page.WaitForFunctionAsync("""
                    el => {
                        const header = el.closest('.download-server-header');
                        const h = header.getBoundingClientRect(), b = el.getBoundingClientRect();
                        const status = header.querySelector('.server-download-status').getBoundingClientRect();
                        return b.width > 0 && b.height > 0 && Math.abs(b.left - h.left) <= 1 && b.right <= h.right + 1
                            && b.top >= h.top - 1 && b.bottom <= status.top && b.left >= 0 && b.right <= innerWidth;
                    }
                    """, await button.ElementHandleAsync());
            }
            await Expect(Select(parent)).ToBeVisibleAsync();
            await Expect(actions).ToHaveCountAsync(0);
            await Select(parent).ClickAsync();
            await CheckPosition();
            await Select(parent).ClickAsync();
            await Expect(actions).ToHaveCountAsync(0);
            await Select(parent).ClickAsync();
            await page.GetByTestId($"column-title-{parent}").Locator("xpath=ancestor::tr").Locator("button[data-pc-group-section='rowactionbutton']").ClickAsync();
            await Select(retained).ClickAsync();
            await Select(completed).ClickAsync();
            await Expect(Select(parent)).ToHaveAttributeAsync("aria-checked", "mixed");
            await Select(other).ClickAsync();
            await Expect(actions).ToHaveCountAsync(2);
            await CheckPosition();
            await button.ClickAsync();
            await Expect(dialog).ToContainTextAsync("Delete 2 download tasks?");
            await page.GetByTestId("confirmation-dialog-cancel-button").ClickAsync();
            await Expect(dialog).ToHaveCountAsync(0);
            attempts.ShouldBe(0);
            await page.SetViewportSizeAsync(390, 844);
            await Expect(page.GetByTestId("download-mobile-list").First).ToBeVisibleAsync();
            await Expect(Select(retained)).ToHaveAttributeAsync("aria-checked", "false");
            await CheckPosition();
            await button.ClickAsync();
            var url = app.Url("/api/Download/delete");
            (await page.RunAndWaitForResponseAsync(() => confirm.ClickAsync(), url)).Status.ShouldBe(503);
            await Expect(dialog).ToContainTextAsync("Delete 2 download tasks?");
            await Expect(confirm).ToBeEnabledAsync();
            (await page.RunAndWaitForResponseAsync(() => confirm.ClickAsync(), url)).Status.ShouldBe(200);
            await Expect(dialog).ToHaveCountAsync(0);
            await Expect(actions).ToHaveCountAsync(1);
            await Expect(page.GetByTestId($"column-title-{active}")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId($"column-title-{completed}")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId($"column-title-{retained}")).ToBeVisibleAsync();
            await Expect(Select(other)).ToHaveAttributeAsync("aria-checked", "true");
            await actions.ClickAsync();
            await Expect(dialog).ToContainTextAsync("Delete 1 download task?");
            (await page.RunAndWaitForResponseAsync(() => confirm.ClickAsync(), url)).Status.ShouldBe(200);
            await Expect(page.GetByTestId($"column-title-{other}")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId($"column-title-{retained}")).ToBeVisibleAsync();
            await Expect(actions).ToHaveCountAsync(0);
            attempts.ShouldBe(3);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRetainFailedClearAndDeleteUntilRetried(BrowserSession browser)
    {
        var app = new BrowserApp();
        app.Settings.DebugSettings.MaskServerNames = true;
        app.Settings.DebugSettings.AliasServerNames = true;
        var completed = Guid.NewGuid();
        var stopped = Guid.NewGuid();
        var snapshot = Queue((completed, "Done", "Completed", 100, 100, 100), (stopped, "Retained movie", "Stopped", 0, 0, 100));
        var clears = 0;
        var deletes = 0;
        app.Get("/api/Download", _ => BrowserApp.Result(snapshot));
        app.Delete("/api/Download/clear/1", _ =>
        {
            if (++clears == 1) return Task.FromResult<object?>(BrowserApp.Error(503, "Clear unavailable"));
            snapshot = Queue((stopped, "Retained movie", "Stopped", 0, 0, 100));
            return BrowserApp.Result(new { count = 1 });
        });
        app.Delete("/api/Download/delete", async ctx =>
        {
            (await ctx.Request.ReadFromJsonAsync<Guid[]>()).ShouldBe([stopped]);
            if (++deletes == 1) return BrowserApp.Error(503, "Delete unavailable");
            snapshot = Snapshot();
            return null;
        });
        await app.RunAsync(browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/downloads");
            var done = page.GetByTestId($"column-title-{completed}");
            var kept = page.GetByTestId($"column-title-{stopped}");
            var confirm = page.GetByTestId("confirmation-dialog-confirmation-button");
            await Expect(page.GetByTestId($"column-status-{completed}")).ToHaveTextAsync("Completed");
            await page.GetByTestId("clear-completed-by-server-button").ClickAsync();
            await confirm.ClickAsync();
            var alias = (await page.Locator(".download-server-header__name .title").InnerTextAsync()).Trim();
            alias.ShouldNotBeOneOf("", "**MASKED**", "Server 1");
            var notification = page.Locator(".q-notification").Filter(new() { HasText = $"Could not confirm that completed downloads were cleared on {alias}." });
            await Expect(notification).ToBeVisibleAsync();
            await Expect(notification).Not.ToContainTextAsync("Server 1");
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(done).ToBeVisibleAsync();
            await Expect(confirm).ToBeEnabledAsync();
            await confirm.ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToHaveCountAsync(0);
            await Expect(done).ToHaveCountAsync(0);
            await Expect(kept).ToHaveTextAsync("Retained movie");
            var delete = page.GetByTestId($"column-actions-delete-{stopped}");
            await delete.ClickAsync();
            await Expect(page.Locator(".q-notification").Filter(new() { HasText = "Could not confirm the change to “Retained movie”" })).ToBeVisibleAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(kept).ToBeVisibleAsync();
            await Expect(delete).ToBeEnabledAsync();
            await delete.ClickAsync();
            await Expect(kept).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("downloads-empty")).ToBeVisibleAsync();
            await Expect(done).ToHaveCountAsync(0);
            await Expect(kept).ToHaveCountAsync(0);
            clears.ShouldBe(2);
            deletes.ShouldBe(2);
        });
    }

    internal static object Progress(Guid id, string title, string status, decimal percentage, long received, long total, int? mediaId = null, int? libraryId = null, string mediaType = "Movie", object[]? children = null, long speed = 1024, int seconds = 4) => new
    {
        id, title, mediaType, status, percentage, dataReceived = received, dataTotal = total,
        downloadSpeed = status == "Downloading" ? speed : 0, timeRemaining = status == "Downloading" ? seconds : 0,
        mediaId, plexLibraryId = libraryId, children = children ?? [],
    };
}
