using System.Text.Json;
using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class OverviewMetadataTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static readonly (int Id, string Name)[] _genres =
    [
        (11, "Owned-library genre"),
        (22, "Offline-library genre"),
        (33, "Visible-library genre"),
    ];

    private sealed record Actor(int Id, string Name);

    private static BrowserApp VisibilityApp(Actor[]? actors = null)
    {
        var app = new BrowserApp(3);
        app.Settings.DisplaySettings.AllOverviewViewMode = PlexMediaType.Movie;
app.Settings.DisplaySettings.MovieViewMode = ViewMode.Table;
app.Settings.DisplaySettings.MusicArtistViewMode = ViewMode.Table;
app.Settings.GeneralSettings.HideMediaFromOwnedServers = false;
app.Settings.GeneralSettings.HideMediaFromOfflineServers = false;
        actors ??= [new(11, "Ada"), new(33, "Zoe")];
        foreach (var (id, name) in _genres)
        {
            var serverId = id == 11 ? 1 : id == 22 ? 2 : 3;
            var libraryId = serverId;
            var item = BrowserApp.Item(id, "Movie", $"{name} movie", libraryId);
            item.SortIndex = serverId;
            app.Media.Add(item);
        }

        app.Get("/api/PlexMedia", ctx =>
        {
            var q = ctx.Request.Query;
            var rows = app.Media.Where(x => x.Id.ToString() switch
            {
                "11" => q["filterOwnedMedia"] != "true" && !q.ContainsKey("audioLanguage"),
                "22" => q["filterOfflineMedia"] != "true" && !q.ContainsKey("subtitleLanguage"),
                _ => true,
            });
            return BrowserApp.Result(Statistics(rows, ctx));
        });
        app.Get("/api/PlexLibrary/{id:int}/metadata", ctx =>
        {
            var ownedHidden = ctx.Request.Query["filterOwnedMedia"] == "true";
            var offlineHidden = ctx.Request.Query["filterOfflineMedia"] == "true";
            var genres = ctx.Request.Query["mediaType"] == "MusicArtist" ? [new { id = 11, name = "Jazz" }, new { id = 22, name = "Rock" }] : _genres.Where(x => !(ownedHidden && x.Id == 11) && !(offlineHidden && x.Id == 22))
                .Select(x => new { id = x.Id, name = x.Name }).ToArray();
            return BrowserApp.Result(new
            {
                mediaCount = genres.Length, genres, genreCount = genres.Length,
                countries = new[] { new { id = 11, name = "France" }, new { id = 33, name = "Poland" } },
                countryCount = 2, roles = ctx.Request.Query["excludeRoles"] == "true" ? [] : actors,
                roleCount = actors.Length, qualities = Array.Empty<object>(), qualityCount = 0,
                supportedSorts = new[] { "title", "year", "addedAt", "updatedAt", "duration", "mediaSize", "videoQuality", "comparisonState" },
            });
        });
        app.Get("/api/PlexLibrary/{id:int}/metadata-filter", ctx =>
        {
            var ownedHidden = ctx.Request.Query["filterOwnedMedia"] == "true";
            var offlineHidden = ctx.Request.Query["filterOfflineMedia"] == "true";
            return BrowserApp.Result(new
            {
                genres = _genres.Where(x => !(ownedHidden && x.Id == 11) && !(offlineHidden && x.Id == 22)).Select(x => x.Id).ToArray(),
                countries = new[] { 11, 33 }, roles = Array.Empty<int>(), qualities = Array.Empty<int>(),
                audioLanguages = new[] { "eng", "nld" }, subtitleLanguages = new[] { "eng", "nld" },
            });
        });
        return app;
    }

    private static BrowserMediaStats Statistics(IEnumerable<BrowserMedia> rows, HttpContext ctx)
    {
        var stats = BrowserApp.Stats(rows, query: ctx.Request.QueryString.ToString());
        for (var index = 0; index < stats.MediaList.Count; index++)
            stats.MediaList[index] = stats.MediaList[index] with { SortIndex = index + 1 };
        return stats;
    }

    private static ILocator FilterButton(IPage page) => page.Locator("[data-cy=media-overview-filter-btn]:visible");
    private static ILocator Category(IPage page, string name) => page.GetByTestId($"media-filter-menu-category-{name}");
    private static async Task OpenFilters(IPage page)
    {
        await FilterButton(page).ClickAsync();
    }

    [Test]
    [Arguments("TvShow")]
    [Arguments("OtherVideos")]
    public async Task ShouldFilterWhileHomeMetadataIsPending(string type)
    {
        var app = new BrowserApp(mediaType: type);
        app.Settings.DisplaySettings.AllOverviewViewMode = Enum.Parse<PlexMediaType>(type);
app.Settings.GeneralSettings.HideMediaFromOwnedServers = true;
app.Settings.GeneralSettings.HideMediaFromOfflineServers = true;
        var first = BrowserApp.Item(1, type, "First show");
        var second = BrowserApp.Item(2, type, "Second show");
        app.Media.Add(first);
        app.Media.Add(second);
        app.Libraries[0].Count = 2;
        var metadataGate = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/PlexLibrary/0/metadata", async ctx =>
        {
            ctx.Request.Query["excludeRoles"].ToString().ShouldBe("true");
            await metadataGate.Task.WaitAsync(ctx.RequestAborted);
            return new { mediaCount = 2, genres = Array.Empty<object>(), countries = Array.Empty<object>(), roles = Array.Empty<object>(), qualities = Array.Empty<object>(),
                genreCount = 0, countryCount = 0, roleCount = 0, qualityCount = 0, supportedSorts = new[] { "title", "year" } };
        });
        app.Get("/api/PlexLibrary/0/metadata-filter", async ctx =>
        {
            var languages = await metadataGate.Task.WaitAsync(ctx.RequestAborted);
            return new { genres = Array.Empty<int>(), countries = Array.Empty<int>(), roles = Array.Empty<int>(), qualities = Array.Empty<int>(), audioLanguages = new[] { "eng" }, subtitleLanguages = languages };
        });
        app.Get("/api/PlexMedia", ctx =>
        {
            var filtered = ctx.Request.Query["subtitleLanguage"] == "nld";
            var stats = Statistics(filtered ? [second] : app.Media, ctx);
if (type == "TvShow")
{
    stats.SeasonCount = filtered ? 11 : 20;
    stats.EpisodeCount = filtered ? 151 : 277;
    stats.TotalSeasonCount = 20;
    stats.TotalEpisodeCount = 277;
}
            return BrowserApp.Result(stats);
        });
        await app.RunAsync(Browser, async page =>
        {
            try
            {
                await page.GotoAsync("/");
                await OpenFilters(page);
                await Expect(Category(page, "quality")).ToBeVisibleAsync();
                if (type == "TvShow") await Expect(Category(page, "comparisonState")).ToBeVisibleAsync();
                else await Expect(Category(page, "comparisonState")).ToHaveCountAsync(0);
                await Expect(Category(page, "audioLanguage")).ToBeVisibleAsync();
                await Category(page, "subtitleLanguage").ClickAsync();
                await Expect(page.GetByTestId("media-filter-loading")).ToBeVisibleAsync();
            }
            finally { metadataGate.TrySetResult(["nld"]); }
            var result = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("media-filter-language-subtitleLanguage-nld").ClickAsync(), r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("subtitleLanguage=nld"));
            result.Url.ShouldContain($"mediaType={type}");
            result.Url.ShouldContain("filterOwnedMedia=true");
            result.Url.ShouldContain("filterOfflineMedia=true");
            result.Url.ShouldNotContain("plexLibraryId");
            await Expect(page.GetByTestId("media-filter-chip-subtitleLanguage").First).ToContainTextAsync("Dutch");
            if (type == "TvShow")
            {
                await Expect(page.GetByTestId("media-overview-bar-header")).ToContainTextAsync("11 Seasons");
                await Expect(page.GetByTestId("media-overview-bar-header")).ToContainTextAsync("151 Episodes");
            }
        });
    }

    [Test]
    public async Task ShouldKeepMetadataAndMediaAlignedWhenOwnedAndOfflineLibrariesAreHidden()
    {
        var app = VisibilityApp();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            async Task CheckScope(int[] ids)
            {
                await Expect(page.Locator(".media-table-row--title")).ToHaveCountAsync(ids.Length);
                await OpenFilters(page);
                await Category(page, "genre").ClickAsync();
                var menu = page.Locator(".media-filter-menu-list");
                foreach (var (id, name) in _genres)
                {
                    var row = page.Locator(".media-table-row--title").Filter(new() { HasText = name });
                    if (ids.Contains(id))
                    {
                        await Expect(row).ToBeVisibleAsync();
                        await Expect(menu).ToContainTextAsync(name);
                    }
                    else
                    {
                        await Expect(row).ToHaveCountAsync(0);
                        await Expect(menu).Not.ToContainTextAsync(name);
                    }
                }
                await page.Keyboard.PressAsync("Escape");
            }
            await CheckScope([11, 22, 33]);
            foreach (var (toggles, ids) in new[] { (new[] { "owned" }, new[] { 22, 33 }), (new[] { "offline" }, new[] { 33 }), (new[] { "owned", "offline" }, new[] { 11, 22, 33 }) })
            {
                await page.Locator("[data-cy=media-overview-options-btn]:visible").ClickAsync();
                var saved = page.WaitForResponseAsync(r =>
                {
                    if (!r.Url.EndsWith("/api/Settings", StringComparison.Ordinal) || r.Request.Method != "PUT") return false;
                    var settings = JsonSerializer.Deserialize<SettingsModelDTO>(r.Request.PostData!, DefaultJsonSerializerOptions.ConfigStandard)!.GeneralSettings;
                    return settings.HideMediaFromOwnedServers == !ids.Contains(11) && settings.HideMediaFromOfflineServers == !ids.Contains(22);
                });
                foreach (var name in toggles) await page.GetByTestId($"media-options-hide-{name}-toggle").ClickAsync();
                await page.Locator("[data-cy=dialog-close-button]:visible").ClickAsync();
                await saved;
                await CheckScope(ids);
                await page.ReloadAsync();
                await CheckScope(ids);
            }
        });
    }

    [Test]
    public async Task ShouldFilterAudioAndSubtitleLanguagesAndRemoveOnlyAudioChip()
    {
        var app = VisibilityApp();
        var queries = new List<string>();
        app.Get("/api/PlexMedia", ctx =>
        {
            var query = ctx.Request.Query;
            queries.Add(ctx.Request.QueryString.Value ?? "");
            var rows = app.Media.Where(x => (!query.ContainsKey("audioLanguage") || x.Id.ToString() != "11")
                && (!query.ContainsKey("subtitleLanguage") || x.Id.ToString() != "22"));
            return BrowserApp.Result(Statistics(rows, ctx));
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await Expect(page.Locator("#media-table-scroll")).ToContainTextAsync("Owned-library genre movie");
            await OpenFilters(page);
            await Category(page, "audioLanguage").ClickAsync();
            await page.GetByTestId("media-filter-language-audioLanguage-eng").ClickAsync();
            await Expect(page.Locator("#media-table-scroll")).Not.ToContainTextAsync("Owned-library genre movie");
            await Expect(page.Locator("#media-table-scroll")).ToContainTextAsync("Offline-library genre movie");
            await OpenFilters(page);
            await Category(page, "audioLanguage").ClickAsync();
            await page.GetByTestId("media-filter-back").ClickAsync();
            await Category(page, "subtitleLanguage").ClickAsync();
            await page.GetByTestId("media-filter-language-subtitleLanguage-nld").ClickAsync();
            await Expect(page.Locator("#media-table-scroll")).Not.ToContainTextAsync("Offline-library genre movie");
            await Expect(page.Locator("#media-table-scroll")).ToContainTextAsync("Visible-library genre movie");
            await page.Locator("[data-cy=media-filter-chip-audioLanguage]:visible .q-chip__icon--remove").ClickAsync();
            await Expect(page.Locator("#media-table-scroll")).ToContainTextAsync("Owned-library genre movie");
            await Expect(page.GetByTestId("media-filter-chip-audioLanguage")).ToHaveCountAsync(0);
            page.Url.ShouldContain("subtitleLanguage=nld");
            page.Url.ShouldNotContain("audioLanguage");
            await OpenFilters(page);
            await page.GetByTestId("media-filter-menu-all").ClickAsync();
            await Expect(page.Locator("#media-table-scroll")).ToContainTextAsync("Offline-library genre movie");
            queries.ShouldContain(query => query.Contains("audioLanguage=eng", StringComparison.Ordinal));
            queries.ShouldContain(query => query.Contains("audioLanguage=eng", StringComparison.Ordinal) && query.Contains("subtitleLanguage=nld", StringComparison.Ordinal));
            queries.ShouldContain(query => query.Contains("subtitleLanguage=nld", StringComparison.Ordinal) && !query.Contains("audioLanguage", StringComparison.Ordinal));
        });
    }

    [Test]
    public async Task ShouldKeepFavoritesSeparateFromAppliedFiltersAndShareLanguageFavorites()
    {
        var app = VisibilityApp();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await OpenFilters(page);
            var categories = new[] { ("genre", "33"), ("country", "33"), ("roles", "33"), ("audioLanguage", "eng") };
            foreach (var (category, id) in categories)
            {
                await Category(page, category).ClickAsync();
                var favorite = page.GetByTestId($"media-filter-favorite-{category}-{id}");
                await Expect(favorite).ToHaveAttributeAsync("aria-pressed", "false");
                await favorite.ClickAsync();
                await Expect(favorite).ToHaveAttributeAsync("aria-pressed", "true");
                await page.GetByTestId("media-filter-back").ClickAsync();
            }
            await Expect(page.Locator(".media-table-row--title")).ToHaveCountAsync(3);
            await Category(page, "audioLanguage").ClickAsync();
            await page.GetByTestId("media-filter-search").ClickAsync();
            await page.Locator(".media-filter-menu-list input").FillAsync("nld");
            await Expect(page.GetByTestId("media-filter-favorite-audioLanguage-eng")).ToHaveCountAsync(0);
            await page.GetByTestId("media-filter-language-audioLanguage-nld").ClickAsync();
            await Expect(page.Locator(".media-table-row--title")).ToHaveCountAsync(2);
            await OpenFilters(page);
            await page.GetByTestId("media-filter-menu-all").ClickAsync();
            await Expect(page.Locator(".media-table-row--title")).ToHaveCountAsync(3);
            await page.ReloadAsync();
            await OpenFilters(page);
            foreach (var (category, id) in categories.Append(("subtitleLanguage", "eng")))
            {
                await Category(page, category).ClickAsync();
                var first = page.Locator("[data-cy^=media-filter-favorite-]").First;
                await Expect(first).ToHaveAttributeAsync("data-cy", $"media-filter-favorite-{category}-{id}");
                await Expect(first).ToHaveAttributeAsync("aria-pressed", "true");
                if (category == "subtitleLanguage")
                {
                    await first.ClickAsync();
                    await Expect(first).ToHaveAttributeAsync("data-cy", "media-filter-favorite-subtitleLanguage-nld");
                }
                await page.GetByTestId("media-filter-back").ClickAsync();
            }
        });
    }

    [Test]
    public async Task ShouldShowRolesFavoriteAndKeyboardSearchAtMobileWidth()
    {
        var app = VisibilityApp();
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 667);
            await page.GotoAsync("/");
            await OpenFilters(page);
            await Category(page, "roles").ClickAsync();
            var favorite = page.GetByTestId("media-filter-favorite-roles-11");
            await Expect(favorite).ToBeVisibleAsync();
            var bounds = await favorite.BoundingBoxAsync();
            bounds.ShouldNotBeNull();
            bounds.X.ShouldBeGreaterThanOrEqualTo(0);
            (bounds.X + bounds.Width).ShouldBeLessThanOrEqualTo(320);
            await favorite.ClickAsync();
            await Expect(favorite).ToHaveAttributeAsync("aria-pressed", "true");
            var search = page.GetByTestId("media-filter-search");
            await search.ClickAsync();
            var input = page.Locator(".media-filter-menu-list input[aria-label]");
            await Expect(input).ToBeFocusedAsync();
            await input.FillAsync("No such option");
            await Expect(page.Locator(".media-filter-menu-list [role=status]")).ToContainTextAsync("No matching options found.");
            await input.PressAsync("Escape");
            await Expect(favorite).ToBeVisibleAsync();
            await Expect(input).ToHaveValueAsync("");
            await input.PressAsync("Escape");
            await Expect(search).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Escape");
            await Expect(page.Locator(".media-filter-menu-list")).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldRetainFavoriteActorWhenCatalogReusesItsId()
    {
        var actors = Enumerable.Range(0, 1000).Select(i => new Actor(i + 1, $"Actor {i:D4}")).ToArray();
        var app = VisibilityApp(actors);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await OpenFilters(page);
            await Category(page, "roles").ClickAsync();
            await Expect(page.GetByTestId("media-filter-roles-1")).ToBeVisibleAsync();
            var last = page.GetByTestId("media-filter-roles-1000");
            await Expect(last).ToHaveCountAsync(0);
            var options = page.GetByTestId("media-filter-options");
            await options.EvaluateAsync("el => el.scrollTop = el.scrollHeight");
            await page.GetByTestId("media-filter-favorite-roles-1000").ClickAsync();
            await options.EvaluateAsync("el => el.scrollTop = 0");
            await Expect(last).ToHaveTextAsync("Actor 0999");
            var firstActor = actors[0];
            var favoriteActor = actors[^1];
            actors[^1] = new(firstActor.Id, favoriteActor.Name);
            actors[0] = new(favoriteActor.Id, firstActor.Name);
            await page.ReloadAsync();
            await OpenFilters(page);
            await Category(page, "roles").ClickAsync();
            await Expect(page.GetByTestId("media-filter-favorite-roles-1")).ToHaveAttributeAsync("aria-pressed", "true");
            await Expect(page.GetByTestId("media-filter-favorite-roles-1000")).ToHaveAttributeAsync("aria-pressed", "false");
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId("media-filter-roles-1").ClickAsync(), r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("roleId=1"));
        });
    }

    [Test]
    [Arguments("Movie", "movies")]
    [Arguments("TvShow", "tvshows")]
    public async Task ShouldReturnDirectDetailsToOwningLibrary(string type, string route)
    {
        var app = new BrowserApp(mediaType: type);
        app.Media.Add(BrowserApp.Item(1, type, "Direct detail"));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync($"/{route}/1/details/1");
            await Expect(page.Locator(".media-title")).ToContainTextAsync("Direct detail");
            await page.Locator(".media-overview-bar button[aria-label='Back']").ClickAsync();
            await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == $"/{route}/1");
        });
    }

    [Test]
    public async Task ShouldNavigateOnlyFromTitleAndRestoreHomeTablePosition()
    {
        var app = VisibilityApp();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            var row = page.Locator(".media-table-row").Filter(new() { HasText = _genres[0].Name });
            await row.GetByRole(AriaRole.Checkbox).ClickAsync();
            new Uri(page.Url).AbsolutePath.ShouldBe("/");
            await row.Locator(".media-table-row--title").ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url("/movies/1/details/11"));
            await page.Locator(".media-overview-bar button[aria-label='Back']").ClickAsync();
            await Expect(row).ToBeVisibleAsync();
            new Uri(page.Url).AbsolutePath.ShouldBe("/");
            page.Url.ShouldContain("scrollIndex=1");
        });
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public async Task ShouldPreserveHomeLibraryScopesAcrossApproval(int count)
    {
        var app = VisibilityApp();
        var expected = _genres.Take(count).Select((genre, i) => new DownloadMediaDTO
        {
            PlexServerId = i + 1, PlexLibraryId = i + 1, MediaIds = [genre.Id], Type = PlexMediaType.Movie,
            Qualities = [], SelectionKind = null, KeepCompletedInDownloadFolder = false,
        }).ToArray();
        app.Post("/api/Download/preview", _ => BrowserApp.Result(new { previews = new[] { new { key = "1", title = "Selected movies", size = 100, type = "Movie", children = Array.Empty<object>(), qualities = Array.Empty<object>() } }, totalSize = 100, expanded = new { } }));
        app.Post("/api/Download/create", _ => BrowserApp.Result(new { movies = count, tvShows = 0, seasons = 0, episodes = 0, musicArtists = 0, musicAlbums = 0, musicTracks = 0, photoFolders = 0, photoImages = 0, otherVideos = 0, total = count }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            foreach (var (_, name) in _genres.Take(count)) await page.Locator(".media-table-row").Filter(new() { HasText = name }).GetByRole(AriaRole.Checkbox).ClickAsync();
            var preview = await page.RunAndWaitForResponseAsync(() => page.Locator("[data-cy=media-overview-bar-download-button]:visible").ClickAsync(), app.Url("/api/Download/preview"));
            var create = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync(), app.Url("/api/Download/create"));
            foreach (var response in new[] { preview, create })
                response.Request.PostDataJSON().ShouldNotBeNull().Deserialize<DownloadSelections>(JsonSerializerOptions.Web)!.ShouldMatch(expected);
        });
    }

    [Test]
    public async Task ShouldDropMovieGenreBeforeSwitchingToMusic()
    {
        var app = VisibilityApp();
        app.Get("/api/PlexMedia", ctx =>
        {
            var type = ctx.Request.Query["mediaType"].ToString();
            var genre = ctx.Request.Query["genreId"].ToString();
            var rows = type == "MusicArtist"
                ? new[] { BrowserApp.Item(11, type, "Jazz artist"), BrowserApp.Item(22, type, "Rock artist") }
                : app.Media.Where(x => genre.Length == 0 || x.Id.ToString() == genre).ToArray();
            return BrowserApp.Result(Statistics(rows, ctx));
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/?genreId=11");
            await Expect(page.Locator("[data-cy=media-filter-chip-genreId]:visible")).ToContainTextAsync("Owned-library genre");
            await page.Locator(".media-overview-bar-header__item").ClickAsync();
            var saved = page.WaitForResponseAsync(r => r.Request.Method == "PUT" && r.Url.EndsWith("/api/Settings", StringComparison.Ordinal) && r.Request.PostData!.Contains("MusicArtist"));
            var request = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("media-overview-type-MusicArtist").ClickAsync(), r => r.Url.Contains("/api/PlexMedia?") && r.Url.Contains("mediaType=MusicArtist"));
            request.Url.ShouldNotContain("genreId");
            await saved;
            await Expect(page.GetByText("Rock artist", new() { Exact = true })).ToBeVisibleAsync();
            await Expect(page.GetByTestId("media-filter-chip-genreId")).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await Expect(page.GetByText("Rock artist", new() { Exact = true })).ToBeVisibleAsync();
            var url = new Uri(page.Url);
            url.Query.ShouldNotContain("genreId");
        });
    }

    [Test]
    public async Task ShouldRetryOnlyFailedFilterOptions()
    {
        var app = VisibilityApp();
        await app.RunAsync(Browser, async page =>
        {
            var mediaReads = 0;
            var metadataReads = 0;
            page.Request += (_, r) =>
            {
                if (r.Url.Contains("/api/PlexMedia?")) Interlocked.Increment(ref mediaReads);
                if (r.Url.Contains("/metadata?")) Interlocked.Increment(ref metadataReads);
            };
            await page.RouteAsync("**/api/PlexLibrary/0/metadata-filter**", r => r.AbortAsync(), new() { Times = 1 });
            await page.GotoAsync("/");
            await OpenFilters(page);
            await Category(page, "audioLanguage").ClickAsync();
            await Expect(page.Locator(".media-filter-menu-list [role=alert]")).ToContainTextAsync("Could not load filter options.");
            await page.GetByTestId("media-filter-retry").ClickAsync();
            await Expect(page.GetByTestId("media-filter-language-audioLanguage-eng")).ToBeVisibleAsync();
            mediaReads.ShouldBe(1);
            metadataReads.ShouldBe(1);
            await Expect(page.Locator("#media-table-scroll")).ToContainTextAsync("Owned-library genre movie");
        });
    }

    [Test]
    public async Task ShouldDistinguishEmptyLanguagesFromLoadingInLibrary()
    {
        var app = new BrowserApp();
        app.Media.Add(BrowserApp.Item(1, "Movie", "Movie"));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/PlexLibrary/{id:int}/metadata-filter", async ctx =>
        {
            await release.Task.WaitAsync(ctx.RequestAborted);
            return BrowserApp.Filters() with { AudioLanguages = ["eng"] };
        });
        await app.RunAsync(Browser, async page =>
        {
            try
            {
                await page.GotoAsync("/movies/1");
                await OpenFilters(page);
                await Expect(Category(page, "subtitleLanguage")).ToBeVisibleAsync();
                await Category(page, "audioLanguage").ClickAsync();
                await Expect(page.GetByTestId("media-filter-loading")).ToBeVisibleAsync();
            }
            finally { release.TrySetResult(); }
            await Expect(page.GetByTestId("media-filter-language-audioLanguage-eng")).ToContainTextAsync("English");
            await page.GetByTestId("media-filter-back").ClickAsync();
            await Category(page, "subtitleLanguage").ClickAsync();
            await Expect(page.Locator(".media-filter-menu-list [role=status]")).ToContainTextAsync("No matching languages found.");
        });
    }
}
