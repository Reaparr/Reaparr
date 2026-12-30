using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class PhotoDownloadTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    internal static async Task<DownloadRequest> Request(IPage page, string action, Func<Task> click)
    {
        var response = await page.RunAndWaitForResponseAsync(click, r => r.Url.EndsWith($"/api/Download/{action}", StringComparison.Ordinal));
        response.Status.ShouldBe(200);
        return new DownloadRequest(response.Request.PostDataJSON().ShouldNotBeNull());
    }

    internal static void CheckSelection(DownloadMediaDTO selection, int id, PhotoItemKind kind, int library = 1)
    {
        selection.PlexServerId.ShouldBe(1);
        selection.PlexLibraryId.ShouldBe(library);
        selection.Type.ShouldBe(kind == PhotoItemKind.Asset ? PlexMediaType.PhotoImage : PlexMediaType.PhotoAlbum);
        selection.SelectionKind.ShouldBe(kind);
        selection.MediaIds.Single().ShouldBe(id);
        selection.Qualities.ShouldBeEmpty();
    }

    private static async Task Approve(IPage page, DownloadRequest preview)
    {
        var submit = page.GetByTestId("download-confirmation-submit");
        var create = await Request(page, "create", () => submit.Locator("button").First.ClickAsync());
        JsonElement.DeepEquals(create.Payload, preview.Payload).ShouldBeTrue();
        await Expect(submit).ToHaveCountAsync(0);
    }

    private static BrowserApp Setup(bool mixed = false, bool keepCompleted = false)
    {
        var app = new BrowserApp(mediaType: "PhotoAlbum");
        var album = new PhotoAlbumBrowseDTO
        {
            Id = 301, PlexServerId = 1, PlexLibraryId = 1, PlexServerName = "Server 1", PlexLibraryTitle = "Photos",
            Title = "Downloadable album", HasThumbnail = false, PlexApiRatingKey = 301, PlexApiMetaDataKey = 301, AssetCount = 1, AssetBytes = 2048,
        };
        app.Libraries[0].Title = "Photos";
        app.Folders[4].Directory = "/Photos";
        app.Libraries[0].DefaultDestinationId = 42;
        app.Settings.ConfirmationSettings.AskDownloadPhotoAlbumConfirmation = true;
        app.Settings.ConfirmationSettings.AskDownloadPhotoImageConfirmation = false;
        app.Settings.DownloadManagerSettings.KeepCompletedInDownloadFolder = keepCompleted;
        List<PhotoAlbumBrowseDTO> albums = [album];
        if (mixed)
        {
            var library = app.AddLibrary(1, "PhotoAlbum");
            library.DefaultDestinationId = 5;
            albums.Add(album with { Id = 302, PlexLibraryId = library.Id, PlexLibraryTitle = "Photos 2", Title = "Second album", PlexApiRatingKey = 302, PlexApiMetaDataKey = 302 });
        }
        app.Folders.Add(new FolderPathDTO { Id = 42, FolderType = FolderType.PhotosFolder, MediaType = PlexMediaType.PhotoAlbum, DisplayName = "Removed photo destination", Directory = "/OldPhotos", IsDefault = false, IsValid = true });
        app.Get("/api/PlexPhoto/albums", _ => BrowserApp.Result(new { items = albums, page = 1, pageSize = 100, totalCount = albums.Count, totalAssetBytes = albums.Count * 2048 }));
        app.Get("/api/PlexPhoto/assets", _ => BrowserApp.Result(new { items = Array.Empty<object>(), page = 1, pageSize = 100, totalCount = 0, totalBytes = 0 }));
        app.Get("/api/PlexPhoto/assets/search", _ => BrowserApp.Result(new { items = Array.Empty<object>(), page = 1, pageSize = 100, totalCount = 0, totalBytes = 0 }));
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}/image", _ => BrowserApp.Result(Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='1920' height='1080'/>", "image/svg+xml")));
        app.Post("/api/Download/preview", _ => BrowserApp.Result(new { previews = new[] { new { key = "album-301", title = "Downloadable album", type = "PhotoAlbum", size = 2048, qualities = Array.Empty<object>(), children = Array.Empty<object>() } }, totalSize = 2048, expanded = new { } }));
        app.Post("/api/Download/create", _ => BrowserApp.Result(new { movies = 0, tvShows = 0, seasons = 0, episodes = 0, musicArtists = 0, musicAlbums = 0, musicTracks = 0, photoFolders = 1, photoImages = 1, otherVideos = 0, total = 2 }));
        return app;
    }

    private static async Task SelectAlbum(IPage page, string title)
    {
        await page.GetByTestId("change-view-mode-btn").ClickAsync();
        await page.GetByTestId("view-mode-table-btn").ClickAsync();
        await page.GetByTestId("photo-overview-table").GetByRole(AriaRole.Row).Filter(new() { HasText = title }).GetByRole(AriaRole.Checkbox).ClickAsync();
        await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
    }

    [Test]
    public async Task ShouldSubmitExplicitAlbumSelectionWithoutLegacyQualities()
    {
        var app = Setup();
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos");
            var preview = await Request(page, "preview", () => SelectAlbum(page, "Downloadable album"));
            CheckSelection(preview.Body.DownloadMedias.Single(), 301, PhotoItemKind.Album);
            preview.Body.DestinationFolderPathId.ShouldBeNull();
            await Expect(page.Locator(".download-confirmation-destination-path")).ToContainTextAsync("/OldPhotos");
            await Approve(page, preview);
            await page.GetByTestId("change-view-mode-btn").ClickAsync();
            await page.GetByTestId("view-mode-poster-btn").ClickAsync();
            await Expect(page.GetByTestId("photo-album-1-301")).ToBeVisibleAsync();
        });
    }

    [Test]
    public async Task ShouldRequireConfirmationForAlbumAfterOptedOutImageAndKeepDestinationChoice()
    {
        var app = Setup(keepCompleted: true);
        var image = new PhotoAssetBrowseDTO
        {
            Id = 501, PlexServerId = 1, PlexLibraryId = 1, PlexServerName = "Server 1", PlexLibraryTitle = "Photos",
            Title = "Beach photo", AssetKind = PhotoAssetKind.Image, HasThumbnail = false, PlexApiRatingKey = 501, PlexApiMetaDataKey = 501,
            OriginalFilename = "beach.jpg", Size = 1024, Container = "jpg", Width = null, Height = null, Duration = null, RelativeFolderPath = null, SourceRootTitle = null,
        };
        app.Get("/api/PlexPhoto/assets", _ => BrowserApp.Result(new { items = new[] { image }, page = 1, pageSize = 100, totalCount = 1, totalBytes = 1024 }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos?view=assets");
            await page.GetByTestId("change-view-mode-btn").ClickAsync();
            await page.GetByTestId("view-mode-table-btn").ClickAsync();
            await page.GetByTestId("photo-overview-table").GetByRole(AriaRole.Row).Filter(new() { HasText = "Beach photo" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            await page.GetByTestId("change-view-mode-btn").ClickAsync();
            await page.GetByTestId("view-mode-albums-btn").ClickAsync();
            await page.GetByTestId("photo-overview-table").GetByRole(AriaRole.Row).Filter(new() { HasText = "Downloadable album" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            var creates = 0;
            page.Request += (_, r) => { if (r.Url.EndsWith("/api/Download/create", StringComparison.Ordinal)) Interlocked.Increment(ref creates); };
            var download = page.GetByTestId("media-overview-bar-download-button");
            var first = await Request(page, "preview", () => download.ClickAsync());
            var selections = first.Body.DownloadMedias;
            selections.Count.ShouldBe(2);
            CheckSelection(selections[0], 501, PhotoItemKind.Asset);
            CheckSelection(selections[1], 301, PhotoItemKind.Album);
            var label = page.Locator(".download-confirmation-destination");
            await Expect(label).ToContainTextAsync("Completed files stay in the download folder");
            await Expect(label).ToContainTextAsync("/OldPhotos");
            await page.GetByTestId("download-confirmation-cancel").ClickAsync();
            var submit = page.GetByTestId("download-confirmation-submit");
            await Expect(submit).ToHaveCountAsync(0);
            creates.ShouldBe(0);
            await Request(page, "preview", () => download.ClickAsync());
            await submit.Locator("button").Last.ClickAsync();
            var approved = await Request(page, "preview", () => page.GetByTestId("download-confirmation-destination-5").ClickAsync());
            approved.Body.DestinationFolderPathId.ShouldBe(5);
            JsonElement.DeepEquals(approved.Selections, first.Selections).ShouldBeTrue();
            foreach (var item in selections) item.KeepCompletedInDownloadFolder.ShouldBeTrue();
            await page.SetViewportSizeAsync(390, 844);
            await Expect(label).ToContainTextAsync("/Photos");
            await Expect(label).ToContainTextAsync("Completed files stay in the download folder");
            (await label.EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth")).ShouldBeTrue();
            await Approve(page, approved);
            creates.ShouldBe(1);
        });
    }

    [Test]
    public async Task ShouldPreserveDistinctLibraryDestinationsForCombinedAlbumDownload()
    {
        var app = Setup(mixed: true);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos");
            await page.GetByTestId("change-view-mode-btn").ClickAsync();
            await page.GetByTestId("view-mode-table-btn").ClickAsync();
            var rows = page.GetByTestId("photo-overview-table").GetByRole(AriaRole.Row);
            await rows.Filter(new() { HasText = "Downloadable album" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            await rows.Filter(new() { HasText = "Second album" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            var preview = await Request(page, "preview", () => page.GetByTestId("media-overview-bar-download-button").ClickAsync());
            preview.Body.DestinationFolderPathId.ShouldBeNull();
            var selections = preview.Body.DownloadMedias;
            selections.Count.ShouldBe(2);
            CheckSelection(selections[0], 301, PhotoItemKind.Album);
            CheckSelection(selections[1], 302, PhotoItemKind.Album, 2);
            await Expect(page.Locator(".download-confirmation-destination-path")).ToContainTextAsync("Use each library");
            await Approve(page, preview);
        });
    }

    [Test]
    public async Task ShouldRetryAfterStaleDestinationWithoutCreatingUntilRecoveredPreviewSucceeds()
    {
        var app = Setup();
        var staleSeen = false;
        DownloadRequest? recovered = null;
        var previewPending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePreview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Post("/api/Download/preview", async ctx =>
        {
            var body = new DownloadRequest(await ctx.Request.ReadFromJsonAsync<JsonElement>());
            if (body.Body.DestinationFolderPathId == 42)
            {
                staleSeen = true;
                return BrowserApp.Error(StatusCodes.Status404NotFound, "Destination no longer exists");
            }
            if (staleSeen)
            {
                recovered = body;
                previewPending.TrySetResult();
                await releasePreview.Task.WaitAsync(ctx.RequestAborted);
                return new { previews = new[] { new { key = "album-301", title = "Recovered album", type = "PhotoAlbum", size = 2048, qualities = Array.Empty<object>(), children = Array.Empty<object>() } }, totalSize = 2048, expanded = new { } };
            }
            return new { previews = Array.Empty<object>(), totalSize = 0, expanded = new { } };
        });
        await app.RunAsync(Browser, async page =>
        {
            var creates = 0;
            page.Request += (_, r) => { if (r.Url.EndsWith("/api/Download/create", StringComparison.Ordinal)) Interlocked.Increment(ref creates); };
            await page.GotoAsync("/photos");
            var initial = await Request(page, "preview", () => SelectAlbum(page, "Downloadable album"));
            initial.Body.DestinationFolderPathId.ShouldBeNull();
            var submit = page.GetByTestId("download-confirmation-submit");
            var destinationToggle = submit.Locator("button").Last;
            await destinationToggle.ClickAsync();
            var rejected = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("download-confirmation-destination-42").ClickAsync(), app.Url("/api/Download/preview"));
            rejected.Status.ShouldBe(StatusCodes.Status404NotFound);
            creates.ShouldBe(0);
            await Expect(page.GetByTestId("download-confirmation-error")).ToBeVisibleAsync();
            await Expect(submit.Locator("button").First).ToBeDisabledAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            try
            {
                await Expect(destinationToggle).ToBeEnabledAsync();
                if (await destinationToggle.GetAttributeAsync("aria-expanded") != "true") await destinationToggle.ClickAsync();
                await page.GetByTestId("download-confirmation-destination-5").ClickAsync();
                await previewPending.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Expect(submit.Locator("button").First).ToBeDisabledAsync();
                await Expect(destinationToggle).ToBeEnabledAsync();
                creates.ShouldBe(0);
            }
            finally { releasePreview.TrySetResult(); }
            await Expect(page.GetByText("Recovered album")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("download-confirmation-error")).ToHaveCountAsync(0);
            await Expect(page.Locator(".download-confirmation-destination-path")).ToContainTextAsync("/Photos");
            recovered!.Body.DestinationFolderPathId.ShouldBe(5);
            recovered.Body.CustomDestinationFolderPath.ShouldBe("");
            CheckSelection(recovered.Body.DownloadMedias.Single(), 301, PhotoItemKind.Album);
            await Approve(page, recovered);
            creates.ShouldBe(1);
        });
    }
}
