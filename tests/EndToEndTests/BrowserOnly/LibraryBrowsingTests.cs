using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class LibraryBrowsingTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static BrowserApp Movies(int count)
    {
        var app = new BrowserApp();
        app.Libraries[0].Count = count;
        for (var i = 0; i < count; i++)
        {
            var movie = BrowserApp.Item(i + 1, "Movie", $"{(char)('A' + i * 26 / count)} film {i + 1:D4}");
            movie.SortIndex = i + 1;
            app.Media.Add(movie);
        }
        return app;
    }

    private static ILocator Search(IPage page) => page.Locator("input[aria-label='Search media']:visible");
    private static async Task Table(IPage page)
    {
        await page.GetByTestId("change-view-mode-btn").ClickAsync();
        await page.GetByTestId("view-mode-table-btn").ClickAsync();
        await Expect(page.GetByTestId("media-table")).ToBeVisibleAsync();
    }

    [Test]
    public async Task ShouldReplaceUpdatedArtworkAndAbortObsoleteReads()
    {
        var app = Movies(1);
        app.Get("/api/PlexMedia", ctx =>
        {
            var movie = BrowserApp.Item(1, "Movie", "Poster");
            movie.HasThumb = true;
movie.PlexApiRatingKey = 42;
movie.PlexApiMetaDataKey = ctx.Request.Query["q"].ToString() switch { "pending" => 103, "" => 101, _ => 102 };
            return BrowserApp.Result(BrowserApp.Stats([movie]));
        });
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/PlexMedia/thumbnail", async ctx =>
        {
            var width = int.Parse(ctx.Request.Query["metaDataKey"].ToString());
            if (width == 103)
            {
                pending.TrySetResult();
                await release.Task.WaitAsync(ctx.RequestAborted);
            }
            return Results.Content($"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='1'/>", "image/svg+xml");
        });
        await app.RunAsync(Browser, async page =>
        {
            page.RequestFailed += (_, request) =>
            {
                if (request.Url.Contains("/api/PlexMedia/thumbnail?") && request.Url.Contains("metaDataKey=103") && request.Failure == "net::ERR_ABORTED")
                    aborted.TrySetResult();
            };
            await page.GotoAsync("/movies/1");
            var poster = page.Locator("#poster-table img");
            await Expect(poster).ToHaveJSPropertyAsync("naturalWidth", 101);
            await Search(page).FillAsync("changed");
            await Expect(poster).ToHaveJSPropertyAsync("naturalWidth", 102);
            try
            {
                await Search(page).FillAsync("pending");
                await pending.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Search(page).FillAsync("changed");
                await aborted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { release.TrySetResult(); }
            await Expect(poster).ToHaveJSPropertyAsync("naturalWidth", 102);
        });
    }

    [Test]
    public async Task ShouldShowInaccessibleMoviesWithoutRequestingArtwork()
    {
        var app = Movies(1);
        app.Accounts[0].PlexServerAccess = [];
        app.Media[0].HasThumb = true;
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/1");
            await Expect(page.Locator("#poster-table")).ToContainTextAsync("A film 0001");
            await Expect(page.Locator("#poster-table img")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldRetainPageTotalsAndClearSearchAcrossReload()
    {
        var app = Movies(250);
        app.Get("/api/PlexMedia", ctx =>
        {
            var query = ctx.Request.Query["q"].ToString();
            var page = int.Parse(ctx.Request.Query["page"].ToString());
            return BrowserApp.Result(query.Length == 0 ? BrowserApp.Stats(app.Media, page)
                : BrowserApp.Stats([BrowserApp.Item(query == "First" ? 251 : 252, "Movie", $"{query} query result")], page, query));
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/1");
            await Expect(page.GetByTestId("poster-table")).ToBeVisibleAsync();
            await Table(page);
            var scroll = page.Locator("#media-table-scroll");
            var response = await page.RunAndWaitForResponseAsync(async () =>
            {
                await scroll.EvaluateAsync("el => el.scrollTop = el.scrollHeight / 2");
                await Expect(page.GetByTestId("media-table-row-150")).ToBeAttachedAsync();
                await scroll.EvaluateAsync("el => el.scrollTop = el.scrollHeight");
            }, r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("page=3"));
            var lastPage = JsonSerializer.Deserialize<ResultDTO<BrowserMediaStats>>(await response.BodyAsync(), DefaultJsonSerializerOptions.ConfigStandard)!.Value!;
            lastPage.MediaCount.ShouldBe(250);
            lastPage.MediaList.Count.ShouldBe(50);
            await Expect(page.GetByTestId("media-table-row-249")).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Selection" }).ClickAsync();
            await Expect(page.GetByText("Set the index range to select the media (#1 - #250)")).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).Last.ClickAsync();
            var search = Search(page);
            var table = page.GetByTestId("media-table");
            await search.FillAsync("First");
            await Expect(table).ToContainTextAsync("First query result");
            await search.FillAsync("Current");
            await Expect(table).ToContainTextAsync("Current query result");
            await Expect(table).Not.ToContainTextAsync("First query result");
            await page.WaitForURLAsync(url =>
                Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).TryGetValue("q", out var query) && query == "Current");
            var cleared = await page.RunAndWaitForResponseAsync(() => page.Locator("button[aria-label='Clear media search']:visible").ClickAsync(),
                r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("page=1") && !r.Url.Contains("Current"));
            JsonSerializer.Deserialize<ResultDTO<BrowserMediaStats>>(await cleared.BodyAsync(), DefaultJsonSerializerOptions.ConfigStandard)!.Value!.TotalCount.ShouldBe(250);
            await Expect(search).ToHaveValueAsync("");
            await Expect(page.GetByTestId("media-table-row-0")).ToContainTextAsync("A film 0001");
            await Expect(table).Not.ToContainTextAsync("query result");
            await page.WaitForURLAsync(url => !Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).ContainsKey("q"));
            var reload = await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), r => r.Url.Contains("/api/PlexMedia?"));
            new Uri(reload.Url).Query.ShouldContain("q=&");
            await Expect(search).ToHaveValueAsync("");
            new Uri(page.Url).Query.ShouldNotContain("q=");
            await Expect(page.GetByTestId("media-table-row-0")).ToContainTextAsync("A film 0001");
        });
    }

    [Test]
    public async Task ShouldFetchLastPosterPageAndNavigateEveryInitial()
    {
        var app = Movies(1000);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/1");
            await Expect(page.Locator("[data-scroll-index='0']")).ToBeVisibleAsync();
            var grid = page.Locator("#poster-table");
            await page.WaitForFunctionAsync("""
                grid => {
                    const drawer = document.querySelector('.q-drawer--left');
                    const firstRow = grid.querySelector('.poster-table-item');
                    return drawer && grid.getBoundingClientRect().left >= drawer.getBoundingClientRect().right &&
                        firstRow && firstRow.lastElementChild.getBoundingClientRect().right <= grid.getBoundingClientRect().right;
                }
                """, await grid.ElementHandleAsync());
            await grid.ScrollIntoViewIfNeededAsync();
            await page.RunAndWaitForResponseAsync(() => grid.EvaluateAsync("el => el.scrollTop = el.scrollHeight"),
                r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("page=10") && r.Url.Contains("plexLibraryId=1"));
            await Expect(page.Locator("[data-scroll-index='999']")).ToBeVisibleAsync();
            for (var index = 0; index < 26; index++)
            {
                var letter = (char)('a' + index);
                await page.GetByTestId($"letter-{letter}-alphabet-navigation-btn").ClickAsync();
                await Expect(page.Locator($"[data-scroll-index='{(index * 1000 + 25) / 26}']")).ToBeVisibleAsync();
            }
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveSelectionWhenDisablingAnotherLibrary(bool home)
    {
        var app = Movies(1);
        var other = app.AddLibrary(1);
        app.Get("/api/PlexServer/1/location", _ => BrowserApp.Result(new { countryCode = "NL", city = "Amsterdam", timeZone = "Europe/Amsterdam" }));
        app.Get("/api/PlexServer/1/capabilities", _ => BrowserApp.Result(new { video = true, audio = true, subtitles = true, updatedAt = DateTime.UtcNow }));
        app.Settings.DisplaySettings.MovieViewMode = ViewMode.Table;
        app.Media[0].Title = "Retained movie";
app.Media.Add(BrowserApp.Item(2, "Movie", "Removed movie", 2));
app.Media[1].PlexServerId = 1;
app.Media[1].SortIndex = 2;
        app.Put("/api/PlexLibrary/2/set-library-enabled", async ctx =>
        {
            (await ctx.Request.ReadFromJsonAsync<SetLibraryEnabledRequest>())!.IsEnabled.ShouldBeFalse();
            other.IsEnabled = false;
other.SyncedAt = null;
            return other;
        });
        app.Get("/api/PlexMedia", ctx =>
        {
            ctx.Request.Query["plexLibraryId"].ToString().ShouldBe(home ? "" : "1");
            return BrowserApp.Result(BrowserApp.Stats(app.Media.Take(home && other.IsEnabled ? 2 : 1)));
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(home ? "/" : "/movies/1");
            var retained = page.GetByTestId("media-table-row-0");
            await Expect(retained).ToContainTextAsync("Retained movie");
            var checkbox = retained.GetByRole(AriaRole.Checkbox);
            await checkbox.ClickAsync();
            if (home) await Expect(page.GetByTestId("media-table-row-1")).ToContainTextAsync("Removed movie");
            await page.GetByTestId("server-dialog-0").Filter(new() { Visible = true }).First.ClickAsync();
            await page.GetByTestId("server-dialog-tab-4").ClickAsync();
            var toggle = page.GetByTestId("library-toggle-2");
            await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
            await toggle.ClickAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-checked", "false");
            await page.GetByTestId("server-dialog-close-btn").ClickAsync();
            await Expect(page.GetByTestId("media-table-row-1")).ToHaveCountAsync(0);
            await Expect(checkbox).ToHaveAttributeAsync("aria-checked", "true");
            await page.RunAndWaitForResponseAsync(() => Search(page).FillAsync("Retained"), r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("q=Retained"));
            await Expect(retained).ToContainTextAsync("Retained movie");
            other.IsEnabled.ShouldBeFalse();
        });
    }

    [Test]
    public async Task ShouldMaskAndEnableAnUnlistedLibraryById()
    {
        var app = Movies(1);
        var library = app.AddLibrary(1);
        library.IsEnabled = false;
library.Title = "Private collection";
        var movie = BrowserApp.Item(2, "Movie", "Second movie", 2);
movie.PlexServerId = 1;
        app.Media.Add(movie);
        app.Get("/api/PlexLibrary", _ => BrowserApp.Result(app.Libraries.Where(x => x.IsEnabled)));
        app.Put("/api/PlexLibrary/2/set-library-enabled", async ctx =>
        {
            (await ctx.Request.ReadFromJsonAsync<SetLibraryEnabledRequest>())!.IsEnabled.ShouldBeTrue();
            library.IsEnabled = true;
            return library;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/movies/2");
            var disabled = page.GetByTestId("media-overview-disabled-library");
            await Expect(disabled).ToContainTextAsync("Private collection");
            app.Settings.DebugSettings.MaskLibraryNames = true;
            await page.ReloadAsync();
            await Expect(page.GetByTestId("media-overview-library-title")).ToHaveTextAsync("**MASKED**");
            await Expect(disabled).ToContainTextAsync("\"**MASKED**\" is disabled");
            await Expect(disabled).Not.ToContainTextAsync("Private collection");
            await disabled.GetByRole(AriaRole.Button, new() { Name = "Enable library" }).ClickAsync();
            await Expect(disabled).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("poster-table")).ToBeVisibleAsync();
            library.IsEnabled.ShouldBeTrue();
        });
    }
}
