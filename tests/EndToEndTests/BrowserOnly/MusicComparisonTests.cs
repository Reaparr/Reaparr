using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class MusicComparisonTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private readonly BrowserApp _app = new(2, "MusicArtist");
    private readonly BrowserMedia _artist = BrowserApp.Item(100, "MusicArtist", "Synth comparison artist");
    private int _details;
    private int Source => _app.Servers[0].Owned ? 2 : 1;

    public MusicComparisonTests()
    {
        _app.Servers[1].Owned = true;
_artist.ComparisonId = 5;
_artist.ChildCount = 3;
_artist.GrandChildCount = 4;
_artist.Children =
[
    Album(110, "Partial album", 5, Track(111, 110, "Owned track", 1), Track(112, 110, "Missing track", 3)),
    Album(120, "Missing album", 3, Track(121, 120, "Missing album track", 3)),
    Album(130, "Owned album", 1, Track(131, 130, "Other owned track", 1)),
];
        _app.Media.Add(_artist);
        _app.Get("/api/PlexLibrary/1/metadata-filter", _ => BrowserApp.Result(new
        {
            countries = Array.Empty<object>(), genres = Array.Empty<object>(), roles = Array.Empty<object>(), qualities = Array.Empty<object>(),
            audioLanguages = new[] { "eng" }, subtitleLanguages = Array.Empty<string>(), lyricsLanguages = new[] { "nld", "und" },
        }));
        _app.Get("/api/PlexMedia", ctx =>
        {
            var query = ctx.Request.Query;
            query["mediaType"].ToString().ShouldBe("MusicArtist");
            foreach (var key in new[] { "qualityId", "lyricsLanguage", "subtitleLanguage" }) query.ContainsKey(key).ShouldBeFalse();
            query["comparisonState"].ToString().ShouldBeOneOf("", "Partial");
            return BrowserApp.Result(BrowserApp.Stats(_app.Media));
        });
        _app.Get("/api/PlexMedia/comparison-details/100", ctx =>
        {
            ctx.Request.Query["type"].ToString().ShouldBe("MusicArtist");
            _details++;
            return BrowserApp.Result(Details());
        });
        _app.Post("/api/Download/preview", async ctx =>
        {
            var payload = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            payload.Deserialize<DownloadPreviewRequest>(JsonSerializerOptions.Web)!.CustomDestinationFolderPath.ShouldBeEmpty();
            payload.Deserialize<DownloadSelections>(JsonSerializerOptions.Web)!.ShouldMatch([new DownloadMediaDTO
            {
                Type = PlexMediaType.MusicTrack, MediaIds = [112], PlexServerId = Source, PlexLibraryId = Source,
                Qualities = [], SelectionKind = null, KeepCompletedInDownloadFolder = false,
            }]);
            return new { previews = new[] { new { key = "112", title = "Missing track", type = "MusicTrack", size = 2048,
                children = Array.Empty<object>(), qualities = Array.Empty<object>() } }, totalSize = 2048, expanded = new { } };
        });
    }

    private static BrowserMedia Album(int id, string title, int state, params BrowserMedia[] tracks)
    {
        var album = BrowserApp.Item(id, "MusicAlbum", title);
        album.ComparisonId = state;
album.ParentId = 100;
album.Children = [.. tracks];
        return album;
    }

    private static BrowserMedia Track(int id, int album, string title, int state)
    {
        var track = BrowserApp.Item(id, "MusicTrack", title);
        track.ComparisonId = state;
track.ParentId = album;
        return track;
    }

    private object Details(string album = "Partial album")
    {
        object Row(BrowserMedia item) => new
        {
            plexMediaId = item.Id, plexServerId = Source, plexLibraryId = Source, type = item.Type,
            title = item.Id == 110 ? album : item.Title,
            state = ((PlexMediaComparisonState)item.ComparisonId).ToString(),
            ownedQuality = "None", remoteQuality = "None", ownedAudioQuality = "Unknown", remoteAudioQuality = "Unknown",
            children = item.Children.Select(Row),
        };
        return new { plexMediaId = 100, type = "MusicArtist", state = "Partial", rows = _artist.Children.Select(Row) };
    }

    private static ILocator Filter(IPage page) => page.GetByTestId("media-overview-filter-btn").Filter(new() { Visible = true });
    private static ILocator FindRow(IPage page, string title) => page.Locator("[data-cy^='media-comparison-details-title-']").Filter(new() { HasText = title }).Locator("xpath=ancestor::tr");
    private static Task Expand(IPage page) => FindRow(page, "Partial album").Locator("button[data-pc-group-section='rowactionbutton']").ClickAsync();
    private static async Task Preview(IPage page)
    {
        var dialog = page.GetByTestId("download-confirmation-dialog");
        await Expect(dialog).ToContainTextAsync("Missing track");
        await Expect(dialog).ToContainTextAsync("/media/Music");
        await Expect(dialog.Locator("[data-cy^='column-qualities-']")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task ShouldFilterMusicAudioLanguageAndClearSelection()
    {
        await _app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/music/1");
            await Filter(page).ClickAsync();
            await Expect(page.GetByTestId("media-filter-menu-category-audioLanguage")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("media-filter-menu-category-subtitleLanguage")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("media-filter-menu-category-lyricsLanguage")).ToHaveCountAsync(0);
            await page.GetByTestId("media-filter-menu-category-audioLanguage").ClickAsync();
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId("media-filter-language-audioLanguage-eng").ClickAsync(),
                r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("audioLanguage=eng"));
            await Expect(page.GetByTestId("media-filter-chip-audioLanguage").Filter(new() { Visible = true })).ToContainTextAsync("English");
            var englishFilter = new System.Text.RegularExpressions.Regex(@"[?&]audioLanguage=eng(?:&|$)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            await Expect(page).ToHaveURLAsync(englishFilter);
            await Expect(page.Locator(".media-filter-menu-list")).ToHaveCountAsync(0);
            await Filter(page).ClickAsync();
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId("media-filter-menu-all").ClickAsync(),
                r => r.Url.Contains("/api/PlexMedia?") && !r.Url.Contains("audioLanguage"));
            await Expect(page).Not.ToHaveURLAsync(englishFilter);
            await Expect(page.GetByTestId("media-filter-chip-audioLanguage")).ToHaveCountAsync(0);
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldUseTheRemoteSourceForMissingMusicLeaves(bool owned)
    {
        _app.Servers[0].Owned = owned;
_app.Servers[1].Owned = !owned;
        await _app.RunAsync(Browser, async page =>
        {
            if (owned) await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/music/1");
            await Filter(page).ClickAsync();
            await page.GetByTestId("media-filter-menu-category-comparisonState").ClickAsync();
            await Expect(page.GetByTestId("comparison-filter-option-Partial")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("comparison-filter-option-HigherQuality")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("comparison-filter-option-PartialAndHigherQuality")).ToHaveCountAsync(0);
            var chip = page.GetByTestId("comparison-chip-Partial");
            if (owned)
            {
                await Expect(page.GetByTestId("comparison-filter-option-Missing")).ToHaveCountAsync(0);
                await page.Keyboard.PressAsync("Escape");
                var box = (await chip.BoundingBoxAsync()).ShouldNotBeNull();
                box.Width.ShouldBeGreaterThanOrEqualTo(44);
                box.Height.ShouldBeGreaterThanOrEqualTo(44);
            }
            else
            {
                foreach (var state in new[] { "NotCompared", "Owned", "Pending", "Missing" })
                    await Expect(page.GetByTestId($"comparison-filter-option-{state}")).ToBeVisibleAsync();
                await page.RunAndWaitForResponseAsync(() => page.GetByTestId("comparison-filter-option-Partial").ClickAsync(),
                    r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("comparisonState=Partial"));
            }
            await chip.ClickAsync();
            var table = page.GetByTestId("media-comparison-details-table");
            await Expect(table).ToContainTextAsync("Owned album");
            if (!owned)
            {
                await Expect(table.Locator("thead")).ToContainTextAsync("Current quality");
                await Expect(table.Locator("thead")).ToContainTextAsync("Available quality");
            }
            await Expand(page);
            await Expect(FindRow(page, "Owned track").Locator("[data-cy^='media-comparison-details-download-']")).ToHaveCountAsync(0);
            await FindRow(page, owned ? "Missing track" : "Partial album").Locator("[data-cy^='media-comparison-details-download-']:visible").ClickAsync();
            await Preview(page);
            if (owned) (await page.Locator(".q-layout").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth")).ShouldBeTrue();
        });
    }

    [Test]
    public async Task ShouldDeduplicateAlbumAndTrackSelectionExcludingOwnedTracks()
    {
        await _app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/music/1");
            await page.GetByTestId("comparison-chip-Partial").ClickAsync();
            await FindRow(page, "Partial album").GetByRole(AriaRole.Checkbox).ClickAsync();
            await Expand(page);
            await Expect(FindRow(page, "Owned track").GetByRole(AriaRole.Checkbox)).ToHaveAttributeAsync("aria-disabled", "true");
            await page.GetByTestId("media-comparison-details-dialog-download-button").ClickAsync();
            await Preview(page);
        });
    }

    [Test]
    public async Task ShouldRenderProjectedChildrenWithoutChildComparisonRequests()
    {
        await _app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/music/1/details/100");
            await Expect(page.Locator(".media-title")).ToHaveTextAsync("Synth comparison artist");
            await Expect(page.GetByTestId("music-comparison-album-110")).ToBeVisibleAsync();
            var album = page.GetByTestId("music-album-110");
            await album.Locator(".q-expansion-item__container > .q-item").First.ClickAsync();
            await Expect(album.GetByTestId("episode-comparison-chip-Owned")).ToBeVisibleAsync();
            _details.ShouldBe(0);
            await Expect(page.GetByTestId("music-media-list")).Not.ToContainTextAsync("1080p");
            await Expect(page.GetByTestId("music-media-list")).Not.ToContainTextAsync("Higher quality");
            var dialog = page.GetByTestId("media-comparison-details-dialog");
            async Task OpenArtistDetails(ILocator chip)
            {
                var response = await page.RunAndWaitForResponseAsync(() => chip.ClickAsync(),
                    r => r.Request.Method == "GET" && new Uri(r.Url).AbsolutePath == "/api/PlexMedia/comparison-details/100");
                response.Status.ShouldBe(200);
                await Expect(dialog).ToBeVisibleAsync();
                await Expect(page.GetByTestId("media-comparison-details-table")).ToContainTextAsync("Partial album");
            }
            await OpenArtistDetails(album.GetByTestId("episode-comparison-chip-Missing"));
            _details.ShouldBe(1);
            await page.GetByTestId("dialog-close-button").ClickAsync();
            await Expect(dialog).ToHaveCountAsync(0);
            await OpenArtistDetails(page.GetByTestId("music-comparison-artist-100"));
            _details.ShouldBe(2);
        });
    }

    [Test]
    public async Task ShouldRecoverComparisonFailureAndDiscardStaleAlbumOnReopen()
    {
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _app.Get("/api/PlexMedia/comparison-details/100", async ctx =>
        {
            var attempt = Interlocked.Increment(ref _details);
            if (attempt == 1) return BrowserApp.Error(500, "Comparison unavailable");
            if (attempt == 2)
            {
                retryStarted.TrySetResult();
                await retry.Task.WaitAsync(ctx.RequestAborted);
            }
            if (attempt == 3)
            {
                held.TrySetResult();
                await release.Task.WaitAsync(ctx.RequestAborted);
                return Details("Stale album response");
            }
            return Details(attempt == 2 ? "Partial album" : "Fresh album response");
        });
        await _app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/music/1");
            var chip = page.GetByTestId("comparison-chip-Partial");
            var table = page.GetByTestId("media-comparison-details-table");
            await chip.ClickAsync();
            await Expect(page.GetByTestId("media-comparison-details-error")).ToHaveAttributeAsync("role", "alert");
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("media-comparison-details-dialog-download-button")).ToBeDisabledAsync();
            try
            {
                await page.GetByTestId("media-comparison-details-retry").ClickAsync();
                await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Expect(page.GetByTestId("media-comparison-details-dialog-download-button")).ToBeDisabledAsync();
            }
            finally { retry.TrySetResult(); }
            await Expect(table).ToContainTextAsync("Partial album");
            await page.GetByTestId("dialog-close-button").ClickAsync();
            IRequest staleRequest;
            try
            {
                staleRequest = await page.RunAndWaitForRequestAsync(() => chip.ClickAsync(),
                    request => request.Method == "GET" && new Uri(request.Url).AbsolutePath == "/api/PlexMedia/comparison-details/100");
                await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Expect(page.GetByTestId("media-comparison-details-dialog-download-button")).ToBeDisabledAsync();
                await page.GetByTestId("dialog-close-button").ClickAsync();
                await chip.ClickAsync();
                await Expect(table).ToContainTextAsync("Fresh album response");
            }
            finally { release.TrySetResult(); }
            await BrowserApp.WaitForRequestSettlementAsync(page, staleRequest);
            await Expect(table).Not.ToContainTextAsync("Stale album response");
            await Expect(table).ToContainTextAsync("Fresh album response");
        });
    }

    [Test]
    public async Task ShouldRejectUpgradeFiltersAndRefreshBadgeOnComparisonCompletion()
    {
        _artist.ComparisonId = 2;
        await _app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/music/1?comparisonState=HigherQuality&qualityId=9");
            var chip = page.GetByTestId("comparison-chip-Pending");
            await chip.ClickAsync();
            page.Url.ShouldNotContain("HigherQuality");
            page.Url.ShouldNotContain("qualityId");
            _details.ShouldBe(0);
            _artist.ComparisonId = 5;
            await _app.SendAsync("progress", "JobStatusUpdate", new
            {
                id = "comparison-1", jobType = "LibraryComparisonJob", status = "Completed", jobStartTime = DateTime.UtcNow,
                jsonString = JsonSerializer.Serialize(new { affectedLibraryIds = new[] { 1, 2 }, mediaType = "MusicArtist", completedAt = DateTime.UtcNow }),
            });
            await Expect(page.GetByTestId("comparison-chip-Partial")).ToBeVisibleAsync();
            await Expect(chip).ToHaveCountAsync(0);
        });
    }
}
