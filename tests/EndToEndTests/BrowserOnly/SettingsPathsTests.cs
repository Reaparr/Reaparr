using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class SettingsPathsTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldShowAndChangeDefaultDestinationsAcrossMediaFamiliesAndReload()
    {
        var app = new BrowserApp(0);
        foreach (var folder in app.Folders) folder.DisplayName = folder.FolderType.ToString();
        app.Get("/api/FolderPath/directory", ctx =>
        {
            var directory = ctx.Request.Query["path"].ToString();
            return BrowserApp.Result(new { current = new { name = directory.Trim('/'), path = directory, type = "Folder", extension = "", size = 0, lastModified = "", hasReadPermission = true, hasWritePermission = true }, directories = Array.Empty<object>(), files = Array.Empty<object>(), parent = "/" });
        });
        app.Put("/api/FolderPath", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<FolderPathDTO>())!;
            var index = app.Folders.FindIndex(item => item.Id == request.Id);
            return app.Folders[index] = request;
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/settings/paths");
            foreach (var family in new[] { ("download-folder", "/media/Download"), ("movie-folder", "/media/Movie"), ("tv-show-folder", "/media/TvShow"), ("music-folder", "/media/Music"), ("photos-folder", "/media/Photos"), ("other-videos-folder", "/media/OtherVideos") })
            {
                var tab = page.GetByTestId($"folder-path-tab-{family.Item1}");
                await tab.ClickAsync();
                await Expect(tab).ToHaveAttributeAsync("aria-selected", "true");
                (await tab.GetAttributeAsync("aria-label")).ShouldNotBeNullOrEmpty();
                await Expect(tab.Locator(".q-icon").First).ToBeVisibleAsync();
                await Expect(page.GetByTestId($"default-{family.Item1}-delete-button")).ToHaveCountAsync(0);
                var add = (await page.GetByTestId($"{family.Item1}-add-button").BoundingBoxAsync())!;
                Math.Min(add.Width, add.Height).ShouldBeGreaterThanOrEqualTo(44f);
                var edit = page.GetByTestId($"default-{family.Item1}-edit-button");
                await Expect(edit).ToBeVisibleAsync();
                (await edit.EvaluateAsync<decimal>("element => element.getBoundingClientRect().width")).ShouldBeGreaterThanOrEqualTo(44m);
                (await edit.EvaluateAsync<decimal>("element => element.getBoundingClientRect().height")).ShouldBeGreaterThanOrEqualTo(44m);
                await edit.ClickAsync();
                var confirm = page.GetByTestId("directory-browser-confirm-button");
                await Expect(confirm).ToBeEnabledAsync();
                await confirm.ClickAsync();
                await Expect(confirm).ToHaveCountAsync(0);
                await Expect(page.GetByTestId($"default-{family.Item1}-input")).ToHaveValueAsync(family.Item2);
            }
            (await page.EvaluateAsync<int>("document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(321);
            await page.SetViewportSizeAsync(1280, 800);
            var tabMovie = page.GetByTestId("folder-path-tab-movie-folder");
            await tabMovie.ClickAsync();
            await page.GetByTestId("default-movie-folder-edit-button").ClickAsync();
            var pathField = page.GetByTestId("directory-browser-path-field").Locator("input");
            await page.RunAndWaitForResponseAsync(() => pathField.FillAsync("/MoviesChanged"), r => r.Url.Contains("MoviesChanged"));
            await Expect(page.GetByTestId("directory-browser-confirm-button")).ToBeEnabledAsync();
            await page.GetByTestId("directory-browser-confirm-button").ClickAsync();
            await Expect(page.GetByTestId("default-movie-folder-input")).ToHaveValueAsync("/MoviesChanged");
            await page.ReloadAsync();
            await tabMovie.ClickAsync();
            await Expect(page.GetByTestId("default-movie-folder-input")).ToHaveValueAsync("/MoviesChanged");
            foreach (var family in new[] { ("download-folder", "/media/Download"), ("movie-folder", "/MoviesChanged"), ("tv-show-folder", "/media/TvShow"), ("music-folder", "/media/Music"), ("photos-folder", "/media/Photos"), ("other-videos-folder", "/media/OtherVideos") })
            {
                var tab = page.GetByTestId($"folder-path-tab-{family.Item1}");
                await tab.ClickAsync();
                await Expect(page.GetByTestId($"default-{family.Item1}-input")).ToHaveValueAsync(family.Item2);
            }
        });
    }

    [Test]
    public async Task ShouldKeepCustomDestinationsSeparateAcrossRenameDeleteAndReload()
    {
        var app = DirectoryBrowserTests.Paths();
        await app.RunAsync(Browser, async page =>
        {
            var writes = new List<int>();
            var deletes = 0;
            page.Request += (_, r) =>
            {
                if (r.Method == "PUT" && r.Url == app.Url("/api/FolderPath")) writes.Add(JsonSerializer.Deserialize<FolderPathDTO>(r.PostData!, DefaultJsonSerializerOptions.ConfigStandard)!.Id);
                if (r.Method == "DELETE") deletes++;
            };
            await page.GotoAsync("/settings/paths");
            var families = new[] { ("music-folder", "Music", PlexMediaType.MusicArtist, "Music"), ("photos-folder", "Photos", PlexMediaType.PhotoAlbum, "Photos"), ("other-videos-folder", "Other", PlexMediaType.OtherVideos, "Other Videos") };
            var confirm = page.GetByTestId("directory-browser-confirm-button");
            async Task Choose(string directory)
            {
                await page.GetByTestId("directory-browser-rows").GetByText(directory, new() { Exact = true }).ClickAsync();
                await confirm.ClickAsync();
                await Expect(confirm).ToHaveCountAsync(0);
            }
            foreach (var (type, name, media, label) in families)
            {
                await DirectoryBrowserTests.Correct(page, type, name);
                await page.GetByTestId(type + "-add-button").ClickAsync();
                await Choose(name);
                await Expect(page.GetByTestId($"custom-{type}-input")).ToHaveValueAsync("/" + name);
                var stored = app.Folders.Last();
                stored.MediaType.ShouldBe(media);
                stored.DisplayName.ShouldBe(label + " Folder Path");
                stored.IsDefault.ShouldBeFalse();
            }
            await page.ReloadAsync();
            foreach (var (type, name, _, _) in families.Reverse())
            {
                await page.GetByTestId("folder-path-tab-" + type).ClickAsync();
                await Expect(page.Locator(".folder-path-row [data-cy$='-row']")).ToHaveCountAsync(2);
                foreach (var prefix in new[] { "default", "custom" }) await Expect(page.GetByTestId($"{prefix}-{type}-input")).ToHaveValueAsync("/" + name);
            }
            await page.GetByTestId("custom-music-folder-edit-button").ClickAsync();
            await page.GetByTestId("directory-browser-row-return").ClickAsync();
            await Choose("Photos");
            await Expect(page.GetByTestId("custom-music-folder-input")).ToHaveValueAsync("/Photos");
            var row = page.Locator(".folder-path-row:has([data-cy=custom-music-folder-row])");
            await row.Locator(".editable-text-item").ClickAsync();
            var editor = page.Locator(".q-popup-edit input");
            await editor.FillAsync("Listening Room");
            await editor.PressAsync("Enter");
            await Expect(row).ToContainTextAsync("Listening Room");
            var delete = page.GetByTestId("custom-music-folder-delete-button");
            await delete.ClickAsync();
            await page.GetByTestId("confirmation-dialog-cancel-button").ClickAsync();
            deletes.ShouldBe(0);
            await delete.ClickAsync();
            await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            await Expect(row).ToHaveCountAsync(0);
            await page.ReloadAsync();
            await page.GetByTestId("folder-path-tab-music-folder").ClickAsync();
            await Expect(page.GetByTestId("default-music-folder-input")).ToHaveValueAsync("/Music");
            await Expect(row).ToHaveCountAsync(0);
            await page.GetByTestId("folder-path-tab-photos-folder").ClickAsync();
            await Expect(page.GetByTestId("custom-photos-folder-input")).ToHaveValueAsync("/Photos");
            writes.ShouldBe([4, 5, 6, 11, 11]);
            deletes.ShouldBe(1);
        });
    }
}
