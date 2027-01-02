using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ResponsiveLayoutTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private static BrowserApp Movies(int count = 100)
    {
        var app = new BrowserApp();
        app.Libraries[0].Count = count;
        for (var i = 0; i < count; i++)
        {
            var movie = BrowserApp.Item(i + 1, "Movie", $"{(char)('A' + i * 26 / count)} film {i + 1:D3}");
            movie.SortIndex = i + 1;
            movie.Qualities.Add(new PlexMediaQualityDTO { MediaId = i + 1, DataId = i + 101, MediaDataType = PlexMediaType.Movie, VideoQuality = VideoQuality.FullHD });
            app.Media.Add(movie);
        }
        return app;
    }

    private static async Task Loaded(IPage page) => await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();

    private static async Task NoHorizontalOverflow(IPage page)
    {
        await page.WaitForFunctionAsync("""
            () => {
                const root = document.documentElement;
                return root.scrollWidth <= root.clientWidth + 1 &&
                    [...document.body.querySelectorAll('[data-cy], .q-dialog, .q-drawer, .q-page')].every(el => {
                        const style = getComputedStyle(el);
                        const rect = el.getBoundingClientRect();
                        return style.display === 'none' || style.visibility === 'hidden' || rect.width <= 0 ||
                            rect.bottom <= 0 || rect.top >= root.clientHeight || (rect.left >= -1 && rect.right <= root.clientWidth + 1);
                    });
            }
            """);
    }

    private static async Task TouchTargets(ILocator locator, bool named = false)
    {
        await Expect(locator.First).ToBeVisibleAsync();
        (await locator.EvaluateAllAsync<string[]>("""
            (elements, named) => elements.filter(el => {
                const rect = el.getBoundingClientRect();
                return rect.width < 44 || rect.height < 44 || (named && !el.getAttribute('aria-label')?.trim());
            }).map(el => el.outerHTML.slice(0, 120))
            """, named)).ShouldBeEmpty();
    }

    [Test]
    [Arguments("small phone portrait", 320, 568)]
    [Arguments("phone", 375, 812)]
    [Arguments("phone landscape", 568, 320)]
    [Arguments("small tablet", 768, 1024)]
    [Arguments("breakpoint", 1024, 768)]
    [Arguments("desktop", 1280, 800)]
    public async Task ShouldKeepMediaShellAndControlsUsableAtViewport(string name, int width, int height)
    {
        _ = name;
        var app = Movies();
        if (width == 320)
            app.Media[0].Qualities.Add(new PlexMediaQualityDTO { MediaId = 1, DataId = 102, MediaDataType = PlexMediaType.Movie, VideoQuality = VideoQuality.HD });
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(width, height);
            await page.GotoAsync("/movies/1");
            await Loaded(page);
            var drawer = page.Locator(".navigation-drawer");
            await Expect(drawer).ToBeAttachedAsync();
            (await drawer.EvaluateAsync<bool>("el => ['rgba(0, 0, 0, 0)', 'transparent'].includes(getComputedStyle(el).backgroundColor)")).ShouldBe(width > 1023);
            await CheckPosterRows(page);
            if (width <= 1023)
            {
                await Expect(page.Locator(".media-overview-bar-header__details")).ToBeHiddenAsync();
                await Expect(page.Locator(".media-overview-bar__search")).ToBeHiddenAsync();
                await Expect(page.Locator(".media-overview-bar__mobile-menu-trigger")).ToBeVisibleAsync();
                await Expect(page.Locator(".media-overview-bar__actions")).ToBeHiddenAsync();
                await Expect(page.Locator(".media-overview-bar__mobile-search")).ToBeVisibleAsync();
                await TouchTargets(page.Locator(".app-bar__toolbar .q-btn:visible"));
                await TouchTargets(page.Locator(".media-overview-bar__mobile-menu-trigger:visible"));
                var headerTrigger = page.Locator(".media-overview-bar-header__mobile-trigger:visible");
                await TouchTargets(headerTrigger);
                await TouchTargets(page.Locator(".comparison-state-button .q-btn:visible"), named: true);
                await TouchTargets(page.GetByTestId("account-selector-btn"), named: true);
                await TouchTargets(page.GetByTestId("notifications-button"), named: true);
                await TouchTargets(page.Locator("[data-cy='media-overview-filter-btn']:visible"), named: true);
                var trigger = (await headerTrigger.BoundingBoxAsync()).ShouldNotBeNull();
                var icon = (await headerTrigger.Locator(".q-icon").First.BoundingBoxAsync()).ShouldNotBeNull();
                var bar = (await headerTrigger.Locator("xpath=ancestor::*[contains(concat(' ', normalize-space(@class), ' '), ' media-overview-bar ')][1]").BoundingBoxAsync()).ShouldNotBeNull();
                Math.Abs(icon.Y + icon.Height / 2 - trigger.Y - trigger.Height / 2).ShouldBeLessThanOrEqualTo(1f);
                Math.Abs(trigger.X - bar.X - 4).ShouldBeLessThanOrEqualTo(1f);
                var title = await page.Locator(".media-overview-bar__title").BoundingBoxAsync();
                var search = await page.Locator(".media-overview-bar__mobile-search").BoundingBoxAsync();
                title.ShouldNotBeNull();
                search.ShouldNotBeNull();
                search.X.ShouldBeGreaterThanOrEqualTo(title.X + title.Width - 1);
                search.Y.ShouldBeLessThan(title.Y + title.Height);
                Math.Abs(icon.X + icon.Width / 2 - (bar.X + search.X) / 2).ShouldBeLessThanOrEqualTo(1f);
                if (width == 320)
                {
                    var poster = await page.Locator(".media-poster-card:visible").First.BoundingBoxAsync();
                    poster!.Width.ShouldBeGreaterThanOrEqualTo(140);
                    var quality = page.Locator(".media-poster-quality-bar .hover-expand-chip--compact");
                    await Expect(quality.First).ToBeVisibleAsync();
                    for (var index = 0; index < await quality.CountAsync(); index++)
                    {
                        var chip = await quality.Nth(index).BoundingBoxAsync();
                        chip!.Width.ShouldBeGreaterThanOrEqualTo(32);
                        chip.Height.ShouldBeGreaterThanOrEqualTo(32);
                        Math.Abs(chip.Width - chip.Height).ShouldBeLessThanOrEqualTo(1f);
                    }
                }
                if (width <= 599)
                {
                    await Expect(page.Locator(".media-poster--overlay").First).ToBeHiddenAsync();
                    var content = await page.Locator(".media-overview-content").BoundingBoxAsync();
                    await Expect(page.Locator(".alphabet-navigation-container")).ToHaveCSSAsync("position", "absolute");
                    var alphabet = await page.Locator(".alphabet-navigation-container").BoundingBoxAsync();
                    alphabet.ShouldNotBeNull();
                    Math.Abs(alphabet.Y - content!.Y).ShouldBeLessThanOrEqualTo(1f);
                    Math.Abs(alphabet.Y + alphabet.Height - content.Y - content.Height).ShouldBeLessThanOrEqualTo(1f);
                }
                await headerTrigger.ClickAsync();
                await Expect(page.Locator(".media-overview-bar-header__mobile-menu")).ToBeVisibleAsync();
                await headerTrigger.ClickAsync();
                var actionsTrigger = page.GetByTestId("media-overview-bar-mobile-menu");
                await actionsTrigger.ClickAsync();
                await Expect(page.Locator("[data-cy=change-view-mode-btn]:visible")).ToBeVisibleAsync();
                await actionsTrigger.ClickAsync();
            }
            else
            {
                await Expect(page.Locator(".media-overview-bar__mobile-menu-trigger")).ToBeVisibleAsync(new() { Visible = width == 1024 });
                await Expect(page.Locator(".media-overview-bar__actions")).ToBeVisibleAsync(new() { Visible = width > 1024 });
                await Expect(page.Locator(".media-overview-bar__search input")).ToHaveCSSAsync("font-size", "20px");
                await Expect(drawer).ToBeVisibleAsync();
                if (width > 1024)
                {
                    await Expect(page.GetByTestId("media-overview-filter-btn").Filter(new() { Visible = true })).ToBeVisibleAsync();
                    await Expect(page.GetByTestId("change-view-mode-btn").Filter(new() { Visible = true })).ToBeVisibleAsync();
                    var poster = page.Locator(".media-poster-card:visible").First;
                    var overlay = poster.Locator(".media-poster--overlay");
                    await poster.Locator(".media-poster-quality-bar").HoverAsync();
                    await Expect(overlay).ToHaveCSSAsync("opacity", "0");
                    var action = overlay.GetByRole(AriaRole.Button).First;
                    await action.FocusAsync();
                    await Expect(action).ToBeFocusedAsync();
                    await Expect(overlay).ToHaveCSSAsync("opacity", "0.8");
                    await action.BlurAsync();
                    await Expect(overlay).ToHaveCSSAsync("opacity", "0");
                }
                (await page.Locator(".navigation-drawer").EvaluateAsync<string>("el => getComputedStyle(el).borderRightWidth")).ShouldNotBe("0px");
            }
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    public async Task ShouldRestoreNavigationAndCompactToolbarAfterTabletRotation()
    {
        var app = Movies();
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(768, 1024);
            await page.GotoAsync("/movies/1");
            await Loaded(page);
            await Expect(page.Locator(".navigation-drawer")).ToBeHiddenAsync();
            await page.SetViewportSizeAsync(1024, 768);
            await Expect(page.Locator(".navigation-drawer")).ToBeVisibleAsync();
            (await page.Locator(".navigation-drawer").BoundingBoxAsync())!.X.ShouldBe(0);
            await Expect(page.Locator(".media-overview-bar__actions")).ToBeHiddenAsync();
            await Expect(page.Locator(".media-overview-bar__mobile-menu-trigger")).ToBeVisibleAsync();
            var search = await page.Locator(".media-overview-bar__mobile-search .q-field").BoundingBoxAsync();
            search!.Width.ShouldBeGreaterThanOrEqualTo(176);
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    [Arguments(320, 568)]
    [Arguments(568, 320)]
    [Arguments(768, 1024)]
    public async Task ShouldNavigateFromMobileDrawerAndDismissAccountAndNotifications(int width, int height)
    {
        var app = Movies(1);
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(width, height);
            await page.GotoAsync("/");
            await Loaded(page);
            await page.GetByTestId("navigation-drawer-toggle").ClickAsync();
            await Expect(page.Locator(".navigation-drawer")).ToBeVisibleAsync();
            await page.Locator(".navigation-drawer").GetByText("Downloads", new() { Exact = true }).ClickAsync();
            await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/downloads", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await Expect(page.Locator(".navigation-drawer")).ToBeHiddenAsync();
            await NoHorizontalOverflow(page);
            await page.GetByTestId("account-selector-btn").ClickAsync();
            var refresh = page.Locator("[data-cy^='refresh-account-']");
            await TouchTargets(refresh, named: true);
            var details = page.Locator(".account-selector-details");
            await Expect(details.First).ToBeVisibleAsync();
            (await details.EvaluateAllAsync<bool>("els => els.every(el => Math.round(el.getBoundingClientRect().right) <= Math.round(el.nextElementSibling.getBoundingClientRect().left))")).ShouldBeTrue();
            await page.Keyboard.PressAsync("Escape");
            await page.GetByTestId("notifications-button").ClickAsync();
            var drawer = page.Locator(".notification-drawer");
            await Expect(drawer).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => { const drawer = document.querySelector('.notification-drawer'); const appBar = document.querySelector('.app-bar'); if (!drawer || !appBar) return false; const rect = drawer.getBoundingClientRect(); const appBarRect = appBar.getBoundingClientRect(); return Math.abs(rect.top - appBarRect.bottom) <= 1 && Math.abs(rect.right - window.innerWidth) <= 1 && rect.left >= 0 && Math.abs(rect.bottom - window.innerHeight) <= 1; }");
            var rect = await drawer.BoundingBoxAsync();
            rect!.X.ShouldBeGreaterThanOrEqualTo(0);
            Math.Abs(rect.Y - (await page.Locator(".app-bar").BoundingBoxAsync())!.Height).ShouldBeLessThanOrEqualTo(1f);
            Math.Abs(rect.X + rect.Width - width).ShouldBeLessThanOrEqualTo(1f);
            Math.Abs(rect.Y + rect.Height - height).ShouldBeLessThanOrEqualTo(1f);
            await page.Keyboard.PressAsync("Escape");
            await Expect(drawer).ToBeHiddenAsync();
        });
    }

    [Test]
    public async Task ShouldKeepSettingsPathsAccessibleAcrossMobileBreakpoints()
    {
        var app = Movies(1);
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/settings/paths");
            await Loaded(page);
            await Expect(page.GetByTestId("default-download-folder-edit-button")).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(".+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await Expect(page.GetByTestId("download-folder-add-button")).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(".+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await Expect(page.Locator(".help-row-default-slot").First.Locator("..").Locator("button").First).ToHaveAttributeAsync("aria-label", "Help");
            await NoHorizontalOverflow(page);
            await page.SetViewportSizeAsync(768, 1024);
            await page.ReloadAsync();
            await Loaded(page);
            await Expect(page.Locator(".folder-path-tabs")).ToBeVisibleAsync();
            await page.GetByTestId("folder-path-tab-movie-folder").ClickAsync();
            await Expect(page.GetByTestId("folder-path-tab-movie-folder")).ToHaveAttributeAsync("aria-selected", "true");
            await Expect(page.Locator("[data-cy$='-row']").First).ToBeVisibleAsync();
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    public async Task ShouldKeepLogsAndAccessHistoryWithinSmallPhoneViewport()
    {
        var app = Movies(1);
        app.Get("/api/Debug/logs", _ => BrowserApp.Result(new[] { new { exception = (string?)null, level = "Information", message = "Responsive log entry", sequence = 1, sourceContext = "Responsive audit", timestamp = "2026-09-19T00:00:00Z" } }));
        app.Get("/api/PlexLibrary/access-timeline", _ => BrowserApp.Result(new { currentState = Array.Empty<object>(), events = Array.Empty<object>() }));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/settings/logs");
            await Loaded(page);
            await Expect(page.Locator(".live-log-viewer__toolbar .q-toolbar__title")).ToContainTextAsync("Logs");
            var controls = page.Locator(".live-log-viewer__pause:visible, .live-log-viewer__toolbar-action:visible");
            await Expect(controls).ToHaveCountAsync(4);
            await TouchTargets(controls);
            await TouchTargets(page.Locator(".live-log-viewer__entry-checkbox:visible"), named: true);
            await TouchTargets(page.Locator(".live-log-viewer__copy-action:visible"));
            await NoHorizontalOverflow(page);
            await page.GotoAsync("/library/access-history");
            await Loaded(page);
            var layout = await page.Locator(".library-access-timeline-layout").BoundingBoxAsync();
            layout!.X.ShouldBeGreaterThanOrEqualTo(0);
            (layout.X + layout.Width).ShouldBeLessThanOrEqualTo(320);
            var filter = (await page.GetByTestId("library-access-timeline-server-filter").BoundingBoxAsync()).ShouldNotBeNull();
            (filter.X + filter.Width).ShouldBeLessThanOrEqualTo(320);
            var zoom = page.GetByTestId("library-access-timeline-zoom-filter").Locator("button:visible");
            await Expect(zoom).ToHaveCountAsync(4);
            await TouchTargets(zoom);
            await Expect(page.Locator(".library-access-timeline-scroll-region")).ToHaveCSSAsync("overflow-x", "auto");
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    public async Task ShouldKeepDesktopAlphabetClickableAndMobileAlphabetTapDistinctFromDrag()
    {
        var app = Movies();
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(1280, 800);
            await page.GotoAsync("/movies/1?scrollIndex=46");
            await Loaded(page);
            var table = page.Locator("#poster-table");
            await Expect(table).ToBeVisibleAsync();
            (await page.Locator(".media-poster-card:visible").First.EvaluateAsync<bool>("el => el.dispatchEvent(new MouseEvent('contextmenu', {bubbles:true, cancelable:true}))")).ShouldBeTrue();
            var letters = page.Locator(".alphabet-navigation .navigation-btn:visible");
            (await letters.CountAsync()).ShouldBeGreaterThan(1);
            await page.WaitForFunctionAsync("() => document.querySelector('#poster-table').scrollTop > 50");
            await letters.First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#poster-table').scrollTop < 50");
            await page.SetViewportSizeAsync(375, 812);
            await page.GotoAsync("/movies/1?scrollIndex=46");
            await Loaded(page);
            await page.WaitForFunctionAsync("() => document.querySelector('#poster-table')?.scrollTop > 50");
            var navigation = page.Locator(".alphabet-navigation");
            var box = await navigation.BoundingBoxAsync();
            box.ShouldNotBeNull();
            await navigation.DispatchEventAsync("pointerdown", new { pointerId = 1, pointerType = "touch", clientY = box.Y + box.Height - 10 });
            await navigation.DispatchEventAsync("pointermove", new { pointerId = 1, pointerType = "touch", clientY = box.Y + 10 });
            await navigation.DispatchEventAsync("pointercancel", new { pointerId = 1, pointerType = "touch", clientY = box.Y + 10 });
            await TouchTargets(page.Locator(".alphabet-navigation .navigation-btn:visible"));
            (await table.EvaluateAsync<int>("el => el.scrollTop")).ShouldBeGreaterThan(50);
            await letters.First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#poster-table').scrollTop < 50");
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    public async Task ShouldAvoidPosterRowOverlapWhenViewportAndContentHeightChange()
    {
        var app = Movies();
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(1920, 1080);
            await page.GotoAsync("/movies/1?scrollIndex=22");
            await Loaded(page);
            var card = page.Locator(".poster-table-item .media-poster-card").First;
            await Expect(card).ToBeVisibleAsync();
            await card.EvaluateAsync("element => element.style.minHeight = `${element.getBoundingClientRect().height + 80}px`");
            await CheckPosterRows(page);
            await page.SetViewportSizeAsync(320, 568);
            await CheckPosterRows(page);
            await page.SetViewportSizeAsync(1920, 1080);
            await CheckPosterRows(page);
        });
    }

    private static async Task CheckPosterRows(IPage page)
    {
        await page.WaitForFunctionAsync("""
            () => {
                const cards = [...document.querySelectorAll('.media-poster-card')].filter(el => el.checkVisibility());
                const rows = [...document.querySelectorAll('.poster-table-item')].map(el => el.getBoundingClientRect()).sort((a, b) => a.top - b.top);
                return cards.length > 0 && cards.every(card =>
                    card.querySelector('.media-poster-quality-bar')?.getBoundingClientRect().bottom <= card.getBoundingClientRect().bottom + 1
                ) && rows.length >= 2 && rows.every((row, i) => !i || row.top >= rows[i - 1].bottom - 1);
            }
            """);
    }

    [Test]
    public async Task ShouldKeepPosterMenuPositionedAndActionsUsableAfterDeepScrollOnPhone()
    {
        var app = Movies();
        foreach (var movie in app.Media)
            movie.HasThumb = true;
        app.Get("/api/PlexMedia/thumbnail", _ => BrowserApp.Result(Microsoft.AspNetCore.Http.Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='1' height='1'/>", "image/svg+xml")));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/movies/1?scrollIndex=45");
            await Loaded(page);
            await page.WaitForFunctionAsync("() => document.querySelector('#poster-table')?.scrollTop > 50");
            var movie = app.Media[44];
            var card = page.Locator(".media-poster-card").Filter(new() { Has = page.GetByAltText($"{movie.Title} ({movie.Year})", new() { Exact = true }) });
            var trigger = card.GetByTestId("media-poster-menu-trigger");
            await Expect(trigger).ToBeInViewportAsync();
            await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"[?&]scrollIndex=45(?:&|$)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await trigger.EvaluateAsync("el => el.focus({preventScroll:true})");
            await Expect(trigger).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(".+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            await trigger.PressAsync("Enter");
            await Expect(page.GetByTestId("media-poster-menu")).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");
            var table = page.Locator("#poster-table");
            (await table.EvaluateAsync<int>("el => el.scrollTop")).ShouldBeGreaterThan(50);
            await Expect(page.GetByTestId("media-poster-menu")).ToHaveCountAsync(0);
            await card.Locator(".media-poster--image").ClickAsync();
            var menu = page.GetByTestId("media-poster-menu");
            await Expect(menu).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("card => {const menu = document.querySelector('[data-cy=media-poster-menu]'); return menu && Math.abs(menu.getBoundingClientRect().bottom - card.getBoundingClientRect().bottom) <= 1;}", await card.ElementHandleAsync());
            var cardBox = await card.BoundingBoxAsync();
            var menuBox = await menu.BoundingBoxAsync();
            menuBox!.Y.ShouldBeGreaterThanOrEqualTo(cardBox!.Y - 1);
            Math.Abs(menuBox.Y + menuBox.Height - cardBox.Y - cardBox.Height).ShouldBeLessThanOrEqualTo(1f);
            await TouchTargets(page.GetByTestId("media-poster-menu-details"));
            await TouchTargets(page.GetByTestId("media-poster-menu-download"));
        });
    }

    [Test]
    public async Task ShouldShowAdvancedSettingsSetupActionInsidePhoneViewport()
    {
        var app = new BrowserApp(servers: 0);
        app.Folders[0].IsValid = false;
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/settings/advanced");
            await Loaded(page);
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            await page.Locator(".settings-page").EvaluateAsync("el => el.scrollTop = el.scrollHeight");
            var action = page.GetByTestId("go-to-setup-button");
            await Expect(action).ToBeVisibleAsync();
            var box = await action.BoundingBoxAsync();
            box!.X.ShouldBeGreaterThanOrEqualTo(0);
            (box.X + box.Width).ShouldBeLessThanOrEqualTo(320);
            box.Height.ShouldBeGreaterThanOrEqualTo(44);
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    [Arguments(320, 568)]
    [Arguments(375, 812)]
    [Arguments(568, 320)]
    [Arguments(768, 1024)]
    public async Task ShouldCollapseExpandAndPartiallySelectNestedMobileDownloads(int width, int height)
    {
        var app = new BrowserApp();
        var parent = Guid.Parse("10101010-1010-4010-8010-101010101010");
        var first = Guid.Parse("20202020-2020-4020-8020-202020202020");
        var second = Guid.Parse("30303030-3030-4030-8030-303030303030");
        var third = Guid.Parse("40404040-4040-4040-8040-404040404040");
        object Progress(Guid id, Guid parentId, string title, object[] children) => new
        {
            id, parentId, title, mediaType = "TvShow", status = "Downloading", percentage = 50,
            dataReceived = 50L, dataTotal = 100L, downloadSpeed = 1024, timeRemaining = 1,
            mediaId = (int?)null, plexLibraryId = (int?)null, children,
        };
        var firstChild = Progress(first, parent, "First nested download", Array.Empty<object>());
        var secondChild = Progress(second, parent, "Second nested download", Array.Empty<object>());
        var otherParent = Guid.NewGuid();
        var thirdChild = Progress(third, otherParent, "Independent nested download", Array.Empty<object>());
        var nested = Progress(parent, Guid.Empty, "Nested show", [firstChild, secondChild]);
        var other = Progress(otherParent, Guid.Empty, "Other show", [thirdChild]);
        app.Get("/api/Download", _ => BrowserApp.Result(new { downloads = new[] { new { id = 1, downloadableTasksCount = 2, downloads = new[] { nested, other } } }, patchSequenceByServer = new { } }));
        app.Get($"/api/Download/logs/{first}", _ => BrowserApp.Result(Array.Empty<object>()));
        app.Get($"/api/Download/detail/{first}", _ => BrowserApp.Result(new
        {
            id = first, ratingKey = 1, title = "First nested download", fullTitle = "First nested download",
            mediaType = "TvShow", downloadTaskType = "TvShow", status = "Downloading", audioQuality = "None",
            percentage = 50, dataReceived = 50, dataTotal = 100, createdAt = "2026-11-04T10:00:00Z",
            fileName = "First nested download.mkv", timeRemaining = 1, downloadDirectory = "/downloads",
            destinationDirectory = "/media/TvShow", fileLocationUrl = "/library/parts/1/file.mkv",
            downloadSpeed = 1024, fileTransferSpeed = 0, downloadUrl = "http://plex.invalid/file.mkv",
            plexServerId = 1, plexLibraryId = 1, parentId = parent, children = Array.Empty<object>(),
        }));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(width, height);
            await page.GotoAsync("/downloads");
            var list = page.GetByTestId("download-mobile-list");
            await Expect(list).ToBeVisibleAsync();
            await Expect(page.GetByTestId("toggle-download-table-button")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("toggle-download-table-button")).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(".+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            var scroll = page.GetByTestId("downloads-scroll").Locator(".q-scrollarea__container").First;
            await Expect(scroll).ToBeVisibleAsync();
            var scrollBox = await scroll.BoundingBoxAsync();
            Math.Abs(scrollBox!.Y + scrollBox.Height - height).ShouldBeLessThanOrEqualTo(2f);
            var firstCard = list.Locator(".download-card:visible").First;
            var cardBox = await firstCard.BoundingBoxAsync();
            cardBox!.X.ShouldBeGreaterThanOrEqualTo(0);
            (cardBox.X + cardBox.Width).ShouldBeLessThanOrEqualTo(width);
            await Expect(firstCard.Locator("[data-cy^='column-actions-']").First).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(".+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            var child = list.Locator(".download-card--child").First;
            await child.ScrollIntoViewIfNeededAsync();
            var childBox = await child.BoundingBoxAsync();
            childBox!.X.ShouldBeLessThan(24);
            (childBox.X + childBox.Width).ShouldBeGreaterThan(width - 24);
            await NoHorizontalOverflow(page);
            await Expect(list.GetByTestId($"column-title-{first}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-status-{first}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-percentage-{first}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-dataReceived-{first}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-dataTotal-{first}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-downloadSpeed-{first}")).ToBeVisibleAsync();
            await Expect(page.GetByTestId($"column-timeRemaining-{first}")).ToBeVisibleAsync();
            var toggle = list.GetByTestId($"download-node-toggle-{parent}");
            var cards = list.Locator(".download-card");
            await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(cards).ToHaveCountAsync(5);
            await toggle.ClickAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(cards).ToHaveCountAsync(3);
            await Expect(list.GetByTestId($"column-status-{third}")).ToBeVisibleAsync();
            await toggle.ClickAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(cards).ToHaveCountAsync(5);
            var parentCard = toggle.Locator("xpath=ancestor::*[contains(concat(' ', normalize-space(@class), ' '), ' download-card ')][1]");
            var parentCheckbox = parentCard.GetByRole(AriaRole.Checkbox);
            await parentCheckbox.ClickAsync();
            var childCheckbox = list.Locator(".download-card--child").First.GetByRole(AriaRole.Checkbox);
            await childCheckbox.ClickAsync();
            await Expect(childCheckbox).ToHaveAttributeAsync("aria-checked", "false");
            await Expect(parentCheckbox).ToHaveAttributeAsync("aria-checked", "mixed");
            var otherCard = list.GetByTestId($"download-node-toggle-{otherParent}").Locator("xpath=ancestor::*[contains(concat(' ', normalize-space(@class), ' '), ' download-card ')][1]");
            await otherCard.GetByRole(AriaRole.Checkbox).ClickAsync();
            await Expect(otherCard.GetByRole(AriaRole.Checkbox)).ToHaveAttributeAsync("aria-checked", "true");
            await Expect(childCheckbox).ToHaveAttributeAsync("aria-checked", "false");
            await Expect(parentCheckbox).ToHaveAttributeAsync("aria-checked", "mixed");
            var details = page.GetByTestId($"column-actions-details-{first}");
            await details.ScrollIntoViewIfNeededAsync();
            await Expect(details).ToBeVisibleAsync();
            await details.ClickAsync();
            await Expect(page.GetByTestId("download-details-dialog-title")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("dialog-close-button")).ToBeVisibleAsync();
            var dialog = await page.Locator(".q-dialog").BoundingBoxAsync();
            dialog!.X.ShouldBeGreaterThanOrEqualTo(0);
            await Expect(page.Locator(".q-dialog")).ToHaveAttributeAsync("aria-label", "First nested download");
            var pathRow = page.GetByTestId("download-details-dialog-download-path").Locator("xpath=ancestor::tr");
            var pathCells = pathRow.Locator("td");
            (await pathCells.CountAsync()).ShouldBe(2);
            var labelBox = await pathCells.Nth(0).BoundingBoxAsync();
            var valueBox = await pathCells.Nth(1).BoundingBoxAsync();
            Math.Abs(labelBox!.Width - valueBox!.Width).ShouldBeLessThanOrEqualTo(1f);
            valueBox.Y.ShouldBeGreaterThanOrEqualTo(labelBox.Y + labelBox.Height - 1);
            (dialog.X + dialog.Width).ShouldBeLessThanOrEqualTo(width + 1);
            await NoHorizontalOverflow(page);
        });
    }

    [Test]
    public async Task ShouldKeepComparisonDialogReadableOnPhoneAndDesktop()
    {
        var app = Movies(10);
        var movie = app.Media[0];
        movie.ComparisonId = 3;
        movie.Title = "A deliberately long comparison title that must not consume the dialog";
        app.Get("/api/PlexMedia/comparison-details/1", _ => BrowserApp.Result(new
        {
            plexMediaId = 1, type = "Movie", state = "Missing",
            rows = new[] { new { plexMediaId = 1, plexLibraryId = 1, plexServerId = 1, type = "Movie", title = movie.Title, state = "Missing", remoteQuality = "FullHD", ownedQuality = "None", children = Array.Empty<object>() } },
        }));
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/movies/1");
            await Loaded(page);
            await page.GetByTestId("comparison-chip-Missing").First.ClickAsync();
            var dialog = page.GetByTestId("media-comparison-details-dialog");
            await Expect(dialog).ToBeVisibleAsync();
            var table = page.GetByTestId("media-comparison-details-table");
            var text = table.Locator(".media-comparison-details__row-content .q-text");
            await Expect(text.First).ToBeVisibleAsync();
            (await table.Locator(".p-treetable-table-container").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1")).ShouldBeTrue();
            (await text.EvaluateAllAsync<bool>("els => els.every(el => el.scrollWidth <= el.clientWidth + 1 && el.scrollHeight <= el.clientHeight + 1)")).ShouldBeTrue();
            await NoHorizontalOverflow(page);
            var download = await page.GetByTestId("media-comparison-details-dialog-download-button").BoundingBoxAsync();
            download!.Height.ShouldBeInRange(44, 48);
            (download.X + download.Width).ShouldBeLessThanOrEqualTo(320);
            await page.Keyboard.PressAsync("Escape");
            await Expect(dialog).ToBeHiddenAsync();
            await page.SetViewportSizeAsync(1280, 800);
            await page.GetByTestId("comparison-chip-Missing").First.ClickAsync();
            await Expect(dialog).ToBeVisibleAsync();
            await Expect(page.Locator(".media-comparison-details__header [data-cy='media-comparison-details-dialog-download-button']")).ToBeVisibleAsync();
            await Expect(page.Locator(".dialog-container-actions")).ToHaveCountAsync(0);
        });
    }
}
