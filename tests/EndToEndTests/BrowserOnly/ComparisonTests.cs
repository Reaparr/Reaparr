using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ComparisonTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldExposeMovieComparisonFiltersAndDetails()
    {
        var app = new BrowserApp(servers: 2);
        var movie = BrowserApp.Item(801, "Movie", "Comparison movie");
        movie.ComparisonId = 4;
        app.Media.Clear();
        app.Media.Add(movie);
        app.Get("/api/PlexMedia", _ => Task.FromResult<object?>(BrowserApp.Stats(app.Media)));
        app.Get("/api/PlexMedia/comparison-details/801", _ => Task.FromResult<object?>(new
        {
            plexMediaId = 801, type = "Movie", state = "HigherQuality",
            rows = new[] { new { plexMediaId = 801, plexLibraryId = 1, plexServerId = 1, type = "Movie", title = "Comparison movie", state = "HigherQuality", remoteQuality = "FullHD", ownedQuality = "HD", children = Array.Empty<object>() } },
        }));

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(app.Url("/"));
            await page.GetByTestId("media-overview-filter-btn").Filter(new() { Visible = true }).ClickAsync();
            await page.GetByTestId("media-filter-menu-category-comparisonState").ClickAsync();
            foreach (var state in new[] { "NotCompared", "Owned", "HigherQuality", "Missing" })
                await Expect(page.GetByTestId($"comparison-filter-option-{state}")).ToBeVisibleAsync();
            await page.Locator("body").PressAsync("Escape");
            await page.GetByTestId("comparison-chip-HigherQuality").ClickAsync();
            await Expect(page.GetByTestId("media-comparison-details-dialog")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("media-comparison-details-table")).ToContainTextAsync("Comparison movie");
            await Expect(page.GetByTestId("media-comparison-details-table")).ToContainTextAsync("720p");
            await Expect(page.GetByTestId("media-comparison-details-table")).ToContainTextAsync("1080p");
        });
    }

    [Test]
    public async Task ShouldPreservePartialTvEpisodeSelectionThroughQueueCreation()
    {
        var app = new BrowserApp(servers: 3, mediaType: "TvShow");
        var show = BrowserApp.Item(700, "TvShow", "Comparison show");
        show.ComparisonId = 6;
        app.Servers[0].Owned = true;
        app.Media.Clear();
        app.Media.Add(show);
        app.Get("/api/PlexMedia", _ => Task.FromResult<object?>(BrowserApp.Stats(app.Media)));
        app.Get("/api/PlexMedia/comparison-details/700", _ => Task.FromResult<object?>(new
        {
            plexMediaId = 700, type = "TvShow", state = "PartialAndHigherQuality",
            rows = new[] { new { plexMediaId = 80, plexLibraryId = 2, plexServerId = 2, type = "Season", title = "Season 1", state = "PartialAndHigherQuality",
                children = new[] {
                    ComparisonRow(81, 2, 2, "First missing", 3), ComparisonRow(82, 3, 3, "Upgrade", 4), ComparisonRow(83, 2, 2, "Last missing", 3),
                } } },
        }));
        static void AssertEpisodes(List<DownloadMediaDTO> commands, int[] expectedIds)
        {
            commands.Count.ShouldBe(expectedIds.Length);
            foreach (var id in expectedIds)
            {
                var command = commands.Single(item => item.MediaIds is [var episodeId] && episodeId == id);
                var source = id == 82 ? 3 : 2;
                command.PlexLibraryId.ShouldBe(source);
                command.PlexServerId.ShouldBe(source);
                command.Type.ShouldBe(PlexMediaType.Episode);
                command.Qualities.ShouldBeEmpty();
                command.KeepCompletedInDownloadFolder.ShouldBeFalse();
                command.SelectionKind.ShouldBeNull();
            }
        }

        var previewCount = 0;
        app.Post("/api/Download/preview", async context =>
        {
            var body = (await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>()).ShouldNotBeNull();
            int[] selected = Interlocked.Increment(ref previewCount) switch { 1 => [81, 82, 83], 2 => [82, 83], 3 => [82], _ => throw new InvalidOperationException("Unexpected episode preview") };
            AssertEpisodes(body.DownloadMedias, selected);
            var previews = selected.Select(id => new { key = id.ToString(), title = id switch { 81 => "First missing", 82 => "Upgrade", _ => "Last missing" }, type = "Episode", children = Array.Empty<object>(), size = 1024, qualities = Array.Empty<object>() }).ToArray();
            return new { previews, totalSize = previews.Length * 1024, expanded = new { } };
        });
        var created = 0;
        app.Get("/api/Download", _ => BrowserApp.Result(new
        {
            downloads = created == 0 ? Array.Empty<object>() : [new { id = 3, downloadableTasksCount = 1, downloads = new[]
                { Progress(Guid.Parse("00000000-0000-4000-8000-000000000082"), "Upgrade", "Queued", 0, []) } }],
            patchSequenceByServer = new { },
        }));
        app.Post("/api/Download/create", async context =>
        {
            var body = (await context.Request.ReadFromJsonAsync<CreateDownloadTasksRequest>()).ShouldNotBeNull();
            AssertEpisodes(body.DownloadMedias, [82]);
            body.CustomDestinationFolderPath.ShouldBeEmpty();
            body.DestinationFolderPathId.ShouldBeNull();
            Interlocked.Increment(ref created).ShouldBe(1);
            return new { movies = 0, tvShows = 1, seasons = 1, episodes = 1, total = 1 };
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(app.Url("/tvshows/1"));
            await page.GetByTestId("comparison-chip-PartialAndHigherQuality").ClickAsync();
            await Expect(page.GetByTestId("media-comparison-details-dialog")).ToBeVisibleAsync();
            var season = ComparisonRowLocator(page, "Season 1");
            await season.Locator("[data-cy^='media-comparison-details-download-']").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToContainTextAsync("Last missing");
            await page.GetByTestId("download-confirmation-cancel").ClickAsync();
            await season.Locator("button[data-pc-group-section='rowactionbutton']").ClickAsync();
            await ComparisonCheckbox(page, "Season 1").ClickAsync();
            await ComparisonCheckbox(page, "First missing").ClickAsync();
            await Expect(ComparisonCheckbox(page, "Season 1")).ToHaveAttributeAsync("aria-checked", "mixed");
            await page.GetByTestId("media-comparison-details-dialog-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToContainTextAsync("Upgrade");
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToContainTextAsync("Last missing");
            await Expect(page.GetByTestId("download-confirmation-dialog")).Not.ToContainTextAsync("First missing");
            await page.GetByTestId("download-confirmation-cancel").ClickAsync();
            await ComparisonCheckbox(page, "Last missing").ClickAsync();
            await Expect(ComparisonCheckbox(page, "Upgrade")).ToHaveAttributeAsync("aria-checked", "true");
            await page.GetByTestId("media-comparison-details-dialog-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToContainTextAsync("Upgrade");
            await Expect(page.GetByTestId("download-confirmation-dialog")).Not.ToContainTextAsync("missing");
            previewCount.ShouldBe(3);
            created.ShouldBe(0);
            var snapshot = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync(), app.Url("/api/Download"));
            (await snapshot.JsonAsync()).ShouldNotBeNull().GetProperty("value").GetProperty("downloads")[0].GetProperty("id").GetInt32().ShouldBe(3);
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToHaveCountAsync(0);
            created.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldKeepTvDownloadParentsPartialUntilLastEpisodeIsCleared()
    {
        var app = new BrowserApp(mediaType: "TvShow");
        var showId = Guid.Parse("00000000-0000-0000-0000-000000000101");
        var seasonId = Guid.Parse("00000000-0000-0000-0000-000000000102");
        var firstId = Guid.Parse("00000000-0000-0000-0000-000000000103");
        var lastId = Guid.Parse("00000000-0000-0000-0000-000000000104");
        app.Get("/api/Download", _ => BrowserApp.Result(new { downloads = new[] { new { id = 1, downloadableTasksCount = 1, downloads = new[]
        {
            Progress(showId, "Show", "Downloading", 20, [Progress(seasonId, "Season 1", "Downloading", 20, [Progress(firstId, "Episode 1", "Downloading", 20, []), Progress(lastId, "Episode 2", "Downloading", 20, [])])]),
        } } }, patchSequenceByServer = new { } }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(app.Url("/downloads"));
            var show = page.GetByTestId($"column-title-{showId}").Locator("xpath=ancestor::tr");
            var season = page.GetByTestId($"column-title-{seasonId}").Locator("xpath=ancestor::tr");
            var selection = (Guid id) => page.GetByTestId($"column-title-{id}").Locator("xpath=ancestor::tr").GetByRole(AriaRole.Checkbox);
            await selection(showId).ClickAsync();
            await show.Locator("button[data-pc-group-section='rowactionbutton']").ClickAsync();
            await season.Locator("button[data-pc-group-section='rowactionbutton']").ClickAsync();
            await selection(firstId).ClickAsync();
            await Expect(selection(showId)).ToHaveAttributeAsync("aria-checked", "mixed");
            await Expect(selection(seasonId)).ToHaveAttributeAsync("aria-checked", "mixed");
            await selection(lastId).ClickAsync();
            foreach (var id in new[] { showId, seasonId, firstId, lastId }) await Expect(selection(id)).ToHaveAttributeAsync("aria-checked", "false");
        });
    }

    private static object Progress(Guid id, string title, string status, decimal percentage, object[] children) => new
    {
        id, title, mediaType = "TvShow", status, percentage, dataReceived = 100L, dataTotal = 500L,
        downloadSpeed = 1024, timeRemaining = 4, mediaId = (int?)null, plexLibraryId = (int?)null, children,
    };

    private static ILocator ComparisonRowLocator(IPage page, string title) => page.Locator("[data-cy^='media-comparison-details-title-']").Filter(new() { HasText = title }).Locator("xpath=ancestor::tr");

    private static ILocator ComparisonCheckbox(IPage page, string title) => ComparisonRowLocator(page, title).GetByRole(AriaRole.Checkbox);

    private static object ComparisonRow(int id, int library, int server, string title, int state) => new
    {
        plexMediaId = id, plexLibraryId = library, plexServerId = server, type = "Episode", title,
        state = state == 4 ? "HigherQuality" : "Missing", remoteQuality = "FullHD",
        ownedQuality = state == 4 ? "HD" : "None", children = Array.Empty<object>(),
    };
}
