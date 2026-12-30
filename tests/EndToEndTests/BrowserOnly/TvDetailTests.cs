using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class TvDetailTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static BrowserApp FullSeries()
    {
        var app = new BrowserApp(mediaType: "TvShow");
        var show = BrowserApp.Item(912, "TvShow", "Test television series");
        for (var i = 0; i < 5; i++)
        {
            var season = BrowserApp.Item(913 + i, "Season", $"Season {i + 1}");
            season.ParentId = 912;
season.ChildCount = 10;
            for (var j = 0; j < 10; j++)
            {
                var episode = BrowserApp.Item(1000 + i * 10 + j, "Episode", $"Episode {j + 1}");
                episode.ParentId = 913 + i;
season.Children.Add(episode);
            }
            show.Children.Add(season);
        }
        show.ChildCount = 5;
show.GrandChildCount = 50;
        app.Media.Add(show);
        return app;
    }

    private sealed record ShowFixture(BrowserApp App, Func<DownloadRequest?> PreviewRequest, Func<DownloadRequest?> CreateRequest);

    private static ShowFixture Show(bool confirmEpisode = false)
    {
        var app = new BrowserApp(mediaType: "TvShow");
        app.Settings.ConfirmationSettings.AskDownloadEpisodeConfirmation = confirmEpisode;
app.Settings.ConfirmationSettings.AskDownloadSeasonConfirmation = false;
        var show = BrowserApp.Item(912, "TvShow", "Test television series");
        var season = BrowserApp.Item(913, "Season", "Season 1");
        var partial = BrowserApp.Item(916, "Season", "Season 2");
        var episode = BrowserApp.Item(914, "Episode", "Only this episode");
        season.ParentId = 912;
season.Children = [BrowserApp.Item(915, "Episode", "Other episode"), BrowserApp.Item(917, "Episode", "Season finale")];
season.ChildCount = 2;
partial.ParentId = 912;
partial.Children = [episode, BrowserApp.Item(918, "Episode", "Not selected")];
partial.ChildCount = 2;
episode.ParentId = 916;
show.Children = [season, partial];
show.ChildCount = 2;
show.GrandChildCount = 4;
        app.Media.Add(show);
        app.Libraries[0].Count = 1;
        app.Get("/api/PlexMedia/detail/912", _ => BrowserApp.Result(show));
        DownloadRequest? previewRequest = null;
        DownloadRequest? createRequest = null;
        var queued = false;
        var rows = new[]
        {
            DownloadQueueTests.Progress(Guid.Parse("90909090-9090-4090-8090-909090909090"), "Season 1", "Queued", 0, 0, 1024, 913, 1, "Season"),
            DownloadQueueTests.Progress(Guid.Parse("91919191-9191-4191-8191-919191919191"), "Only this episode", "Queued", 0, 0, 1024, 914, 1, "Episode"),
        };
        app.Get("/api/Download", _ => BrowserApp.Result(new { downloads = queued ? new[] { new { id = 1, downloadableTasksCount = 2, downloads = rows } } : [], patchSequenceByServer = new { } }));
        app.Post("/api/Download/preview", async ctx =>
        {
            previewRequest = new(await ctx.Request.ReadFromJsonAsync<JsonElement>());
            previewRequest.Body.DownloadMedias.Count.ShouldBe(2);
            return new { previews = new[] { new { key = "913", title = "Season 1", type = "Season", size = 1024, children = Array.Empty<object>(), qualities = Array.Empty<object>() }, new { key = "914", title = "Only this episode", type = "Episode", size = 1024, children = Array.Empty<object>(), qualities = Array.Empty<object>() } }, totalSize = 2048, expanded = new { } };
        });
        app.Post("/api/Download/create", async ctx =>
        {
            createRequest.ShouldBeNull();
            createRequest = new(await ctx.Request.ReadFromJsonAsync<JsonElement>());
            createRequest.Body.DownloadMedias.Count.ShouldBe(2);
            queued = true;
            return new { movies = 0, tvShows = 1, seasons = 2, episodes = 3, musicArtists = 0, musicAlbums = 0, musicTracks = 0, photoFolders = 0, photoImages = 0, otherVideos = 0, total = 3 };
        });
        return new ShowFixture(app, () => previewRequest, () => createRequest);
    }

    [Test]
    public async Task ShouldSelectTheShowFromItsRootCheckbox()
    {
        var app = FullSeries();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/tvshows/1/details/912");
            var root = page.GetByTestId("media-list-root-checkbox");
            await Expect(root).ToBeVisibleAsync();
            await root.ClickAsync();
            await Expect(root).ToHaveAttributeAsync("aria-checked", "true");
            await Expect(page.GetByTestId("media-overview-bar-download-button")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("media-list-root-total-selected-count")).ToContainTextAsync("50");
        });
    }

    [Test]
    public async Task ShouldKeepTvDetailHeaderInsideSupportedViewports()
    {
        var app = FullSeries();
        await app.RunAsync(Browser, async page =>
        {
            foreach (var (width, height) in new[] { (320, 568), (568, 320), (768, 1024), (1280, 800) })
            {
                await page.SetViewportSizeAsync(width, height);
                await page.GotoAsync("/tvshows/1/details/912");
                var header = page.Locator(".media-detail-header");
                await Expect(header).ToBeVisibleAsync();
                (await page.Locator(".media-info-container").EvaluateAsync<bool>("el => { const r = el.getBoundingClientRect(); return r.left >= 0 && r.right <= innerWidth; }")).ShouldBeTrue();
                (await header.EvaluateAsync<bool>("el => { const r = el.getBoundingClientRect(); return r.left >= 0 && r.right <= innerWidth && el.scrollWidth <= el.clientWidth + 1; }")).ShouldBeTrue();
                (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1")).ShouldBeTrue();
            }
        });
    }

    [Test]
    public async Task ShouldShowEpisodeControlsWithoutMobileOverflow()
    {
        var app = FullSeries();
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/tvshows/1/details/912");
            var root = page.GetByTestId("media-list-root-checkbox");
            await Expect(root).ToBeVisibleAsync();
            await Expect(page.Locator("[data-cy^='media-list-child-checkbox-']").First).ToBeVisibleAsync();
            var season = page.GetByTestId("media-list-child-checkbox-913");
            foreach (var control in new[] { root, season })
            {
                (await control.GetAttributeAsync("aria-label")).ShouldNotBeNullOrEmpty();
                var box = (await control.BoundingBoxAsync())!;
                Math.Min(box.Width, box.Height).ShouldBeGreaterThanOrEqualTo(44f);
            }
            await page.Locator(".q-item:has([data-cy=media-list-child-checkbox-913])").Last.ClickAsync();
            var cards = page.Locator("[data-cy=media-q-table-mobile-card]:visible");
            await Expect(cards).ToHaveCountAsync(10);
            (await cards.EvaluateAllAsync<bool>("els => els.every(el => {const r=el.getBoundingClientRect(); return r.left>=0 && r.right<=320;})")).ShouldBeTrue();
            var buttons = page.Locator("[data-cy=media-q-table-mobile-download]:visible");
            await Expect(buttons).ToHaveCountAsync(10);
            (await buttons.EvaluateAllAsync<bool>("els => els.every(el => {const r=el.getBoundingClientRect(); return r.width>=44 && r.height>=44 && r.right<=320;})")).ShouldBeTrue();
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1")).ShouldBeTrue();
        });
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldConfirmMixedSeasonAndEpisodeSelectionOnlyWhenEpisodePreferenceRequiresIt(bool confirmEpisode)
    {
        var fixture = Show(confirmEpisode);
        var app = fixture.App;
        await app.RunAsync(Browser, async page =>
        {
            var previews = 0;
            page.Request += (_, r) => { if (r.Url == app.Url("/api/Download/preview")) Interlocked.Increment(ref previews); };
            await page.GotoAsync("/tvshows/1/details/912");
            await page.GetByTestId("media-list-child-checkbox-913").ClickAsync();
            await page.Locator(".q-item:has([data-cy=media-list-child-checkbox-916])").Last.ClickAsync();
            await page.Locator("tr").Filter(new() { HasText = "Only this episode" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            await Expect(page.GetByTestId("media-list-root-total-selected-count")).ToContainTextAsync("3");
            var createResponseTask = page.WaitForResponseAsync(response => response.Url.Contains("/api/Download/create", StringComparison.Ordinal));
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            if (confirmEpisode)
            {
                await Expect(page.GetByTestId("download-confirmation-dialog")).ToContainTextAsync("Only this episode");
                var originalPreview = fixture.PreviewRequest().ShouldNotBeNull();
                await page.GetByTestId("download-confirmation-cancel").ClickAsync();
                await Expect(page.GetByTestId("download-confirmation-submit")).ToHaveCountAsync(0);
                await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
                await Expect(page.GetByTestId("download-confirmation-dialog")).ToContainTextAsync("Only this episode");
                JsonElement.DeepEquals(originalPreview.Payload, fixture.PreviewRequest().ShouldNotBeNull().Payload).ShouldBeTrue();
                fixture.CreateRequest().ShouldBeNull();
                await page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync();
            }
            else
                await Expect(page.GetByTestId("download-confirmation-submit")).ToHaveCountAsync(0);

            var response = await createResponseTask;
            previews.ShouldBe(confirmEpisode ? 2 : 0);
            response.Ok.ShouldBeTrue();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToHaveCountAsync(0);
            await page.GotoAsync("/downloads");
            await Expect(page.GetByTestId("column-title-90909090-9090-4090-8090-909090909090")).ToHaveTextAsync("Season 1");
            await Expect(page.GetByTestId("column-title-91919191-9191-4191-8191-919191919191")).ToHaveTextAsync("Only this episode");
            var preview = fixture.PreviewRequest();
            var create = fixture.CreateRequest();
            create.ShouldNotBeNull();
            if (confirmEpisode)
                preview.ShouldNotBeNull();
            else
                preview.ShouldBeNull();
            foreach (var request in new[] { preview, create }.OfType<DownloadRequest>())
            {
                var selections = request.Body.DownloadMedias;
                selections.Select(item => item.Type).ShouldBe(new[] { PlexMediaType.Season, PlexMediaType.Episode });
                selections.SelectMany(item => item.MediaIds).ShouldBe(new[] { 913, 914 });
                selections.ShouldAllBe(item => item.PlexLibraryId == 1);
                selections.ShouldAllBe(item => item.PlexServerId == 1);
                selections.ShouldAllBe(item => item.Qualities.Count == 0);
                request.Body.DestinationFolderPathId.ShouldBeNull();
                selections.ShouldAllBe(item => item.SelectionKind == null && !item.KeepCompletedInDownloadFolder);
                request.Body.CustomDestinationFolderPath.ShouldBeEmpty();
            }
        });
    }
}
