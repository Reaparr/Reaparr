using System.Text.Json;
using Reaparr.Settings.Contracts;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class MediaFamilyBrowseTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static async Task ChangeView(IPage page, BrowserApp app, string type, string mode, bool phone)
    {
        if (phone) await page.GetByTestId("media-overview-bar-mobile-menu").ClickAsync();
        await page.Locator("[data-cy=change-view-mode-btn]:visible").ClickAsync();
        var saved = await page.RunAndWaitForResponseAsync(() => page.Locator($"[data-cy=view-mode-{mode.ToLowerInvariant()}-btn]:visible").ClickAsync(), r => r.Request.Method == "PUT" && r.Url == app.Url("/api/Settings"));
        var display = JsonSerializer.Deserialize<SettingsModelDTO>(saved.Request.PostData!, DefaultJsonSerializerOptions.ConfigStandard)!.DisplaySettings;
        var selected = Enum.Parse<ViewMode>(mode);
        display.MovieViewMode.ShouldBe(ViewMode.Poster);
        display.TvShowViewMode.ShouldBe(ViewMode.Poster);
        display.MusicArtistViewMode.ShouldBe(type == "MusicArtist" ? selected : ViewMode.Poster);
        display.OtherVideosViewMode.ShouldBe(type == "OtherVideos" ? selected : ViewMode.Poster);
        await page.ReloadAsync();
        await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(mode == "Poster" ? 2 : 0);
        await Expect(page.GetByTestId("media-table")).ToHaveCountAsync(mode == "Table" ? 1 : 0);
        (await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1")).ShouldBeTrue();
    }

    [Test]
    [Arguments("MusicArtist", "music")]
    [Arguments("OtherVideos", "other-videos")]
    public async Task ShouldReachAndSelectOriginalsOnNarrowPhone(string type, string route)
    {
        var app = MediaFamilyDownloadTests.Family(type);
        var root = app.Media[0];
        root.UpdatedAt = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
root.OriginallyAvailableAt = new DateTime(1960, 3, 4, 0, 0, 0, DateTimeKind.Utc);
root.Year = 1960;
        if (type == "MusicArtist")
        {
            var album = root.Children[0];
            for (var i = 3; i <= 4; i++)
            {
                var track = BrowserApp.Item(110 + i, "MusicTrack", $"Recording {110 + i}");
                track.ParentId = 110;
album.Children.Add(track);
            }
            album.ChildCount = 4;
root.GrandChildCount = 6;
        }
        else
        {
            var files = new List<BrowserMediaData>();
            for (var i = 1; i <= 19; i++)
            {
                var file = root.MediaData[0] with
{
    Id = 10000 + i,
    PlexApiPartId = 10000 + i,
    PlexApiMediaId = i == 19 ? 101 : 100,
    FileName = i == 19 ? string.Concat(Enumerable.Repeat("alternative-original-", 8)) + ".mkv" : $"multipart-original-part-{i}.mp4",
};
files.Add(file);
            }
            root.MediaData = files;
        }
        var second = BrowserApp.Item(200, type, "Acoustic collection");
        second.SortIndex = 2;
        app.Media.Add(second);
        app.Libraries[0].Count = 2;
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync($"/{route}/1");
            await ChangeView(page, app, type, "Table", true);
            await ChangeView(page, app, type, "Poster", true);
            await page.Locator(".media-poster-card").First.GetByTestId("media-poster-menu-trigger").ClickAsync();
            await page.GetByTestId("media-poster-menu-details").ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url($"/{route}/1/details/100"));
            await Expect(page.Locator(".media-title")).ToHaveTextAsync(root.Title);
            await Expect(page.Locator(".media-info-container table")).ToContainTextAsync("1960");
            await Expect(page.Locator(".media-info-container table")).Not.ToContainTextAsync("Updated");
            var control = page.GetByTestId(type == "MusicArtist" ? "music-artist-checkbox" : "other-video-root-checkbox");
            await control.ScrollIntoViewIfNeededAsync();
            var box = (await control.BoundingBoxAsync())!;
            Math.Min(box.Height, box.Width).ShouldBeGreaterThanOrEqualTo(44f);
            (await control.GetAttributeAsync("aria-label")).ShouldNotBeNullOrEmpty();
            if (type == "MusicArtist")
            {
                var panel = page.GetByTestId("music-album-110");
                var toggle = panel.Locator(".q-expansion-item__toggle-icon").First;
                await toggle.ClickAsync();
                var cards = panel.GetByTestId("media-q-table-mobile-card");
                await Expect(cards).ToHaveCountAsync(4);
                foreach (var track in root.Children[0].Children) await Expect(panel).ToContainTextAsync(track.Title);
                var trackControl = cards.Filter(new() { HasText = "Synth track" }).GetByRole(AriaRole.Checkbox);
                await trackControl.ClickAsync();
                await Expect(control).ToHaveAttributeAsync("aria-checked", "mixed");
                await toggle.ClickAsync();
                await Expect(trackControl).ToBeHiddenAsync();
                await toggle.ClickAsync();
                await Expect(trackControl).ToHaveAttributeAsync("aria-checked", "true");
            }
            else
            {
                var files = page.GetByTestId("other-video-media-list");
                var last = files.GetByTestId("media-q-table-mobile-card").Last;
                await last.ScrollIntoViewIfNeededAsync();
                await Expect(last).ToBeInViewportAsync(new() { Ratio = 0.99f });
                await Expect(files).ToContainTextAsync("multipart-original-part-18.mp4");
                await control.ClickAsync();
                await Expect(page.GetByTestId("other-video-selected-count")).ToContainTextAsync("19");
            }
            await page.GetByTestId("media-overview-bar-mobile-menu").ClickAsync();
            await Expect(page.GetByTestId("media-overview-bar-mobile-download-button")).ToBeVisibleAsync();
            (await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1")).ShouldBeTrue();
        });
    }

    [Test]
    [Arguments("MusicArtist", "music")]
    [Arguments("OtherVideos", "other-videos")]
    public async Task ShouldBrowseAndOpenFamilyDetails(string type, string route)
    {
        var app = new BrowserApp(mediaType: type);
        var first = BrowserApp.Item(100, type, "Synth collection");
        var second = BrowserApp.Item(200, type, type == "MusicArtist" ? "Acoustic collection" : "Archive footage");
        first.UpdatedAt = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
first.OriginallyAvailableAt = new DateTime(1960, 3, 4, 0, 0, 0, DateTimeKind.Utc);
first.Year = 1960;
second.HasThumb = false;
second.SortIndex = 2;
        app.Media.Add(first);
        app.Media.Add(second);
        app.Libraries[0].Count = 2;

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync($"/{route}/1");
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(2);
            await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Synth collection");
            await Expect(page.Locator(".media-poster-card").Last).ToContainTextAsync(second.Title);
            await ChangeView(page, app, type, "Table", false);
            var table = page.Locator("#media-table-scroll");
            await Expect(table).ToContainTextAsync("Synth collection");
            await Expect(table).ToContainTextAsync(second.Title);
            await table.Locator(".media-table-row--title").First.ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url($"/{route}/1/details/100"));
            await Expect(page.Locator(".media-title")).ToContainTextAsync("Synth collection");
            await Expect(page.Locator(".media-info-container table")).ToContainTextAsync("1960");
            await Expect(page.Locator(".media-info-container table")).Not.ToContainTextAsync("Updated");
            await page.GoBackAsync();
            await Expect(table).ToContainTextAsync(second.Title);
            await ChangeView(page, app, type, "Poster", false);
        });
    }

    [Test]
    [Arguments("MusicArtist", "music")]
    [Arguments("OtherVideos", "other-videos")]
    public async Task ShouldFilterAndSortOnlySupportedFamilyMetadata(string type, string route)
    {
        var app = new BrowserApp(mediaType: type);
        var first = BrowserApp.Item(100, type, "Synth collection");
        var second = BrowserApp.Item(200, type, "Acoustic collection");
        first.Year = 1960;
second.Year = 1990;
first.AudioQuality = 2;
second.AudioQuality = 1;
        app.Media.Add(first);
        app.Media.Add(second);
        app.Libraries[0].Count = 2;
        var requestedQueries = new List<string>();
        app.Get("/api/PlexMedia", context =>
        {
            requestedQueries.Add(context.Request.QueryString.Value ?? "");
            var q = context.Request.Query["q"].ToString();
            var genre = context.Request.Query["genreId"].ToString();
            var rows = app.Media.Where(x => x.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                && (genre.Length == 0 || x.Id.ToString() == (genre == "7" ? "100" : "200"))).ToList();
            var sort = context.Request.Query["sort"].ToString();
            if (sort.StartsWith("year", StringComparison.Ordinal))
                rows = sort.EndsWith(":desc", StringComparison.Ordinal)
                    ? rows.OrderByDescending(x => x.Year).ToList()
                    : rows.OrderBy(x => x.Year).ToList();
            if (sort.StartsWith("audioQuality", StringComparison.Ordinal))
                rows = sort.EndsWith(":desc", StringComparison.Ordinal)
                    ? rows.OrderByDescending(x => x.AudioQuality).ToList()
                    : rows.OrderBy(x => x.AudioQuality).ToList();
            if (sort.StartsWith("title", StringComparison.Ordinal)) rows = rows.OrderBy(x => x.Title, StringComparer.Ordinal).ToList();
            for (var i = 0; i < rows.Count; i++) rows[i].SortIndex = i + 1;
            return BrowserApp.Result(BrowserApp.Stats(rows, query: context.Request.QueryString.ToString()));
        });
        var qualities = type == "OtherVideos" ? new[] { new { id = 1080, count = 1, name = "1080p", quality = "FullHD" }, new { id = 720, count = 1, name = "720p", quality = "HD" } } : [];
        app.Get("/api/PlexLibrary/{id:int}/metadata", _ => BrowserApp.Result(new
        {
            mediaCount = 2, countries = Array.Empty<object>(), roles = Array.Empty<object>(), qualities,
            genres = new[] { new { id = 7, name = "Jazz" }, new { id = 8, name = "Acoustic" } },
            genreCount = 2, roleCount = 0, countryCount = 0, qualityCount = qualities.Length,
            supportedSorts = type == "MusicArtist" ? new[] { "title", "addedAt", "updatedAt", "mediaSize", "audioQuality", "comparisonState" }
                : new[] { "title", "year", "addedAt", "updatedAt", "duration", "mediaSize", "videoQuality" },
        }));
        app.Get("/api/PlexLibrary/{id:int}/metadata-filter", _ => BrowserApp.Result(new
        {
            countries = Array.Empty<int>(), genres = new[] { 7, 8 }, roles = Array.Empty<int>(), qualities = qualities.Select(q => q.id),
            audioLanguages = new[] { "eng" }, subtitleLanguages = new[] { "nld" },
        }));

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync($"/{route}/1");
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(2);
            await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Acoustic collection");
            async Task Sort(string field, string direction)
            {
                var response = await page.RunAndWaitForResponseAsync(() => page.GetByTestId($"sort-option-{field}-btn").ClickAsync(),
                    r => r.Request.Method == "GET" && new Uri(r.Url).AbsolutePath == "/api/PlexMedia");
                response.Ok.ShouldBeTrue();
                Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(response.Url).Query)["sort"].ToString().ShouldBe($"{field}:{direction}");
            }
            await page.GetByTestId("media-overview-sort-btn").ClickAsync();
            if (type == "MusicArtist")
            {
                await Expect(page.GetByTestId("sort-option-year-btn")).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("sort-option-videoQuality-btn")).ToHaveCountAsync(0);
                await Sort("audioQuality", "asc");
                await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Acoustic collection");
                await page.GetByTestId("media-overview-sort-btn").ClickAsync();
                await Sort("audioQuality", "desc");
                await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Synth collection");
                await page.WaitForURLAsync(url =>
                    Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).TryGetValue("sort", out var sort)
                    && sort == "audioQuality:desc");
                await page.ReloadAsync();
                await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Synth collection");
                Uri.UnescapeDataString(page.Url).ShouldContain("sort=audioQuality:desc");
            }
            else
            {
                await Expect(page.GetByTestId("sort-option-audioQuality-btn")).ToHaveCountAsync(0);
                await Sort("year", "asc");
                await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Synth collection");
            }
            await page.Locator("[data-cy=media-overview-filter-btn]:visible").ClickAsync();
            var comparison = page.GetByTestId("media-filter-menu-category-comparisonState");
            if (type == "MusicArtist") await Expect(comparison).ToBeVisibleAsync();
            else await Expect(comparison).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("media-filter-menu-category-quality")).ToHaveCountAsync(type == "OtherVideos" ? 1 : 0);
            await page.GetByTestId("media-filter-menu-category-genre").ClickAsync();
            await page.Locator(".media-filter-menu-list .q-item").Filter(new() { HasText = "Jazz" }).ClickAsync();
            await page.Keyboard.PressAsync("Escape");
            await Expect(page.Locator(".media-filter-menu-list")).ToHaveCountAsync(0);
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(1);
            await Expect(page.Locator(".media-poster-card")).ToContainTextAsync("Synth collection");
            requestedQueries.ShouldContain(query => query.Contains("genreId=7", StringComparison.Ordinal));
            await page.Locator(".media-overview-bar__search .q-chip__icon--remove:visible").ClickAsync();
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(2);
            await page.Locator(".media-overview-bar__search input:visible").FillAsync("acoustic");
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(1);
            await Expect(page.Locator(".media-poster-card")).ToContainTextAsync("Acoustic collection");
            (await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1")).ShouldBeTrue();
        });
    }

    [Test]
    public async Task ShouldKeepMusicRootSearchResultsAndClearSearch()
    {
        var app = new BrowserApp(mediaType: "MusicArtist");
        var selected = BrowserApp.Item(100, "MusicArtist", "Synth collection");
        var other = BrowserApp.Item(200, "MusicArtist", "Acoustic collection");
        other.SortIndex = 2;
        app.Media.Add(selected);
        app.Media.Add(other);
        app.Libraries[0].Count = 2;
        app.Get("/api/PlexMedia", ctx =>
        {
            var q = ctx.Request.Query["q"].ToString();
            var stats = BrowserApp.Stats(app.Media.Where(item => item.Title.Contains(q, StringComparison.OrdinalIgnoreCase)), query: q);
            if (stats.MediaList.Count == 1) stats.MediaList[0] = stats.MediaList[0] with { SortIndex = 1 };
            return BrowserApp.Result(stats);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/music/1");
            var search = page.Locator("input[aria-label='Search media']:visible");
            await search.FillAsync("synth");
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(1);
            await Expect(page.Locator(".media-poster-card")).ToContainTextAsync("Synth collection");
            await Expect(page.Locator(".media-poster-card")).Not.ToContainTextAsync("Acoustic collection");
            await search.FillAsync("acoustic");
            await Expect(page.Locator(".media-poster-card")).ToContainTextAsync("Acoustic collection");
            await page.Locator("button[aria-label='Clear media search']:visible").ClickAsync();
            await Expect(search).ToHaveValueAsync("");
            await Expect(page.Locator(".media-poster-card")).ToHaveCountAsync(2);
            await Expect(page.Locator(".media-poster-card").First).ToContainTextAsync("Synth collection");
            await Expect(page.Locator(".media-poster-card").Last).ToContainTextAsync("Acoustic collection");
        });
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReturnToFilteredArtistBrowseAfterOpeningDetails(bool table)
    {
        var app = new BrowserApp(mediaType: "MusicArtist");
        for (var i = 0; i < 65; i++)
        {
            var artist = BrowserApp.Item(100 + i, "MusicArtist", $"Synth {i:D2}");
            artist.SortIndex = i + 1;
            app.Media.Add(artist);
        }
        app.Libraries[0].Count = app.Media.Count;
        app.Settings.DisplaySettings.MusicArtistViewMode = table ? ViewMode.Table : ViewMode.Poster;
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(table ? 1280 : 600, 800);
            await page.GotoAsync("/music/1?q=synth");
            var scroll = page.Locator(table ? "#media-table-scroll" : "#poster-table");
            var items = scroll.Locator(table ? ".media-table-row--title" : ".media-poster-card");
            await Expect(items.First).ToContainTextAsync("Synth 00");
            await scroll.EvaluateAsync("el => el.scrollTop = 1550");
            if (!table)
            {
                // The throttled scroll URL update closes an open Quasar menu.
                await page.WaitForURLAsync(url =>
                    Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).TryGetValue("scrollIndex", out var indexValue)
                    && int.TryParse(indexValue, out var position) && position > 1);
            }
            await page.WaitForFunctionAsync("el => el.scrollTop > 1400 && [...el.querySelectorAll('.media-table-row--title,.media-poster-card')].some(x => x.getBoundingClientRect().top >= el.getBoundingClientRect().top && x.getBoundingClientRect().bottom <= el.getBoundingClientRect().bottom)", await scroll.ElementHandleAsync());
            var index = await items.EvaluateAllAsync<int>("els => els.findIndex(x => {const r=x.getBoundingClientRect(), v=x.closest('#media-table-scroll,#poster-table').getBoundingClientRect();return r.top>=v.top && r.bottom<=v.bottom;})");
            if (table) await items.Nth(index).ClickAsync();
            else
            {
                await items.Nth(index).GetByTestId("media-poster-menu-trigger").ClickAsync();
                await page.GetByTestId("media-poster-menu-details").ClickAsync();
            }
            await Expect(page.Locator(".media-title")).ToContainTextAsync("Synth");
            await page.RunAndWaitForResponseAsync(() => page.Locator(".media-overview-bar button[aria-label='Back']").ClickAsync(), r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("q=synth"));
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(page.Url).Query);
            int.Parse(query["scrollIndex"].ToString()).ShouldBeGreaterThan(1);
            await Expect(scroll).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("([el, tolerance]) => Math.abs(el.scrollTop-1550) <= tolerance", new object[] { await scroll.ElementHandleAsync(), table ? 42 : 380 });
        });
    }
}
