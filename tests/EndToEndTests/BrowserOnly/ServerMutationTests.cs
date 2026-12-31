using System.Text.Json;
using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using static Reaparr.EndToEndTests.ServerDialogTests;
using static Reaparr.EndToEndTests.ActivityTests;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class ServerMutationTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private const string TARGET = "/api/PlexServer/1";
    private const string DELETE_JOB = "DeletePlexServerJob";
    private const string CONFIRM = "confirmation-dialog-confirmation-button";
    private const string DRAWER = "server-drawer-item-1";
    private static async Task Removed(IPage page)
    {
        await Expect(page.GetByTestId("confirmation-dialog")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("server-dialog-cy")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId(DRAWER)).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("server-drawer-item-2").First).ToBeVisibleAsync();
    }

    [Test]
    public async Task ShouldRemoveAcceptedDeletionBeforeLostResponseWithoutRefreshingAccounts()
    {
        var app = Servers(2);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var deletes = 0;
        app.Get("/api/PlexAccount", _ => { reads++; return BrowserApp.Result(app.Accounts); });
        await app.RunAsync(Browser, async page =>
        {
            await page.RouteAsync(app.Url(TARGET), async route =>
            {
                route.Request.Method.ShouldBe("DELETE");
                deletes++;
                requested.TrySetResult();
                await release.Task;
                await route.AbortAsync("connectionreset");
            });
            await page.GotoAsync("/empty");
            await Show(page, 5);
            var initial = reads;
            await page.GetByTestId("delete-server-button").ClickAsync();
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            page.RequestFailed += (_, request) => { if (request.Method == "DELETE" && request.Url == app.Url(TARGET)) failed.TrySetResult(); };
            try
            {
                await page.GetByTestId(CONFIRM).ClickAsync();
                await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Expect(page.GetByTestId("confirmation-dialog")).ToBeVisibleAsync();
                await Publish(app, DELETE_JOB, "delete", new { plexServerId = 1, serverName = "Server 1", deletedCount = 0, totalCount = 251 });
                await Removed(page);
            }
            finally { release.TrySetResult(); }
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            deletes.ShouldBe(1);
            reads.ShouldBe(initial);
        });
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRetainConfirmationOnFailureAndPersistRetry(bool delete)
    {
        var app = Servers(2);
        var attempts = 0;
        var error = delete ? "Delete failed" : "Disabling failed";
        var endpoint = delete ? TARGET : TARGET + "/set-server-enabled";
        var progress = new { plexServerId = 1, deletedCount = 250, totalCount = 610 };
        object[] jobs = [];
        object[] failed = [];
        app.Get("/api/BackgroundJobs", _ => BrowserApp.Result(jobs));
        app.Get("/api/PlexServer/deletions", _ => BrowserApp.Result(failed));
        if (delete)
        {
            app.Libraries.RemoveAt(0);
            app.Delete(endpoint, _ =>
            {
                if (++attempts == 1) return BrowserApp.Result(BrowserApp.Error(500, error));
                app.Servers.RemoveAll(server => server.Id == 1);
                failed = [];
                return BrowserApp.Result(new { });
            });
        }
        else app.Put(endpoint, async ctx =>
        {
            var expected = JsonSerializer.SerializeToElement(new { IsEnabled = false }, JsonSerializerOptions.Web);
            JsonElement.DeepEquals(await ctx.Request.ReadFromJsonAsync<JsonElement>(), expected).ShouldBeTrue();
            if (++attempts == 1) return BrowserApp.Error(500, error);
            app.Servers[0].IsEnabled = false;
            return app.Servers[0];
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/empty");
            await Show(page, delete ? 5 : 3);
            var toggle = page.GetByTestId("server-enabled-toggle");
            if (!delete) await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
            await (delete ? page.GetByTestId("delete-server-button") : toggle).ClickAsync();
            if (delete) await Expect(page.GetByTestId("confirmation-dialog")).ToContainTextAsync("This cannot be undone.");
            var confirm = page.GetByTestId(CONFIRM);
            (await page.RunAndWaitForResponseAsync(() => confirm.ClickAsync(), app.Url(endpoint))).Status.ShouldBe(500);
            await Expect(page.GetByTestId("alert-dialog")).ToContainTextAsync(error);
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            await Expect(page.GetByTestId("alert-dialog")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("confirmation-dialog")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("server-dialog-cy")).ToBeAttachedAsync();
            if (!delete) await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
            (await page.RunAndWaitForResponseAsync(() => confirm.ClickAsync(), app.Url(endpoint))).Status.ShouldBe(200);
            await Removed(page);
            attempts.ShouldBe(2);
            await page.ReloadAsync();
            await Expect(page.GetByTestId("page-load-completed")).ToBeVisibleAsync();
            await Removed(page);
            if (!delete) return;
            jobs = [Job(DELETE_JOB, "deleting", progress)];
            await page.ReloadAsync();
            var activity = page.GetByTestId("background-activity-button");
            await activity.ClickAsync();
            await Expect(page.GetByTestId(DELETE_JOB + "activity-button-1")).ToContainTextAsync("250 / 610 (40%)");
            await Publish(app, DELETE_JOB, "deleting", progress, "Failed");
            await Expect(page.GetByTestId("retry-server-deletion-1")).ToBeVisibleAsync();
            await Expect(page.GetByTestId(DRAWER)).ToHaveCountAsync(0);
            jobs = [];
            failed = [new { plexServerId = 1, serverName = "Failed deletion" }];
            await page.ReloadAsync();
            await activity.ClickAsync();
            var failure = page.GetByTestId("server-deletion-failed-1");
            var retry = failure.Locator("button");
            await Expect(retry).ToHaveTextAsync("Retry deletion");
            (await page.RunAndWaitForResponseAsync(() => retry.ClickAsync(), app.Url(endpoint))).Status.ShouldBe(200);
            await Expect(failure).ToHaveCountAsync(0);
            await Publish(app, DELETE_JOB, "retry", new { plexServerId = 1 }, "Completed");
            await Expect(page.GetByTestId("background-activity-button-badge")).ToHaveCountAsync(0);
            await Expect(page.Locator(".q-notification").Filter(new() { HasText = "Deleted Plex server" })).ToBeVisibleAsync();
            await Expect(page.GetByTestId(DRAWER)).ToHaveCountAsync(0);
            attempts.ShouldBe(3);
        });
    }

    private sealed record SettingsPayload(ServerRows ServerSettings);
    private sealed record ServerRows(JsonElement Data);

    [Test]
    public async Task ShouldAppendFirstPreferenceAndPreserveCustomWeekAndOtherServer()
    {
        var app = Servers(2);
        var other = PlexServerSettingItemModule.Create("Other", "server-2");
        app.Settings.ServerSettings.Data.Add(other);
        var saved = PlexServerSettingItemModule.Create("", "server-1") with { AllowStreamDownloader = true };
        await app.RunAsync(Browser, async page =>
        {
            async Task Save(ILocator button, PlexServerSettingItemModule expectedServer)
            {
                var response = await page.RunAndWaitForResponseAsync(() => button.ClickAsync(), r => r.Url == app.Url("/api/Settings") && r.Request.Method == "PUT");
                response.Status.ShouldBe(200);
                var rows = response.Request.PostDataJSON().ShouldNotBeNull().Deserialize<SettingsPayload>(JsonSerializerOptions.Web)!.ServerSettings.Data;
                var expected = JsonSerializer.SerializeToElement(new[] { other, expectedServer }, DefaultJsonSerializerOptions.ConfigStandard);
                JsonElement.DeepEquals(rows, expected).ShouldBeTrue(rows.GetRawText());
            }
            await page.GotoAsync("/empty");
            await Show(page, 3);
            var enabled = page.GetByTestId("server-download-schedule-enabled");
            var toggle = page.GetByTestId("server-stream-downloader-toggle");
            var edit = page.GetByTestId("server-download-schedule-edit");
            var cell = page.GetByTestId("schedule-cell-0-18");
            await Expect(enabled).ToHaveAttributeAsync("aria-checked", "false");
            await Expect(toggle).ToHaveAttributeAsync("aria-checked", "false");
            await Save(toggle, saved);
            await edit.ClickAsync();
            await Expect(page.GetByTestId("schedule-pause-mode")).ToHaveAttributeAsync("aria-checked", "true");
            await page.GetByTestId("schedule-limit-mode").ClickAsync();
            var field = page.GetByTestId("schedule-limit-input");
            var input = field.Locator("input");
            await input.FillAsync("0");
            await cell.ClickAsync();
            await Expect(field).ToContainClassAsync("highlight-border-box-active");
            var alert = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Enter a speed limit first." });
            await Expect(alert).ToBeVisibleAsync();
            await alert.Locator(".q-notification__actions button").ClickAsync();
            await Expect(alert).ToHaveCountAsync(0);
            await Expect(page.Locator(".q-dialog")).ToHaveCountAsync(2);
            await input.FillAsync("768");
            await input.BlurAsync();
            saved = saved with
            {
                DownloadSchedule = new ServerDownloadSchedule
                {
                    Enabled = false, UseReaparrTime = false,
                    Days = new() { ["Monday"] = new() { ["09:00"] = 768, ["09:30"] = null } },
                },
            };
            await Save(cell, saved);
            await page.ReloadAsync();
            await Show(page, 3);
            await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
            await Expect(enabled).ToHaveAttributeAsync("aria-checked", "false");
            await edit.ClickAsync();
            await Expect(cell).ToBeVisibleAsync();
            (await cell.GetAttributeAsync("aria-label"))!.ShouldContain("768 kB/s");
        });
    }
}
