using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class DirectoryBrowserTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string ENDPOINT = "/api/FolderPath";
    private const string LOOKUP = ENDPOINT + "/directory";
    private const string CONFIRM = "directory-browser-confirm-button";
    private const string PATH_FIELD = "directory-browser-path-field";
    private const string MUSIC = "custom-music-folder-";
    private const string MOVIE = "default-movie-folder-";
    private static readonly string[] _directories = ["Downloads", "Movies", "TvShows", "Music", "Photos", "Other"];
    private static object Entry(string path, bool readable = true) => new { name = path.Split('/').Last(), path, type = "Folder", extension = "", size = 0, lastModified = "", hasReadPermission = readable, hasWritePermission = path != "/read-only" };
    private static object Listing(string path) => new
    {
        current = path.Length == 0 ? null : Entry(path), parent = path == "/WRONG-PATH/KeyboardMovies" ? "/WRONG-PATH" : "/",
        directories = path switch
        {
            "" or "/" => _directories.Select(name => Entry("/" + name)).ToArray(),
            "/WRONG-PATH" => [Entry("/WRONG-PATH/Locked", false), Entry("/WRONG-PATH/KeyboardMovies")],
            _ => Array.Empty<object>(),
        },
        files = Array.Empty<object>(),
    };

    internal static BrowserApp Paths(string? fail = null, Task? holdRename = null)
    {
        var app = new BrowserApp(0);
        app.Accounts.Clear();
        for (var i = 0; i < app.Folders.Count; i++)
            app.Folders[i] = app.Folders[i] with
            {
                Directory = "/WRONG-PATH",
                IsValid = false,
                Health = FolderPathHealth.Missing,
                HealthReason = "The configured directory does not exist.",
            };
        app.Get(LOOKUP, ctx => BrowserApp.Result(Listing(ctx.Request.Query["path"].ToString())));
        var next = 11;
        async Task<object?> Save(HttpContext ctx)
        {
            var body = (await ctx.Request.ReadFromJsonAsync<FolderPathDTO>())!;
            var id = body.Id;
            var operation = ctx.Request.Method == "POST" ? "create" : body.DisplayName == "Retry Music Name" ? "rename" : "update";
            if (fail == operation)
            {
                fail = null;
                return BrowserApp.Error(500, operation + " persistence unavailable");
            }
            if (operation == "rename" && holdRename != null) await holdRename.WaitAsync(ctx.RequestAborted);
            body = body with { IsValid = true, Health = FolderPathHealth.Writable, HealthReason = "Directory exists and is writable." };
            if (operation == "create")
            {
                id.ShouldBe(0);
                body.Id = next++;
                app.Folders.Add(body);
            }
            else app.Folders[app.Folders.FindIndex(row => row.Id == id)] = body;
            return body;
        }
        app.Post(ENDPOINT, Save);
        app.Put(ENDPOINT, Save);
        app.Delete(ENDPOINT + "/11", _ =>
        {
            if (fail == "delete")
            {
                fail = null;
                return BrowserApp.Result(BrowserApp.Error(500, "delete persistence unavailable"));
            }
            app.Folders.RemoveAll(row => row.Id == 11).ShouldBe(1);
            return BrowserApp.Result(true);
        });
        return app;
    }

    private static async Task Choose(IPage page, string name, bool up)
    {
        if (up) await page.GetByTestId("directory-browser-row-return").ClickAsync();
        await page.GetByTestId("directory-browser-rows").GetByText(name, new() { Exact = true }).ClickAsync();
        await Expect(page.GetByTestId(PATH_FIELD).Locator("input")).ToHaveValueAsync("/" + name);
        await page.GetByTestId(CONFIRM).ClickAsync();
    }

    internal static async Task Correct(IPage page, string type, string name)
    {
        if (new Uri(page.Url).AbsolutePath == "/settings/paths") await page.GetByTestId("folder-path-tab-" + type).ClickAsync();
        var prefix = $"default-{type}-";
        await Expect(page.GetByTestId(prefix + "valid-icon")).ToContainClassAsync("invalid-icon");
        await page.GetByTestId(prefix + "edit-button").ClickAsync();
        await Choose(page, name, true);
        await Expect(page.GetByTestId(prefix + "input")).ToHaveValueAsync("/" + name);
        await Expect(page.GetByTestId(prefix + "valid-icon")).ToContainClassAsync("valid-icon");
        await Expect(page.GetByTestId(CONFIRM)).ToHaveCountAsync(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSaveOnlyTheVerifiedMoviePath(bool keyboard)
    {
        var app = Paths();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookups = new List<string>();
        app.Get(LOOKUP, async ctx =>
        {
            var path = ctx.Request.Query["path"].ToString();
            lookups.Add(path);
            if (path == "/pending") await release.Task.WaitAsync(ctx.RequestAborted);
            return path == "/failed" ? BrowserApp.Error(500, "Directory lookup unavailable") : Listing(path);
        });
        await app.RunAsync(Browser, async page =>
        {
            var saves = 0;
            page.Request += (_, request) => { if (request.Method == "PUT" && request.Url == app.Url(ENDPOINT)) saves++; };
            await page.GotoAsync("/settings/paths");
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            var tab = page.GetByTestId("folder-path-tab-movie-folder");
            await tab.ClickAsync();
            await page.GetByTestId(MOVIE + "edit-button").ClickAsync();
            var field = page.GetByTestId(PATH_FIELD);
            var input = field.Locator("input");
            var confirm = page.GetByTestId(CONFIRM);
            await Expect(confirm).ToBeEnabledAsync();
            const string root = "/WRONG-PATH";
            const string child = root + "/KeyboardMovies";
            if (keyboard)
            {
                await Expect(page.GetByTestId("directory-browser-navigate-0")).ToBeDisabledAsync();
                var back = page.GetByTestId("directory-browser-navigate-return");
                await Expect(back).ToHaveAttributeAsync("aria-label", "Back");
                foreach (var key in new[] { "Enter", "Space" })
                {
                    await Expect(confirm).ToBeEnabledAsync();
                    await Expect(back).ToBeEnabledAsync();
                    await input.FocusAsync();
                    await Expect(input).ToBeFocusedAsync();
                    await page.Keyboard.PressAsync("Tab");
                    await Expect(back).ToBeFocusedAsync();
                    await Expect(back.Locator(".q-focus-helper")).Not.ToHaveCSSAsync("opacity", "0");
                    await page.Keyboard.PressAsync("Tab");
                    await Expect(page.GetByTestId("directory-browser-rows")).ToBeFocusedAsync();
                    await page.Keyboard.PressAsync("Tab");
                    var next = page.GetByTestId("directory-browser-navigate-1");
                    await Expect(next).ToBeFocusedAsync();
                    await Expect(next.Locator(".q-focus-helper")).Not.ToHaveCSSAsync("opacity", "0");
                    await page.Keyboard.PressAsync(key);
                    await Expect(input).ToHaveValueAsync(child);
                    await Expect(confirm).ToBeEnabledAsync();
                    if (key == "Space") break;
                    await input.FocusAsync();
                    await page.Keyboard.PressAsync("Tab");
                    await Expect(back).ToBeFocusedAsync();
                    await page.Keyboard.PressAsync("Space");
                    await Expect(input).ToHaveValueAsync(root);
                }
                lookups.ShouldBe(new[] { root, child, root, child });
            }
            else
            {
                try
                {
                    await page.RunAndWaitForRequestAsync(() => input.FillAsync("/pending"), r => r.Url.Contains("/directory?") && r.Url.Contains("pending"));
                    await Expect(field.Locator(".q-spinner")).ToBeVisibleAsync();
                    await Expect(input).ToHaveAttributeAsync("aria-busy", "true");
                    await Expect(input).ToBeEditableAsync();
                    await Expect(page.GetByTestId("directory-browser-row-return")).ToHaveCountAsync(0);
                    await Expect(confirm).ToBeDisabledAsync();
                    await confirm.ClickAsync(new() { Force = true });
                    foreach (var path in new[] { "failed", "read-only" })
                    {
                        var response = await page.RunAndWaitForResponseAsync(() => input.FillAsync("/" + path), r => r.Url.Contains("/directory?") && r.Url.Contains(path));
                        response.Status.ShouldBe(path == "failed" ? 500 : 200);
                        await Expect(field.Locator(".q-spinner")).ToHaveCountAsync(0);
                        await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
                        await Expect(confirm).ToBeDisabledAsync();
                    }
                }
                finally { release.TrySetResult(); }
                await Expect(input).ToHaveValueAsync("/read-only");
                await Expect(input).ToHaveAttributeAsync("aria-busy", "false");
                await Expect(page.GetByTestId("directory-browser-row-return")).ToBeVisibleAsync();
                await confirm.ClickAsync(new() { Force = true });
                saves.ShouldBe(0);
                await input.FillAsync("/verified");
                await Expect(confirm).ToBeEnabledAsync();
            }
            await confirm.PressAsync("Enter");
            var expected = keyboard ? child : "/verified";
            await Expect(page.GetByTestId(MOVIE + "input")).ToHaveValueAsync(expected);
            saves.ShouldBe(1);
            app.Folders[1].FolderType.ShouldBe(FolderType.MovieFolder);
            app.Folders[1].IsDefault.ShouldBeTrue();
            await page.ReloadAsync();
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            await tab.ClickAsync();
            await Expect(page.GetByTestId(MOVIE + "input")).ToHaveValueAsync(expected);
        });
    }

    [Test]
    [Arguments("update")]
    [Arguments("create")]
    [Arguments("rename")]
    [Arguments("delete")]
    public async Task ShouldPreserveRejectedChangesAndRetryOnlyTheSelectedRow(string operation)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var app = Paths(operation, release.Task);
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/paths");
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            var tab = page.GetByTestId("folder-path-tab-music-folder");
            await tab.ClickAsync();
            var update = operation == "update";
            var editDefault = page.GetByTestId("default-music-folder-edit-button");
            var custom = page.GetByTestId(MUSIC + "input");
            var error = operation + " persistence unavailable";
            await (update ? editDefault : page.GetByTestId("music-folder-add-button")).ClickAsync();
            await Choose(page, update ? "Photos" : "Music", update);
            if (operation is "create" or "update")
            {
                await Expect(page.GetByTestId("directory-browser-save-error")).ToContainTextAsync(error);
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
                var target = update ? page.GetByTestId("default-music-folder-input") : custom;
                if (update) await Expect(target).ToHaveValueAsync("/WRONG-PATH");
                else await Expect(target).ToHaveCountAsync(0);
                await page.GetByTestId(CONFIRM).ClickAsync();
                await Expect(page.GetByTestId(CONFIRM)).ToHaveCountAsync(0);
                await Expect(target).ToHaveValueAsync(update ? "/Photos" : "/Music");
                return;
            }
            await Expect(custom).ToHaveValueAsync("/Music");
            if (operation == "delete")
            {
                await page.GetByTestId(MUSIC + "delete-button").ClickAsync();
                var button = page.GetByTestId("confirmation-dialog-confirmation-button");
                await button.ClickAsync();
                await Expect(page.GetByTestId("confirmation-dialog")).ToContainTextAsync(error);
                await Expect(custom).ToHaveValueAsync("/Music");
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
                await button.ClickAsync();
                await Expect(page.GetByTestId("confirmation-dialog")).ToHaveCountAsync(0);
                await Expect(custom).ToHaveCountAsync(0);
                return;
            }
            var row = page.Locator(".folder-path-row:has([data-cy=custom-music-folder-row])");
            var edit = page.GetByTestId(MUSIC + "edit-button");
            const string name = "Retry Music Name";
            async Task Rename()
            {
                await row.Locator(".editable-text-item").ClickAsync();
                var field = page.Locator(".q-popup-edit input");
                await field.FillAsync(name);
                await field.PressAsync("Enter");
            }
            try
            {
                await Rename();
                await Expect(page.GetByRole(AriaRole.Alert).Filter(new() { HasText = error })).ToBeVisibleAsync();
                await Expect(row).Not.ToContainTextAsync(name);
                await Rename();
                await Expect(edit).ToBeDisabledAsync();
                await Expect(editDefault).ToBeEnabledAsync();
            }
            finally { release.TrySetResult(); }
            await Expect(row).ToContainTextAsync(name);
            await edit.ClickAsync();
            await Choose(page, "Photos", true);
            await Expect(custom).ToHaveValueAsync("/Photos");
            await page.ReloadAsync();
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            await tab.ClickAsync();
            await Expect(custom).ToHaveValueAsync("/Photos");
            await Expect(row).ToContainTextAsync(name);
        });
    }
}
