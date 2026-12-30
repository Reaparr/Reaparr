using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class VersionSelectionTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    [Arguments("Movie")]
    [Arguments("Episode")]
    public async Task ShouldKeepRowAndCheckboxDownloadsAutomatic(string type)
    {
        var movie = type == "Movie";
        var app = new BrowserApp(mediaType: movie ? "Movie" : "TvShow");
        var item = BrowserApp.Item(801, type, "Two versions");
item.Qualities = [Quality(81, type, "HD"), Quality(82, type, "UHD_4K")];
        if (movie)
        {
            item.SortIndex = 1;
            app.Media.Add(item);
        }
        else
        {
            item.ParentId = 901;
item.EpisodeNumber = 1;
item.SeasonNumber = 1;
            var season = BrowserApp.Item(901, "Season", "Season 1");
            var sibling = BrowserApp.Item(802, "Episode", "Other episode");
            sibling.ParentId = 901;
sibling.EpisodeNumber = 2;
season.Children = [item, sibling];
season.SeasonNumber = 1;
season.ChildCount = 2;
season.ParentId = 915;
            var show = BrowserApp.Item(915, "TvShow", "Show");
            show.Children = [season];
show.ChildCount = 1;
show.GrandChildCount = 2;
            app.Media.Add(show);
        }
        var previewCount = 0;
        var created = 0;
        app.Get("/api/Download", _ => BrowserApp.Result(new
        {
            downloads = created == 0 ? Array.Empty<object>() : [new { id = 1, downloadableTasksCount = 1, downloads = new[] { new
            {
                id = "00000000-0000-4000-8000-000000000081", mediaType = type, title = "Two versions", status = "Queued",
                percentage = 0, dataReceived = 0, dataTotal = 1024, downloadSpeed = 0, timeRemaining = 0, children = Array.Empty<object>(),
            } } }], patchSequenceByServer = new { },
        }));
        app.Post("/api/Download/preview", async context =>
        {
            var body = await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>();
var first = Interlocked.Increment(ref previewCount) == 1;
CheckSelection(body!, type, movie && first ? Quality(81, type, "HD") : null);
            var command = body!.DownloadMedias.Single();
var selected = command.Qualities.Count == 0 ? 82 : command.Qualities[0].DataId;
            return new { previews = new[] { new { key = selected.ToString(), title = "Two versions", type, size = 1024, children = Array.Empty<object>(), qualities = new[] { Quality(selected, type, selected == 81 ? "HD" : "UHD_4K") } } }, totalSize = 1024, expanded = new { } };
        });
        app.Post("/api/Download/create", async context =>
        {
            CheckSelection((await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>())!, type, null);
            Interlocked.Increment(ref created).ShouldBe(1);
            return new { movies = movie ? 1 : 0, episodes = movie ? 0 : 1, total = 1 };
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(app.Url(movie ? "/movies/1" : "/tvshows/1/details/915"));
            if (movie)
            {
                await page.Locator(".media-poster-quality-bar .hover-expand-chip").First.ClickAsync();
                await Expect(page.GetByTestId("column-title-81")).ToBeVisibleAsync();
                await page.GetByTestId("download-confirmation-cancel").ClickAsync();
                await page.GetByTestId("change-view-mode-btn").ClickAsync();
                await page.GetByTestId("view-mode-table-btn").ClickAsync();
                await page.GetByTestId("media-table-row-0").GetByRole(AriaRole.Checkbox).ClickAsync();
            }
            else
            {
                await page.Locator(".q-item").Filter(new() { Has = page.GetByTestId("media-list-child-checkbox-901") }).Last.ClickAsync();
                await page.GetByRole(AriaRole.Row, new() { Name = "Two versions" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            }
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            await Expect(page.GetByTestId("column-title-82")).ToBeVisibleAsync();
            await page.GetByTestId("download-confirmation-cancel").ClickAsync();
            var download = movie
                ? page.GetByTestId("media-table-row-0").GetByRole(AriaRole.Button)
                : page.GetByRole(AriaRole.Row, new() { Name = "Two versions" }).GetByRole(AriaRole.Button, new() { Name = "Download", Exact = true });
            await download.ClickAsync();
            await Expect(page.GetByTestId("column-title-82")).ToBeVisibleAsync();
            created.ShouldBe(0);
            var queue = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync(), app.Url("/api/Download"));
            var snapshot = JsonSerializer.Deserialize<ResultDTO<DownloadSnapshotDTO>>(await queue.BodyAsync(), DefaultJsonSerializerOptions.ConfigStandard)!.Value!;
            snapshot.Downloads[0].Downloads[0].Title.ShouldBe("Two versions");
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToHaveCountAsync(0);
            created.ShouldBe(1);
            previewCount.ShouldBe(movie ? 3 : 2);
        });
    }

    [Test]
    public async Task ShouldReplaceSingleFileWithMultipartVersionForPreviewAndCreation()
    {
        var app = new BrowserApp();
        var movie = BrowserApp.Item(801, "Movie", "Multipart movie");
        movie.MediaData =
[
    FileData(501, "single.mkv", 3), FileData(502, "part1.mkv", 4), FileData(503, "part2.mkv", 4),
];
        app.Media.Add(movie);
        app.Post("/api/Download/preview", async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>();
            CheckSelection(request!, "Movie", Quality(502, "Movie", "FullHD"));
            return new { previews = new[] { new { key = "801", title = "Multipart movie", type = "Movie", size = 2000, children = Array.Empty<object>(), qualities = Array.Empty<object>() } }, totalSize = 2000, expanded = new { } };
        });
        app.Post("/api/Download/create", async context =>
        {
            CheckSelection((await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>())!, "Movie", Quality(502, "Movie", "FullHD"));
            return new { movies = 1, total = 1 };
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync(app.Url("/movies/1/details/801"));
            var single = page.GetByRole(AriaRole.Row, new() { Name = "single.mkv" }).GetByRole(AriaRole.Checkbox);
            var multipart = page.GetByRole(AriaRole.Row, new() { Name = "part1.mkv + part2.mkv" }).GetByRole(AriaRole.Checkbox);
            await single.ClickAsync();
            await multipart.ClickAsync();
            await Expect(single).ToHaveAttributeAsync("aria-checked", "false");
            await Expect(multipart).ToHaveAttributeAsync("aria-checked", "true");
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToBeVisibleAsync();
            var created = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync(), app.Url("/api/Download/create"));
            created.Status.ShouldBe(200);
        });
    }

    private static void CheckSelection(DownloadPreviewRequest body, string type, PlexMediaQualityDTO? quality)
    {
        var selection = body.DownloadMedias.Single();
        selection.MediaIds.ShouldBe(new[] { 801 });
        selection.Type.ShouldBe(Enum.Parse<PlexMediaType>(type));
        selection.PlexServerId.ShouldBe(1);
        selection.PlexLibraryId.ShouldBe(1);
        selection.Qualities.ShouldBe(quality is null ? Array.Empty<PlexMediaQualityDTO>() : [quality]);
        selection.SelectionKind.ShouldBeNull();
        selection.KeepCompletedInDownloadFolder.ShouldBeFalse();
        body.CustomDestinationFolderPath.ShouldBeEmpty();
        body.DestinationFolderPathId.ShouldBeNull();
    }

    private static PlexMediaQualityDTO Quality(int dataId, string type, string videoQuality) => new()
{
    MediaId = 801, DataId = dataId, MediaDataType = Enum.Parse<PlexMediaType>(type),
    VideoQuality = Enum.Parse<VideoQuality>(videoQuality), AudioQuality = AudioQuality.None,
};

private static BrowserMediaData FileData(int id, string name, int quality) => new()
{
    Id = id, FileName = name, PlexApiPartId = id + 400, PlexApiMediaId = quality,
    Size = 1000, Duration = 60000, VideoCodec = "h264", VideoQuality = "FullHD",
    AudioQuality = "None", AudioCodec = "aac",
};
}
