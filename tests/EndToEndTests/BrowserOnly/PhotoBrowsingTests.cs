using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class PhotoBrowsingTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static PhotoAssetBrowseDTO Asset(int id, string title, int library = 1) => new()
    {
        Id = id, Title = title, PlexServerId = 1, PlexLibraryId = library, PlexServerName = "Server 1", PlexLibraryTitle = $"Library {library}",
        AssetKind = PhotoAssetKind.Image, HasThumbnail = false, PlexApiRatingKey = id, PlexApiMetaDataKey = id, OriginalFilename = $"photo-{id}.jpg",
        Size = 2048, Container = "jpg", Width = 1920, Height = 1080, Duration = null, RelativeFolderPath = null, SourceRootTitle = null,
    };

    private static async Task Mode(IPage page, string mode)
    {
        await page.Locator("[data-cy=change-view-mode-btn]:visible").ClickAsync();
        await page.Locator($"[data-cy=view-mode-{mode}-btn]:visible").ClickAsync();
    }

    private static async Task Scroll(IPage page, double fraction)
    {
        var host = page.GetByTestId("photo-overview-scroll");
        await page.WaitForFunctionAsync("""
            host => {
                const target = host.querySelector('.q-scrollarea__container') || host;
                if (target.clientHeight <= 0 || target.scrollHeight <= target.clientHeight) return false;
                if (target === host) return true;
                const row = target.querySelector('.poster-table-item');
                if (!row) return false;
                const r = row.getBoundingClientRect();
                return [...row.children].every(card => {const c = card.getBoundingClientRect(); return c.width>0 && c.left>=r.left-1 && c.right<=r.right+1;});
            }
            """, await host.ElementHandleAsync());
        await host.EvaluateAsync("(host,f) => { const target = host.querySelector('.q-scrollarea__container') || host; target.scrollTop = (target.scrollHeight-target.clientHeight)*f; }", fraction);
    }

    private static BrowserApp Photos(int assetCount = 1)
    {
        var app = new BrowserApp(mediaType: "PhotoAlbum");
        var album = new PhotoAlbumBrowseDTO
        {
            Id = 301, PlexServerId = 1, PlexLibraryId = 1, PlexServerName = "Server 1", PlexLibraryTitle = "Library 1",
            Title = "Summer trip", HasThumbnail = false, PlexApiRatingKey = 301, PlexApiMetaDataKey = 301, AssetCount = assetCount, AssetBytes = assetCount * 2048,
        };
        app.Libraries[0].PhotoAlbumCount = 1;
        app.Libraries[0].PhotoImageCount = assetCount;
        app.Settings.ConfirmationSettings.AskDownloadPhotoImageConfirmation = true;
        var assets = Enumerable.Range(0, assetCount).Select(i => Asset(501 + i, i == 0 ? "Beach photo" : $"Photo {i + 1:D3}")).ToArray();
        app.Get("/api/PlexPhoto/libraries/1/roots", _ => BrowserApp.Result(new { items = new[] { new { id = 601, plexServerId = 1, plexLibraryId = 1, title = "Trips", relativePath = "Trips", parentId = (int?)null, isRoot = true, isActive = true, recursiveAssetCount = assetCount, recursiveAssetBytes = assetCount * 2048 } }, page = 1, pageSize = 100, totalCount = 1 }));
        app.Get("/api/PlexLibrary/{id:int}/metadata", ctx => BrowserApp.Result(new
        {
            mediaCount = assetCount, genres = Array.Empty<object>(), countries = Array.Empty<object>(), qualities = Array.Empty<object>(), roles = Array.Empty<object>(),
            supportedSorts = ctx.Request.Query["photoView"] == "Folder" ? new[] { "title" } : ["title", "addedAt", "mediaSize"],
        }));
        app.Post("/api/Download/preview", _ => BrowserApp.Result(new { previews = Array.Empty<object>(), totalSize = 0, expanded = new { } }));
        app.Get("/api/PlexPhoto/albums", _ => BrowserApp.Result(new { items = new[] { album }, page = 1, pageSize = 100, totalCount = 1, totalAssetBytes = assetCount * 2048 }));
        app.Get("/api/PlexPhoto/assets", ctx => BrowserApp.Result(PhotoPage(assets, ctx)));
        app.Get("/api/PlexPhoto/assets/search", ctx => BrowserApp.Result(PhotoPage(assets.Where(item => item.Title.Contains(ctx.Request.Query["q"].ToString(), StringComparison.OrdinalIgnoreCase)).ToArray(), ctx)));
        app.Get("/api/PlexPhoto/libraries/1/albums/301/assets", ctx => BrowserApp.Result(PhotoPage(assets, ctx)));
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}", ctx =>
        {
            var id = int.Parse(ctx.Request.RouteValues["assetId"]!.ToString()!);
            var asset = assets.Single(item => item.Id == id);
            var page = int.TryParse(ctx.Request.Query["membershipPage"], out var pageNumber) ? pageNumber : 1;
            return BrowserApp.Result(new { id, asset.PlexServerId, asset.PlexLibraryId, asset.PlexServerName, asset.PlexLibraryTitle, asset.Title, asset.AssetKind, asset.HasThumbnail, asset.PlexApiRatingKey, asset.PlexApiMetaDataKey, asset.OriginalFilename, asset.Size, asset.Container, asset.Width, asset.Height, addedAt = "2026-01-01T00:00:00Z", summary = "A summer photo", breadcrumbs = Array.Empty<object>(), albums = new { items = new[] { album }.Skip((page - 1) * 100).Take(100), page, pageSize = 100, totalCount = 1 } });
        });
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}/image", _ => BrowserApp.Result(Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='6000' height='4000'/>", "image/svg+xml")));
        return app;
    }

    private static PhotoAssetPageDTO PhotoPage(PhotoAssetBrowseDTO[] items, HttpContext ctx)
    {
        var page = int.TryParse(ctx.Request.Query["page"], out var parsed) ? parsed : 1;
        var sort = ctx.Request.Query["sort"].ToString();
        IEnumerable<PhotoAssetBrowseDTO> ordered = items;
        if (!string.IsNullOrWhiteSpace(sort))
        {
            var desc = sort.EndsWith(":desc", StringComparison.OrdinalIgnoreCase);
            ordered = sort.StartsWith("mediaSize", StringComparison.OrdinalIgnoreCase)
                ? (desc ? items.OrderByDescending(x => x.Size) : items.OrderBy(x => x.Size))
                : desc ? items.OrderByDescending(x => x.Title) : items.OrderBy(x => x.Title);
        }
        return new PhotoAssetPageDTO { Items = [.. ordered.Skip((page - 1) * 100).Take(100)], Page = page, PageSize = 100, TotalCount = items.Length, TotalBytes = items.Sum(item => item.Size) };
    }

    [Test]
    public async Task ShouldBrowseAlbumAndAssetViewsAndReturnToOrigin()
    {
        var app = Photos(2);
        await app.RunAsync(Browser, async page =>
        {
            var reads = 0;
            page.Request += (_, request) => { if (request.Url.Contains("/albums/301/assets")) Interlocked.Increment(ref reads); };
            var albums = await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/photos?sort=title:desc"), r => r.Url.Contains("/api/PlexPhoto/albums"));
            Uri.UnescapeDataString(albums.Url).ShouldContain("sort=title:desc");
            await page.GetByTestId("media-overview-bar-header").ClickAsync();
            await Expect(page.Locator("[data-cy=media-overview-type-selector]:visible")).ToBeVisibleAsync();
            await Expect(page.Locator("[data-cy=media-overview-type-Movie]:visible")).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");
            await Expect(page.GetByTestId("photo-album-1-301")).ToContainTextAsync("Summer trip");
            await page.GetByTestId("photo-album-1-301").ClickAsync();
            await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/photos/1/details/301");
            await Expect(page.GetByTestId("photo-overview-list")).ToContainTextAsync("Beach photo");
            await page.GetByTestId("photo-album-back").ClickAsync();
            await Expect(page).ToHaveURLAsync(app.Url("/photos?sort=title:desc"));
            await page.GetByTestId("photo-album-1-301").ClickAsync();
            await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/photos/1/details/301");
            await Expect(page.GetByTestId("photo-overview-list")).ToContainTextAsync("Beach photo");
            reads.ShouldBe(1);
            await page.RunAndWaitForResponseAsync(() => page.Locator("[data-cy=photo-search-input]:visible").FillAsync("beach"), r => r.Url.Contains("/api/PlexPhoto/assets/search") && r.Url.Contains("q=beach"));
            await page.WaitForURLAsync(url => Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).TryGetValue("q", out var q) && q == "beach");
            await Expect(page.GetByTestId("photo-asset-1-501")).ToContainTextAsync("Beach photo");
            await Expect(page.Locator("main")).Not.ToContainTextAsync("Search results for");
        });
    }

    [Test]
    public async Task ShouldOpenPhotoInspectionAndKeepMembershipFirstPageReachable()
    {
        var app = Photos();
        var memberships = Enumerable.Range(1, 102).Select(id => new { id, plexServerId = 1, plexLibraryId = 1, plexServerName = "Server 1", plexLibraryTitle = "Library 1", title = $"Membership {id:D3}", hasThumbnail = false, plexApiRatingKey = id, plexApiMetaDataKey = id }).ToArray();
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}", ctx => BrowserApp.Result(new { id = int.Parse(ctx.Request.RouteValues["assetId"]!.ToString()!), plexServerId = 1, plexLibraryId = 1, title = "Beach photo", assetKind = "Image", hasThumbnail = false, plexApiRatingKey = 501, plexApiMetaDataKey = 501, originalFilename = "beach.jpg", size = 2048, container = "jpg", width = 1920, height = 1080, addedAt = "2026-01-01T00:00:00Z", summary = "Photo inspection", breadcrumbs = Array.Empty<object>(), albums = new { items = memberships.Skip(((int.TryParse(ctx.Request.Query["membershipPage"], out var value) ? value : 1) - 1) * 100).Take(100), page = int.TryParse(ctx.Request.Query["membershipPage"], out var pageValue) ? pageValue : 1, pageSize = 100, totalCount = 102 } }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos/1?view=assets");
            await page.GetByTestId("photo-asset-1-501").ClickAsync();
            await Expect(page.GetByTestId("photo-viewer-image")).ToHaveJSPropertyAsync("naturalWidth", 6000);
            await page.GetByTestId("photo-viewer-details-action").ClickAsync();
            var list = page.GetByTestId("photo-asset-dialog-albums").Locator(".q-virtual-scroll");
            await Expect(list).ToContainTextAsync("Membership 001");
            await list.EvaluateAsync("el => el.scrollTop = el.scrollHeight");
            await Expect(list).ToContainTextAsync("Membership 102");
            await list.EvaluateAsync("el => el.scrollTop = 0");
            await Expect(list).ToContainTextAsync("Membership 001");
        });
    }

    [Test]
    public async Task ShouldKeepMembershipPagesReachableAndReplaceThemAfterSignalRRefresh()
    {
        var app = Photos();
        var memberships = Enumerable.Range(1, 102).Select(id => new { id, plexServerId = 1, plexLibraryId = 1, title = $"Membership {id:D3}", hasThumbnail = false, plexApiRatingKey = id, plexApiMetaDataKey = id }).ToArray();
        var refreshed = false;
        var publish = Sync(app);
        app.Get("/api/PlexPhoto/libraries/1/albums/301/assets", ctx => BrowserApp.Result(PhotoPage([
            Asset(501, "Beach photo") with { OriginalFilename = "beach.jpg" },
            Asset(502, "Mountain photo") with { OriginalFilename = "mountain.jpg", Size = 4096 },
        ], ctx)));
        app.Get("/api/PlexPhoto/libraries/1/assets/501", ctx =>
        {
            var pageNumber = int.TryParse(ctx.Request.Query["membershipPage"], out var value) ? value : 1;
            var current = refreshed ? new[]
            {
                memberships[0] with { title = "Renamed membership" },
                memberships[0] with { id = 103, title = "New membership", plexApiRatingKey = 103, plexApiMetaDataKey = 103 },
            } : memberships;
            return BrowserApp.Result(new { id = 501, plexServerId = 1, plexLibraryId = 1, title = "Beach photo", assetKind = "Image", hasThumbnail = false, plexApiRatingKey = 501, plexApiMetaDataKey = 501, originalFilename = "beach.jpg", size = 2048, container = "jpg", width = 1920, height = 1080, addedAt = "2026-01-01T00:00:00Z", summary = "Photo inspection", breadcrumbs = Array.Empty<object>(), albums = new { items = current.Skip((pageNumber - 1) * 100).Take(100), page = pageNumber, pageSize = 100, totalCount = current.Length } });
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos/1?view=assets");
            await page.GetByTestId("media-overview-refresh-library-btn").ClickAsync();
            await page.GetByTestId("refresh-mode-incremental-button").ClickAsync();
            await Expect(page.GetByTestId("media-overview-library-sync-queued-banner")).ToBeVisibleAsync();
            await page.GetByTestId("photo-asset-1-501").ClickAsync();
            await page.GetByTestId("photo-viewer-details-action").ClickAsync();
            var list = page.GetByTestId("photo-asset-dialog-albums").Locator(".q-virtual-scroll");
            await Expect(list).ToContainTextAsync("Membership 001");
            await list.EvaluateAsync("el => el.scrollTop = el.scrollHeight");
            await Expect(list).ToContainTextAsync("Membership 102");
            await list.EvaluateAsync("el => el.scrollTop = 0");
            await Expect(list).ToContainTextAsync("Membership 001");
            refreshed = true;
            var response = await page.RunAndWaitForResponseAsync(() => publish("Completed"), r => r.Url.Contains("/assets/501?") && r.Url.Contains("membershipPage=1"));
            response.Ok.ShouldBeTrue();
            await Expect(list).ToContainTextAsync("Renamed membership");
            await Expect(list).ToContainTextAsync("New membership");
            await Expect(list.Locator(".q-item")).ToHaveCountAsync(2);
            await Expect(list).Not.ToContainTextAsync("Membership 001");
            await Expect(list).Not.ToContainTextAsync("Membership 102");
        });
    }

    [Test]
    public async Task ShouldReachDistantAssetsAndDisplayUnmappedRootAssetsInFolderView()
    {
        var app = Photos(301);
        app.Get("/api/PlexPhoto/libraries/1/roots", _ => BrowserApp.Result(new { items = new[] { new { id = 601, plexServerId = 1, plexLibraryId = 1, title = "Trips", relativePath = "Trips", parentId = (int?)null, isRoot = true, isActive = true, recursiveAssetCount = 301, recursiveAssetBytes = 614400 } }, page = 1, pageSize = 100, totalCount = 1 }));
        app.Get("/api/PlexPhoto/assets", ctx =>
        {
            var items = ctx.Request.Query["unmappedOnly"] == "true"
                ? [Asset(501, "Beach photo") with { OriginalFilename = "beach.jpg" }]
                : Enumerable.Range(0, 301).Select(i => Asset(501 + i, $"Photo {i + 1:D3}") with { OriginalFilename = $"photo-{i + 1}.jpg" }).ToArray();
            return BrowserApp.Result(PhotoPage(items, ctx));
        });
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}/image", _ => BrowserApp.Result(Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='6000' height='4000'/>", "image/svg+xml")));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/photos/1?view=assets");
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            await Scroll(page, 1);
            await Expect(page.GetByTestId("photo-asset-1-801")).ToBeVisibleAsync();
            await Mode(page, "table");
            await Expect(page.GetByTestId("photo-overview-table")).ToBeVisibleAsync();
            await Scroll(page, 1);
            await Expect(page.GetByTestId("photo-asset-1-801")).ToBeVisibleAsync();
            await Scroll(page, 0);
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            await Mode(page, "poster");
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/photos/1?view=folders"), r => r.Url.Contains("/api/PlexPhoto/assets?") && r.Url.Contains("unmappedOnly=true"));
            await Expect(page.GetByTestId("photo-folder-601")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            await Mode(page, "table");
            await page.GetByTestId("photo-overview-table").GetByRole(AriaRole.Row).Filter(new() { HasText = "Beach photo" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            await Expect(page.GetByTestId("media-overview-bar-download-button")).ToBeVisibleAsync();
        });
    }

    [Test]
    public async Task ShouldWrapZoomAndRestoreFocusAfterInspectionOnMobile()
    {
        var app = Photos(101);
        await app.RunAsync(Browser, async page =>
        {
            var inspections = 0;
            page.Request += (_, r) => { if (r.Url.Contains("/assets/501?")) Interlocked.Increment(ref inspections); };
            await page.GotoAsync("/photos/1?view=assets");
            var image = page.GetByTestId("photo-viewer-image").Last;
            await page.GetByTestId("photo-asset-1-501").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Expect(image).ToHaveJSPropertyAsync("naturalWidth", 6000);
            await Expect(image).ToHaveAttributeAsync("alt", "Beach photo");
            await Expect(page.GetByTestId("photo-asset-dialog")).Not.ToContainTextAsync("A summer photo");
            var fittedWidth = await image.EvaluateAsync<double>("el => el.getBoundingClientRect().width");
            inspections.ShouldBe(0);
            await image.DispatchEventAsync("wheel", new { deltaY = -100 });
            await page.WaitForFunctionAsync("width => document.querySelector('[data-cy=photo-viewer-image]').getBoundingClientRect().width > width", fittedWidth);
            await image.DispatchEventAsync("wheel", new { deltaY = 100 });
            await page.WaitForFunctionAsync("width => Math.abs(document.querySelector('[data-cy=photo-viewer-image]').getBoundingClientRect().width - width) <= 1", fittedWidth);
            await page.GetByTestId("photo-viewer-previous").ClickAsync();
            await Expect(image).ToHaveAttributeAsync("alt", "Photo 101");
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId("photo-viewer-details-action").ClickAsync(), r => r.Url.Contains("/assets/601?"));
            await Expect(page.GetByTestId("photo-viewer-details")).ToContainTextAsync("A summer photo");
            await page.GetByTestId("photo-viewer-details-close").ClickAsync();
            var preview = await PhotoDownloadTests.Request(page, "preview", () => page.GetByTestId("photo-viewer-download").ClickAsync());
            PhotoDownloadTests.CheckSelection(preview.Body.DownloadMedias.Single(), 601, PhotoItemKind.Asset);
            await page.GetByTestId("download-confirmation-cancel").ClickAsync();
            await page.GetByTestId("photo-viewer-zoom").ClickAsync();
            await Expect(page.GetByTestId("photo-viewer-zoom")).ToHaveAttributeAsync("aria-pressed", "true");
            await page.GetByTestId("photo-asset-dialog-close").ClickAsync();
            await Expect(page.GetByTestId("photo-asset-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("photo-asset-1-601")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("photo-asset-1-601")).ToBeFocusedAsync();
            await page.SetViewportSizeAsync(390, 844);
            var mobileRow = page.GetByTestId("photo-overview-scroll").Locator(".poster-table-item").First;
            await Expect(mobileRow.Locator(":scope > *")).ToHaveCountAsync(2);
            await Scroll(page, 0);
            var card = page.GetByTestId("photo-asset-1-501");
            await Expect(card).ToBeInViewportAsync();
            await card.GetByTestId("media-poster-menu-trigger").ClickAsync();
            var menu = page.GetByTestId("media-poster-menu");
            await Expect(menu.Locator("button[aria-label=Download]")).ToBeVisibleAsync();
            await menu.Locator("button[aria-label=View]").ClickAsync();
            await Expect(menu).ToHaveCountAsync(0);
            await Expect(image).ToHaveAttributeAsync("alt", "Beach photo");
            await page.Keyboard.PressAsync("Escape");
            await Expect(page.GetByTestId("photo-asset-dialog")).ToHaveCountAsync(0);
            await Expect(card).ToBeFocusedAsync();
            await Expect(card.GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(0);
        });
    }

    [Test]
    public async Task ShouldKeepCurrentViewerDownloadAvailableWhileWraparoundNeighborLoads()
    {
        var app = Photos(201);
        var pendingSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLastPage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/PlexPhoto/assets", async ctx =>
        {
            var pageNumber = int.TryParse(ctx.Request.Query["page"], out var pageValue) ? pageValue : 1;
            if (pageNumber == 3)
            {
                pendingSeen.TrySetResult();
                await releaseLastPage.Task.WaitAsync(ctx.RequestAborted);
                var last = Asset(701, "Photo 201") with { OriginalFilename = "photo-201.jpg" };
                return new { items = new[] { last }, page = 3, pageSize = 100, totalCount = 201, totalBytes = 410000 };
            }
            return PhotoPage(Enumerable.Range(0, 201).Select(i => Asset(501 + i, $"Photo {i + 1:D3}") with { OriginalFilename = $"photo-{i + 1}.jpg" }).ToArray(), ctx);
        });
        app.Post("/api/Download/preview", async ctx =>
        {
            var command = await ctx.Request.ReadFromJsonAsync<DownloadPreviewRequest>();
            var id = command!.DownloadMedias.Single().MediaIds[0];
            return new { previews = new[] { new { key = $"image-{id}", title = $"Photo {id - 500:D3}", type = "PhotoImage", size = 2048, children = Array.Empty<object>(), qualities = Array.Empty<object>() } }, totalSize = 2048, expanded = new { } };
        });
        app.Post("/api/Download/create", _ => BrowserApp.Result(new { movies = 0, tvShows = 0, seasons = 0, episodes = 0, musicArtists = 0, musicAlbums = 0, musicTracks = 0, photoFolders = 1, photoImages = 1, otherVideos = 0, total = 2 }));
        app.Get("/api/PlexPhoto/libraries/{libraryId:int}/assets/{assetId:int}/image", _ => BrowserApp.Result(Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='6000' height='4000'/>", "image/svg+xml")));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos/1?view=assets");
            await page.GetByTestId("photo-asset-1-502").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            var image = page.GetByTestId("photo-viewer-image").Last;
            async Task Download(int id)
            {
                var preview = await PhotoDownloadTests.Request(page, "preview", () => page.GetByTestId("photo-viewer-download").ClickAsync());
                PhotoDownloadTests.CheckSelection(preview.Body.DownloadMedias.Single(), id, PhotoItemKind.Asset);
                var create = await PhotoDownloadTests.Request(page, "create", () => page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync());
                JsonElement.DeepEquals(preview.Payload, create.Payload).ShouldBeTrue();
                await Expect(page.GetByTestId("download-confirmation-dialog")).ToHaveCountAsync(0);
            }
            var last = page.WaitForResponseAsync(r => r.Url.Contains("/api/PlexPhoto/assets?") && r.Url.Contains("page=3"));
            try
            {
                await Expect(image).ToHaveAttributeAsync("alt", "Photo 002");
                await page.GetByTestId("photo-viewer-previous").ClickAsync();
                await Expect(image).ToHaveAttributeAsync("alt", "Photo 001");
                await pendingSeen.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Download(501);
            }
            finally { releaseLastPage.TrySetResult(); }
            await last;
            await Expect(image).ToHaveAttributeAsync("alt", "Photo 001");
            await Download(501);
            await page.GetByTestId("photo-viewer-next").ClickAsync();
            await Expect(image).ToHaveAttributeAsync("alt", "Photo 002");
            await Download(502);
        });
    }

    [Test]
    public async Task ShouldRequestLargerClipRenditionInViewer()
    {
        var app = Photos();
        app.Libraries[0].PhotoImageCount = 0;
        app.Libraries[0].PhotoClipCount = 1;
        var clip = Asset(501, "Clip rendition") with { AssetKind = PhotoAssetKind.VideoClip, HasThumbnail = true };
        app.Get("/api/PlexPhoto/libraries/1/albums/301/assets", ctx => BrowserApp.Result(PhotoPage([clip], ctx)));
        app.Get("/api/PlexMedia/thumbnail", ctx =>
        {
            var width = int.Parse(ctx.Request.Query["width"].ToString());
            var height = int.Parse(ctx.Request.Query["height"].ToString());
            return BrowserApp.Result(Results.Content($"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}'/>", "image/svg+xml"));
        });
        await app.RunAsync(Browser, async page =>
        {
            var card = await page.RunAndWaitForResponseAsync(() => page.GotoAsync("/photos/1/details/301"), r => r.Url.Contains("/api/PlexMedia/thumbnail"));
            Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(card.Url).Query)["width"].ToString().ShouldBeOneOf("200", "300");
            var viewer = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("photo-asset-1-501").ClickAsync(), r => r.Url.Contains("/api/PlexMedia/thumbnail") && r.Url.Contains("width=1280"));
            viewer.Url.ShouldContain("height=720");
            await Expect(page.GetByTestId("photo-viewer-image")).ToHaveJSPropertyAsync("naturalWidth", 1280);
        });
    }

    [Test]
    public async Task ShouldKeepAlbumScopeOnlyForLayoutChangesAndBack()
    {
        var app = Photos(2);
        app.Get("/api/PlexPhoto/libraries/1/albums/301/assets", ctx => BrowserApp.Result(PhotoPage([Asset(501, "Beach photo")], ctx)));
        await app.RunAsync(Browser, async page =>
        {
            const string album = "/photos/1/details/301?sort=mediaSize:desc";
            await page.GotoAsync(album);
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            await Mode(page, "table");
            await Expect(page.GetByTestId("photo-overview-table")).ToContainTextAsync("Beach photo");
            await Expect(page).ToHaveURLAsync(app.Url(album));
            await Mode(page, "poster");
            await Expect(page).ToHaveURLAsync(app.Url(album));
            foreach (var mode in new[] { "assets", "albums" })
            {
                var response = await page.RunAndWaitForResponseAsync(() => Mode(page, mode), r => r.Url.Contains($"/api/PlexPhoto/{mode}?"));
                response.Url.ShouldContain("plexLibraryId=1");
                await Expect(page).ToHaveURLAsync(app.Url($"/photos/1?view={mode}"));
                if (mode == "assets")
                {
                    await Expect(page.GetByTestId("photo-asset-1-502")).ToBeVisibleAsync();
                    await page.ReloadAsync();
                    await Expect(page.GetByTestId("photo-asset-1-502")).ToBeVisibleAsync();
                }
                else await Expect(page.GetByTestId("photo-album-1-301")).ToBeVisibleAsync();
                await page.GoBackAsync();
                await Expect(page).ToHaveURLAsync(app.Url(album));
                await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
                await Expect(page.GetByTestId("photo-asset-1-502")).ToHaveCountAsync(0);
            }
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByTestId("media-overview-bar-mobile-menu").ClickAsync();
            await Mode(page, "folders");
            await Expect(page).ToHaveURLAsync(app.Url("/photos/1?view=folders"));
            await Expect(page.GetByTestId("photo-folder-601")).ToContainTextAsync("Trips");
        });
    }

    [Test]
    public async Task ShouldScopeSortOptionsAndKeepSelectedPhotosAcrossModes()
    {
        var app = Photos(2);
        await app.RunAsync(Browser, async page =>
        {
            async Task Metadata(string kind, Func<Task> action) => await page.RunAndWaitForResponseAsync(action, r => r.Url.Contains("/metadata?") && r.Url.Contains($"photoView={kind}"));
            await Metadata("Album", () => page.GotoAsync("/photos/1?view=albums"));
            await Expect(page.GetByTestId("photo-album-1-301")).ToContainTextAsync("Summer trip");
            var headings = page.GetByTestId("photo-overview-list").Locator("h2");
            await Expect(headings).ToHaveCountAsync(0);
            await Expect(page.Locator("main")).Not.ToContainTextAsync("Searches all enabled Photos libraries");
            await Metadata("Folder", () => Mode(page, "folders"));
            await Expect(page).ToHaveURLAsync(app.Url("/photos/1?view=folders"));
            await Expect(page.GetByTestId("photo-folder-601")).ToContainTextAsync("Trips");
            var sort = page.GetByTestId("media-overview-sort-btn");
            await sort.ClickAsync();
            await Expect(page.Locator("[data-cy^=sort-option-]:visible")).ToHaveAttributeAsync("data-cy", "sort-option-title-btn");
            await page.Keyboard.PressAsync("Escape");
            await Metadata("Asset", () => Mode(page, "assets"));
            await Expect(page).ToHaveURLAsync(app.Url("/photos/1?view=assets"));
            await Expect(page.GetByTestId("photo-asset-1-501")).ToContainTextAsync("Beach photo");
            await Expect(page.GetByTestId("photo-asset-1-502")).ToContainTextAsync("Photo 002");
            await Expect(headings).ToHaveCountAsync(0);
            foreach (var field in new[] { "addedAt", "mediaSize" })
            {
                await sort.ClickAsync();
                var sorted = await page.RunAndWaitForResponseAsync(() => page.GetByTestId($"sort-option-{field}-btn").ClickAsync(), r => r.Url.Contains("/api/PlexPhoto/assets?"));
                Uri.UnescapeDataString(sorted.Url).ShouldContain($"sort={field}:asc");
                await page.WaitForURLAsync(url => Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).TryGetValue("sort", out var sortValue) && sortValue == $"{field}:asc");
            }
            await Mode(page, "table");
            var table = page.GetByTestId("photo-overview-table");
            await Expect(table).ToContainTextAsync("Beach photo");
            await table.GetByRole(AriaRole.Row).Filter(new() { HasText = "Photo 002" }).GetByRole(AriaRole.Checkbox).ClickAsync();
            await Expect(page.GetByTestId("media-overview-bar-download-button")).ToBeVisibleAsync();
            await page.SetViewportSizeAsync(390, 844);
            await Expect(table.Locator("thead")).ToContainTextAsync("Title");
            await Expect(table.Locator("thead")).ToContainTextAsync("Actions");
            var all = page.GetByTestId("photo-select-all");
            await Expect(all).ToHaveAttributeAsync("aria-checked", "mixed");
            await all.ClickAsync();
            var checkedRows = table.Locator("tbody [role=checkbox][aria-checked=true]");
            await Expect(checkedRows).ToHaveCountAsync(2);
            await page.SetViewportSizeAsync(1280, 800);
            await Mode(page, "poster");
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("photo-asset-1-502")).ToBeVisibleAsync();
            await Expect(page.Locator("[data-cy^=photo-asset-] [role=checkbox]")).ToHaveCountAsync(0);
            await Mode(page, "table");
            await Expect(checkedRows).ToHaveCountAsync(2);
            await Mode(page, "albums");
            await page.WaitForURLAsync(url => Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query).TryGetValue("view", out var view) && view == "albums");
            await Expect(table).ToContainTextAsync("Summer trip");
        });
    }

    [Test]
    public async Task ShouldJoinFolderAndAssetWindowsWithoutSectionGaps()
    {
        var app = Photos();
        var secondPage = false;
        app.Get("/api/PlexPhoto/libraries/1/folders/601/children", ctx =>
        {
            var fp = int.TryParse(ctx.Request.Query["folderPage"], out var f) ? f : 1;
            var ap = int.TryParse(ctx.Request.Query["assetPage"], out var a) ? a : 1;
            if (ap == 2) secondPage = true;
            var folders = Enumerable.Range(1, 101).Skip((fp - 1) * 100).Take(100).Select(i => new { id = 700 + i, plexServerId = 1, plexLibraryId = 1, title = $"Child {i}", relativePath = $"Trips/Child {i}", parentId = 601, isRoot = false, recursiveAssetCount = 0, recursiveAssetBytes = 0 });
            var assets = Enumerable.Range(1, 101).Skip((ap - 1) * 100).Take(100).Select(i => Asset(500 + i, $"Photo {i}"));
            return BrowserApp.Result(new
            {
                folder = new { id = 601, plexServerId = 1, plexLibraryId = 1, title = "Trips", relativePath = "", isRoot = true, isActive = true, recursiveAssetCount = 101, recursiveAssetBytes = 206848 },
                breadcrumbs = new[] { new { id = 601, title = "Trips", relativePath = "" } },
                folders = new { items = folders, page = fp, pageSize = 100, totalCount = 101 },
                assets = new { items = assets, page = ap, pageSize = 100, totalCount = 101, totalBytes = 206848 },
            });
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/photos/1?view=folders&folderId=601&folderPage=1&assetPage=1");
            await Expect(page.GetByTestId("photo-folder-701")).ToContainTextAsync("Child 1");
            page.Url.ShouldContain("folderId=601");
            page.Url.ShouldNotContain("folderPage");
            page.Url.ShouldNotContain("assetPage");
            await Expect(page.Locator("main")).Not.ToContainTextAsync("Selecting a folder includes every mapped descendant");
            await Expect(page.Locator("[data-cy$='-pagination']")).ToHaveCountAsync(0);
            await Scroll(page, 0.5);
            await Expect(page.GetByTestId("photo-folder-801")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("photo-asset-1-501")).ToBeVisibleAsync();
            var folder = await page.GetByTestId("photo-folder-801").BoundingBoxAsync();
            var photo = await page.GetByTestId("photo-asset-1-501").BoundingBoxAsync();
            Math.Abs(folder!.Y - photo!.Y).ShouldBeLessThan(2);
            await Scroll(page, 1);
            await Expect(page.GetByTestId("photo-asset-1-601")).ToContainTextAsync("Photo 101");
            secondPage.ShouldBeTrue();
        });
    }

    [Test]
    public async Task ShouldIncludeUnloadedGlobalSearchMatchesInEachLibrary()
    {
        var app = Photos();
        app.AddLibrary(1, "PhotoAlbum");
        var matches = Enumerable.Range(1, 301).Select(i => Asset(500 + i, $"Photo {i:D3}")).Append(Asset(901, "Photo 302", 2)).ToArray();
        app.Get("/api/PlexPhoto/assets/search", ctx => BrowserApp.Result(PhotoPage(matches, ctx)));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos?q=photo");
            await Mode(page, "table");
            await page.GetByTestId("photo-select-all").ClickAsync();
            await Expect(page.GetByTestId("photo-select-all")).ToHaveAttributeAsync("aria-checked", "true");
            var preview = await PhotoDownloadTests.Request(page, "preview", () => page.GetByTestId("media-overview-bar-download-button").ClickAsync());
            var commands = preview.Body.DownloadMedias;
            commands.Count.ShouldBe(2);
            var local = commands.Single(c => c.PlexLibraryId == 1);
            local.MediaIds.Order().ShouldBe(Enumerable.Range(501, 301));
            local.SelectionKind.ShouldBe(PhotoItemKind.Asset);
            PhotoDownloadTests.CheckSelection(commands.Single(c => c.PlexLibraryId == 2), 901, PhotoItemKind.Asset, 2);
        });
    }

    [Test]
    public async Task ShouldReconcileViewerPositionAndDownloadAfterPublication()
    {
        var app = Photos();
        var publish = Sync(app);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PhotoAssetBrowseDTO[] assets = [Asset(502, "Alpine trail"), Asset(501, "Beach photo"), Asset(503, "City lights")];
        app.Get("/api/PlexPhoto/assets", async ctx =>
        {
            if (ctx.Request.Query["page"] == "2")
            {
                pending.TrySetResult();
                await release.Task.WaitAsync(ctx.RequestAborted);
            }
            return PhotoPage(assets, ctx);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos/1?view=assets");
            await page.GetByTestId("photo-asset-1-501").ClickAsync();
            var counter = page.GetByTestId("photo-viewer-counter");
            var image = page.GetByTestId("photo-viewer-image").Last;
            await Expect(counter).ToHaveAttributeAsync("aria-label", "2 / 3");
            await Expect(image).ToHaveAttributeAsync("alt", "Beach photo");
            try
            {
                assets = [Asset(501, "Beach sunrise"), Asset(503, "City lights"), .. Enumerable.Range(505, 98).Select(i => Asset(i, $"Cliff {i}")), Asset(504, "Dune")];
                await publish("Completed");
                await pending.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Expect(counter).ToHaveAttributeAsync("aria-label", "1 / 101");
                await Expect(image).ToHaveAttributeAsync("alt", "Beach sunrise");
                await Expect(image).ToHaveJSPropertyAsync("naturalWidth", 6000);
            }
            finally { release.TrySetResult(); }
            await page.GetByTestId("photo-viewer-previous").ClickAsync();
            await Expect(image).ToHaveAttributeAsync("alt", "Dune");
            await Expect(counter).ToHaveAttributeAsync("aria-label", "101 / 101");
            var preview = await PhotoDownloadTests.Request(page, "preview", () => page.GetByTestId("photo-viewer-download").ClickAsync());
            PhotoDownloadTests.CheckSelection(preview.Body.DownloadMedias.Single(), 504, PhotoItemKind.Asset);
            await page.GetByTestId("download-confirmation-cancel").ClickAsync();
            foreach (var title in new[] { "Beach sunrise", "City lights" })
            {
                await page.GetByTestId("photo-viewer-next").ClickAsync();
                await Expect(image).ToHaveAttributeAsync("alt", title);
            }
        });
    }

    [Test]
    public async Task ShouldKeepCachedPhotosUntilSuccessfulRefreshAndCloseRemovedViewer()
    {
        var app = Photos();
        var publish = Sync(app);
        var reads = 0;
        var asset = Asset(501, "Beach photo");
        app.Get("/api/PlexPhoto/assets", ctx => { Interlocked.Increment(ref reads); return BrowserApp.Result(PhotoPage([asset], ctx)); });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/photos/1?view=assets");
            var refresh = page.GetByTestId("media-overview-refresh-library-btn");
            var old = page.GetByTestId("photo-asset-1-501");
            async Task Queue()
            {
                await refresh.ClickAsync();
                await page.GetByTestId("refresh-mode-incremental-button").ClickAsync();
                await Expect(page.GetByTestId("media-overview-library-sync-queued-banner")).ToBeVisibleAsync();
                await Expect(refresh).ToBeDisabledAsync();
                await Expect(old).ToBeVisibleAsync();
            }
            await Queue();
            await publish("Processing");
            await Expect(page.GetByTestId("refresh-library-container")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("media-overview-library-sync-processing-banner")).ToHaveCountAsync(0);
            await Expect(refresh).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("photo-overview-list")).ToHaveCountAsync(0);
            await publish("Failed");
            await Expect(refresh).ToBeEnabledAsync();
            await Expect(old).ToBeVisibleAsync();
            reads.ShouldBe(1);
            await Queue();
            await old.ClickAsync();
            await page.GetByTestId("photo-viewer-details-action").ClickAsync();
            await Expect(page.GetByTestId("photo-viewer-details")).ToContainTextAsync("A summer photo");
            await Expect(page.GetByTestId("photo-viewer-details")).ToContainTextAsync("Summer trip");
            asset = Asset(502, "Newly synchronized photo");
            await publish("Completed");
            await Expect(page.GetByTestId("photo-asset-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("photo-asset-1-502")).ToContainTextAsync("Newly synchronized photo");
            await Expect(old).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("media-overview-library-sync-queued-banner")).ToHaveCountAsync(0);
            reads.ShouldBe(2);
        });
    }
    private static Func<string, Task> Sync(BrowserApp app)
    {
        LibrarySyncJobQueueDTO[] jobs = [];
        var attempt = 0;
        LibrarySyncJobQueueDTO Set(string status)
        {
            var job = new LibrarySyncJobQueueDTO
            {
                PlexLibraryId = 1, PlexServerId = 1, Priority = 1, Status = Enum.Parse<LibrarySyncJobStatus>(status),
                CreatedAt = DateTime.UtcNow.AddMinutes(-1), StartedAt = null, IsServerOffline = false,
                CompletedAt = status is "Completed" or "Failed" ? DateTime.UtcNow : null, ErrorMessage = status == "Failed" ? "Plex is offline" : null,
            };
            jobs = [job];
            return job;
        }
        app.Get("/api/PlexLibrary/sync-status", _ => BrowserApp.Result(jobs));
        app.Post("/api/PlexLibrary/refresh/1", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<RefreshLibraryMediaEndpointRequest>())!;
            request.ForceLibrarySync.ShouldBeTrue();
            request.ForceMediaRefresh.ShouldBeFalse();
            attempt++;
            return Set("Queued");
        });
        return status => app.SendAsync("progress", "JobStatusUpdate", new { id = $"sync-1-{attempt}", jobType = "LibrarySyncJob", status = status == "Processing" ? "Started" : "Completed", jobStartTime = DateTime.UtcNow, jsonString = JsonSerializer.Serialize(Set(status), DefaultJsonSerializerOptions.ConfigStandard) });
    }
}
