using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class PhotoSelectionTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }


    [Test]
    public async Task ShouldKeepClearAuthoritativeOverPendingSelectAll()
    {
        var app = new BrowserApp(mediaType: "PhotoAlbum");
        app.Media.Add(BrowserApp.Item(501, "Image", "Photo 501"));
        app.Media.Add(BrowserApp.Item(502, "Image", "Photo 502"));
        app.Libraries[0].Type = PlexMediaType.PhotoAlbum;
        app.Libraries[0].Title = "Photo library";
        var assets = new { items = new[]
        {
            new { id = 501, plexServerId = 1, plexLibraryId = 1, plexServerName = "Server 1", plexLibraryTitle = "Photo library", title = "Photo 501", assetKind = "Image", hasThumbnail = false, plexApiRatingKey = 501, plexApiMetaDataKey = 501, originalFilename = "501.jpg", size = 2048, container = "jpg", width = 6000, height = 4000 },
            new { id = 502, plexServerId = 1, plexLibraryId = 1, plexServerName = "Server 1", plexLibraryTitle = "Photo library", title = "Photo 502", assetKind = "Image", hasThumbnail = false, plexApiRatingKey = 502, plexApiMetaDataKey = 502, originalFilename = "502.jpg", size = 2048, container = "jpg", width = 6000, height = 4000 },
        }, page = 1, pageSize = 100, totalCount = 2, totalBytes = 4096 };
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = false;
        app.Get("/api/PlexPhoto/assets", async ctx =>
        {
            if (hold && pending.TrySetResult()) await release.Task.WaitAsync(ctx.RequestAborted);
            return assets;
        });
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}/image", _ => BrowserApp.Result(Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='6000' height='4000'/>", "image/svg+xml")));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/photos/1?view=assets");
            await page.GetByTestId("change-view-mode-btn").ClickAsync();
            await page.GetByTestId("view-mode-table-btn").ClickAsync();
            var row = page.GetByTestId("photo-overview-table").GetByRole(AriaRole.Row).Filter(new() { HasText = "Photo 501" });
            await row.GetByRole(AriaRole.Checkbox).ClickAsync();
            var selectAll = page.GetByTestId("photo-select-all");
            await Expect(selectAll).ToHaveAttributeAsync("aria-checked", "mixed");
            hold = true;
            try
            {
                var firstSelection = await page.RunAndWaitForRequestAsync(() => selectAll.ClickAsync(),
                    request => request.Method == "GET" && new Uri(request.Url).AbsolutePath == "/api/PlexPhoto/assets");
                await pending.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var clear = page.GetByTestId("media-overview-bar-clear-selection-button");
                await clear.ClickAsync();
                await Expect(page.GetByTestId("photo-overview-list")).ToHaveAttributeAsync("aria-busy", "false");
                release.TrySetResult();
                await BrowserApp.WaitForRequestSettlementAsync(page, firstSelection);
                var table = page.GetByTestId("photo-overview-table");
                await Expect(selectAll).ToHaveAttributeAsync("aria-checked", "false");
                await Expect(table.Locator("tbody [role=checkbox][aria-checked=false]")).ToHaveCountAsync(2);
                await Expect(clear).ToHaveCountAsync(0);
                await selectAll.ClickAsync();
                await Expect(selectAll).ToHaveAttributeAsync("aria-checked", "true");
                await Expect(table.Locator("tbody [role=checkbox][aria-checked=true]")).ToHaveCountAsync(2);
            }
            finally { release.TrySetResult(); }
        });
    }
}
