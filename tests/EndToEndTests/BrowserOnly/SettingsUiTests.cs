using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class SettingsUiTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldPersistDisplayAndConfirmationPreferences()
    {
        var app = new BrowserApp(0);
        app.Settings.DateTimeSettings.ShowRelativeDates = false;
        var saves = 0;
        app.Put("/api/Settings", async ctx =>
        {
            saves++;
            return app.Settings = (await ctx.Request.ReadFromJsonAsync<SettingsModelDTO>())!;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(320, 568);
            await page.GotoAsync("/settings/ui");
            (string Control, Func<ConfirmationSettingsDTO, bool> Read)[] confirmationNames =
            [
                ("movie", s => s.AskDownloadMovieConfirmation), ("tvshow", s => s.AskDownloadTvShowConfirmation),
                ("season", s => s.AskDownloadSeasonConfirmation), ("episode", s => s.AskDownloadEpisodeConfirmation),
                ("music-artist", s => s.AskDownloadMusicArtistConfirmation), ("music-album", s => s.AskDownloadMusicAlbumConfirmation),
                ("music-track", s => s.AskDownloadMusicTrackConfirmation), ("photo-album", s => s.AskDownloadPhotoAlbumConfirmation),
                ("photo-image", s => s.AskDownloadPhotoImageConfirmation), ("other-videos", s => s.AskDownloadOtherVideosConfirmation),
            ];
            foreach (var (name, read) in confirmationNames.Skip(4))
            {
                var toggle = page.GetByTestId($"ask-download-{name}-confirmation");
                if (!await toggle.IsVisibleAsync()) await toggle.ScrollIntoViewIfNeededAsync();
                await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
                var save = await page.RunAndWaitForResponseAsync(() => toggle.ClickAsync(), response => response.Url.Contains("/api/Settings") && response.Request.Method == "PUT");
                save.Status.ShouldBe(200);
                await Expect(toggle).ToHaveAttributeAsync("aria-checked", "false");
                read(app.Settings.ConfirmationSettings).ShouldBeFalse();
            }
            saves.ShouldBe(6);
            await page.ReloadAsync();
            foreach (var (name, _) in confirmationNames.Skip(4))
                await Expect(page.GetByTestId($"ask-download-{name}-confirmation")).ToHaveAttributeAsync("aria-checked", "false");
            foreach (var (name, _) in confirmationNames.Take(4))
            {
                var toggle = page.GetByTestId($"ask-download-{name}-confirmation");
                await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
                await page.RunAndWaitForResponseAsync(() => toggle.ClickAsync(), r => r.Request.Method == "PUT" && r.Url == app.Url("/api/Settings"));
            }
            await Expect(page.GetByTestId("time-zone")).ToBeVisibleAsync();
            await page.SetViewportSizeAsync(1280, 800);
            var language = page.GetByTestId("language-selector");
            await language.ClickAsync();
            var german = page.GetByTestId("option-de-DE");
            await Expect(german).ToBeVisibleAsync();
            var languageResponse = await page.RunAndWaitForResponseAsync(() => german.ClickAsync(), response => response.Url.Contains("/api/Settings") && response.Request.Method == "PUT");
            languageResponse.Status.ShouldBe(200);
            app.Settings.LanguageSettings.Language.ShouldBe("de-DE");
            foreach (var (_, read) in confirmationNames.Take(4)) read(app.Settings.ConfirmationSettings).ShouldBeFalse();
            await page.ReloadAsync();
            await Expect(page.GetByTestId("language-selector")).ToContainTextAsync("Deutsch");
            foreach (var (selector, option, read, value) in new (string, string, Func<DateTimeSettingsDTO, string>, string)[]
            {
                ("short-date-format", "option-yyyy-MM-dd", s => s.ShortDateFormat, "yyyy-MM-dd"),
                ("long-date-format", "option-EEEE, MMMM dd, yyyy", s => s.LongDateFormat, "EEEE, MMMM dd, yyyy"),
                ("time-format", "option-pp", s => s.TimeFormat, "pp"),
            })
            {
                await page.GetByTestId(selector).ClickAsync();
                var choice = page.GetByTestId(option);
                var response = await page.RunAndWaitForResponseAsync(() => choice.ClickAsync(), result => result.Url.Contains("/api/Settings") && result.Request.Method == "PUT");
                response.Status.ShouldBe(200);
                read(app.Settings.DateTimeSettings).ShouldBe(value);
            }
            var relative = page.GetByTestId("relative-date");
            var relativeResponse = await page.RunAndWaitForResponseAsync(() => relative.ClickAsync(), result => result.Url.Contains("/api/Settings") && result.Request.Method == "PUT");
            relativeResponse.Status.ShouldBe(200);
            app.Settings.DateTimeSettings.ShowRelativeDates.ShouldBeTrue();
            await page.ReloadAsync();
            await Expect(page.GetByTestId("relative-date")).ToHaveAttributeAsync("aria-checked", "true");
        });
    }
}
