using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class SettingsAdvancedTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldPersistScheduleAndSegmentPreferences()
    {
        var app = new BrowserApp();
        app.Settings.DownloadManagerSettings.DownloadSegments = 4;
        var originalServers = app.Settings.ServerSettings;
        var saves = new List<SettingsModelDTO>();
        app.Put("/api/Settings", async ctx =>
        {
            var body = (await ctx.Request.ReadFromJsonAsync<SettingsModelDTO>())!;
            saves.Add(body);
            return app.Settings = body;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/advanced");
            var segmentSlider = page.Locator("[role=slider] [tabindex='0']").First;
            await Expect(segmentSlider).ToBeVisibleAsync();
            var segmentResponse = await page.RunAndWaitForResponseAsync(() => segmentSlider.PressAsync("ArrowRight"), response => response.Url == app.Url("/api/Settings") && response.Request.Method == "PUT");
            segmentResponse.Status.ShouldBe(200);
            saves[^1].DownloadManagerSettings.DownloadSegments.ShouldBe(5);
            await page.GetByTestId("schedule-limit-mode").ClickAsync();
            var limitInput = page.GetByTestId("schedule-limit-input").Locator("input");
            await limitInput.FillAsync("0");
            await page.GetByTestId("schedule-weekday-work-hours").ClickAsync();
            await Expect(page.GetByText("Enter a speed limit first.").First).ToBeVisibleAsync();
            await Expect(page.GetByTestId("schedule-speed-required")).ToBeVisibleAsync();
            await limitInput.FillAsync("4000");
            await limitInput.BlurAsync();
            app.Settings.DownloadManagerSettings.DownloadSchedule.Days.ShouldBeEmpty();
            var weekday = page.GetByTestId("schedule-weekday-work-hours");
            await Expect(weekday).ToBeEnabledAsync();
            var policyResponse = await page.RunAndWaitForResponseAsync(() => weekday.ClickAsync(), response => response.Url.Contains("/api/Settings") && response.Request.Method == "PUT");
            policyResponse.Status.ShouldBe(200);
            var days = saves[^1].DownloadManagerSettings.DownloadSchedule.Days;
            days.Count.ShouldBe(5);
            foreach (var day in new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" })
                days[day].ShouldBe(new Dictionary<string, int?> { ["09:00"] = 4000, ["18:00"] = null });
            saves[^1].ServerSettings.Data.ShouldBe(originalServers.Data);
            var enable = page.GetByTestId("schedule-enable");
            await Expect(enable).ToBeVisibleAsync();
            var enabledResponse = await page.RunAndWaitForResponseAsync(() => enable.ClickAsync(), response => response.Url.Contains("/api/Settings") && response.Request.Method == "PUT");
            enabledResponse.Status.ShouldBe(200);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("schedule-enable")).ToHaveAttributeAsync("aria-checked", "true");
            app.Settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
            saves.ShouldNotBeEmpty();
        });
    }

    [Test]
    public async Task ShouldRetainFailedScheduleDraftAcrossSegmentSaveAndPersistTimezoneChange()
    {
        var app = new BrowserApp();
        var original = app.Settings.DownloadManagerSettings;
        original.DownloadSegments = 5;
        original.DownloadSchedule.Enabled = true;
        original.DownloadSchedule.Days["Monday"] = new() { ["09:00"] = 4000, ["18:00"] = null };
        var servers = app.Settings.ServerSettings;
        var rejectEditedRange = true;
        var scheduleGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayedSegmentsSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Put("/api/Settings", async ctx =>
        {
            var body = (await ctx.Request.ReadFromJsonAsync<SettingsModelDTO>())!;
            var manager = body.DownloadManagerSettings;
            var limit = manager.DownloadSchedule.Days.GetValueOrDefault("Monday")?.GetValueOrDefault("09:30");
            if (rejectEditedRange && limit == 6000)
            {
                rejectEditedRange = false;
                return BrowserApp.Error(503, "Schedule persistence unavailable");
            }
            if (manager.DownloadSegments == 6 && limit is null)
            {
                delayedSegmentsSave.TrySetResult();
                await scheduleGate.Task.WaitAsync(ctx.RequestAborted);
            }
            return app.Settings = body;
        });
        try
        {
            await app.RunAsync(Browser, async page =>
            {
                await page.GotoAsync("/settings/advanced");
                await page.GetByTestId("schedule-limit-mode").ClickAsync();
                var speedInput = page.GetByTestId("schedule-limit-input").Locator("input");
                await speedInput.FillAsync("4000");
                await speedInput.BlurAsync();
                await page.GetByTestId("schedule-cell-0-19").ClickAsync();
                await Expect(page.GetByTestId("schedule-from")).ToContainTextAsync("09:30");
                var speed = page.GetByTestId("schedule-limit-input").Locator("input");
                var failed = await page.RunAndWaitForResponseAsync(async () =>
                {
                    await speed.FillAsync("6000");
                    await speed.BlurAsync();
                }, response => response.Url == app.Url("/api/Settings") && response.Request.Method == "PUT");
                failed.Status.ShouldBe(503);
                await Expect(page.GetByTestId("schedule-save-error")).ToBeVisibleAsync();
                await Expect(page.GetByTestId("schedule-retry")).ToBeEnabledAsync();
                await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
                (await page.GetByTestId("schedule-cell-0-19").GetAttributeAsync("aria-label"))!.ShouldContain("4,000 kB/s");
                var slider = page.Locator("[role=slider] [tabindex='0']").First;
                await Expect(slider).ToBeVisibleAsync();
                var pending = page.RunAndWaitForResponseAsync(() => slider.PressAsync("ArrowRight"), response => response.Url == app.Url("/api/Settings") && response.Request.Method == "PUT");
                await delayedSegmentsSave.Task.WaitAsync(TimeSpan.FromSeconds(10));
                scheduleGate.SetResult();
                var segmentResponse = await pending;
                segmentResponse.Status.ShouldBe(200);
                app.Settings.DownloadManagerSettings.DownloadSchedule.Days["Monday"].ShouldBe(original.DownloadSchedule.Days["Monday"]);
                new string((await speed.InputValueAsync()).Where(char.IsDigit).ToArray()).ShouldBe("6000");
                await Expect(page.GetByTestId("schedule-save-error")).ToBeVisibleAsync();
                var retryResponse = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("schedule-retry").ClickAsync(), response => response.Url.Contains("/api/Settings") && response.Request.Method == "PUT");
                retryResponse.Status.ShouldBe(200);
                await Expect(page.GetByTestId("schedule-save-error")).ToHaveCountAsync(0);

                var policy = app.Settings.DownloadManagerSettings.DownloadSchedule;
                policy.Days["Monday"].ShouldBe(new Dictionary<string, int?> { ["09:00"] = 4000, ["09:30"] = 6000, ["10:00"] = 4000, ["18:00"] = null });
                await page.ReloadAsync();
                await Expect(page.GetByTestId("schedule-enable")).ToHaveAttributeAsync("aria-checked", "true");
                foreach (var (cell, text) in new[] { ("0-19", "6,000 kB/s"), ("0-20", "4,000 kB/s"), ("0-36", "Unlimited"), ("6-18", "Unlimited") })
                    (await page.GetByTestId("schedule-cell-" + cell).GetAttributeAsync("aria-label"))!.ShouldContain(text);
                await page.GotoAsync("/settings/ui");
                var timeZone = page.GetByTestId("time-zone");
                await timeZone.FillAsync("Africa/Algiers");
                var option = page.GetByRole(AriaRole.Option).Filter(new() { HasText = "Africa/Algiers" }).First;
                var zoneResponse = await page.RunAndWaitForResponseAsync(() => option.ClickAsync(), response => response.Url.Contains("/api/Settings") && response.Request.Method == "PUT");
                zoneResponse.Status.ShouldBe(200);
                app.Settings.DateTimeSettings.TimeZone.ShouldBe("Africa/Algiers");
                await page.ReloadAsync();
                await page.GotoAsync("/settings/advanced");
                await Expect(page.GetByTestId("download-schedule-section")).ToContainTextAsync("Africa/Algiers (UTC+01:00)");
                var persisted = app.Settings.DownloadManagerSettings.DownloadSchedule;
                persisted.Enabled.ShouldBe(policy.Enabled);
                persisted.Days.Count.ShouldBe(policy.Days.Count);
                foreach (var (day, limits) in policy.Days) persisted.Days[day].ShouldBe(limits);
                app.Settings.ServerSettings.Data.ShouldBe(servers.Data);
            });
        }
        finally { scheduleGate.TrySetResult(); }
    }
}
