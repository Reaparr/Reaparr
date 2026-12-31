using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class IntegrationJourneysTests
{
    private const string SONARR_ID = "00000000-0000-0000-0000-000000000001";
    private const string RADARR_ID = "00000000-0000-0000-0000-000000000101";

    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    [Arguments("Sonarr", "00000000-0000-0000-0000-000000000002", "http://localhost:8989", "sonarr", "sonarr-key")]
    [Arguments("Radarr", "00000000-0000-0000-0000-000000000102", "http://localhost:7878", "radarr", "radarr-key")]
    public async Task ShouldTestCreateAndReloadIntegration(string provider, string id, string url, string category, string apiKey)
    {
        var app = new BrowserApp(servers: 0);
        var createRequests = new List<Configuration>();
        var integrations = new List<IntegrationSummary>();
        var detail = Detail(id, provider, url, apiKey, category);
        var testRequests = new List<string>();
        app.Get("/api/Integration", _ => BrowserApp.Result(integrations));
        app.Get($"/api/Integration/{provider}/{id}", _ => BrowserApp.Result(detail));
        app.Get($"/api/Integration/{provider}/TestConnection", context =>
        {
            testRequests.Add(context.Request.QueryString.Value ?? "");
            return BrowserApp.Result(new { result = "Success", errorMessage = (string?)null, httpStatusCode = 200, testedAt = "2026-01-01T00:00:00Z" });
        });
        app.Post($"/api/Integration/{provider}/Configure", async context =>
        {
            var request = await ReadConfiguration(context);
            createRequests.Add(request);
            detail = detail.Apply(request);
            integrations.Add(Summary(provider, detail));
            return detail;
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/integrations");
            await page.GetByTestId("add-integration").ClickAsync();
            await page.GetByTestId("integration-type-" + provider.ToLowerInvariant()).ClickAsync();
            foreach (var field in new[] { "name", "base-url", "arr-key", "category" })
            {
                var input = page.GetByTestId("integration-" + field);
                await input.FocusAsync();
                if (field == "category") await input.ClearAsync();
                await input.BlurAsync();
                await Expect(page.Locator(".q-field").Filter(new() { Has = input })).ToContainTextAsync("Required");
            }
            await Expect(page.GetByTestId("integration-save")).ToBeDisabledAsync();
            await Expect(page.GetByTestId("integration-test")).ToBeDisabledAsync();
            await page.GetByTestId("integration-name").FillAsync(provider);
            await page.GetByTestId("integration-base-url").FillAsync(url);
            await page.GetByTestId("integration-arr-key").FillAsync(apiKey);
            await page.GetByTestId("integration-category").FillAsync(category);
            await ConfirmDownloadFolder(page);
            await page.GetByTestId("integration-test").ClickAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToContainTextAsync("Connection successful");
            testRequests.ShouldHaveSingleItem();
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(testRequests[0]);
            query["url"].ToString().ShouldBe(url);
            query["apiKey"].ToString().ShouldBe(apiKey);
            createRequests.ShouldBeEmpty();
            await page.GetByTestId("integration-save").ClickAsync();
            await Expect(page.GetByTestId("integration-card")).ToContainTextAsync(provider);
            createRequests.ShouldHaveSingleItem();
            createRequests[0].ShouldBe(new Configuration(provider, url, apiKey, category, 1));
            await Expect(page.GetByTestId("integration-card")).ToHaveAttributeAsync("aria-label", provider);
            await Expect(page.GetByTestId("integration-card")).ToContainTextAsync("Not configured");
            await page.ReloadAsync();
            await Expect(page.GetByTestId("integration-card")).ToContainTextAsync(provider);
        });
    }

    private static async Task ConfirmDownloadFolder(IPage page)
    {
        var folder = page.GetByTestId("integration-download-folder");
        var combo = folder.GetByRole(AriaRole.Combobox);
        await combo.FocusAsync();
        await Expect(page.GetByTestId("integration-save")).ToBeEnabledAsync();
        await combo.PressAsync("Enter");
        await Expect(combo).ToHaveAttributeAsync("aria-expanded", "true");
        var option = page.GetByRole(AriaRole.Listbox).GetByRole(AriaRole.Option, new() { Name = "Download /media/Download" });
        await Expect(option).ToBeVisibleAsync();
        await Expect(option).ToHaveAttributeAsync("aria-selected", "true");
        await combo.PressAsync("Enter");
        await Expect(combo).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(folder).ToContainTextAsync("Download");
    }

    [Test]
    public async Task ShouldShowNotificationStartupCheckResults()
    {
        var app = new BrowserApp(servers: 0);
        var testedAt = "2026-01-01T00:00:00Z";
        app.Get("/api/Integration", _ => BrowserApp.Result(new[]
        {
            new { id = "00000000-0000-0000-0000-000000000011", name = "Alerts", type = "Apprise", baseUrl = "https://alerts.example.test", configured = true, enabled = true,
                startupCheck = new { status = "Success", httpStatusCode = 204, testedAt } },
            new { id = "00000000-0000-0000-0000-000000000012", name = "Receiver", type = "Webhook", baseUrl = "https://receiver.example.test", configured = true, enabled = true,
                startupCheck = new { status = "Unknown", httpStatusCode = 405, testedAt } },
        }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/integrations");
            var alerts = page.GetByTestId("integration-card").Filter(new LocatorFilterOptions { HasText = "Alerts" });
            await Expect(alerts).ToContainTextAsync("Reachable at startup");
            var receiver = page.GetByTestId("integration-card").Filter(new LocatorFilterOptions { HasText = "Receiver" });
            await Expect(receiver).ToContainTextAsync("HEAD not supported");
        });
    }

    [Test]
    [Arguments("Sonarr", "00000000-0000-0000-0000-000000000002", "http://localhost:8989", "sonarr", "sonarr-key")]
    [Arguments("Radarr", "00000000-0000-0000-0000-000000000102", "http://localhost:7878", "radarr", "radarr-key")]
    public async Task ShouldCreateAndSetupFromTheSaveAndSetupAction(string provider, string id, string url, string category, string apiKey)
    {
        var app = new BrowserApp(servers: 0);
        var detail = Detail(id, provider, url, apiKey, category);
        var integrations = new List<IntegrationSummary>();
        var calls = new List<string>();
        app.Get($"/api/Integration/{provider}/TestConnection", _ => BrowserApp.Result(new { result = "Success", httpStatusCode = 200, testedAt = "2026-01-01T00:00:00Z" }));
        app.Get("/api/Integration", _ => BrowserApp.Result(integrations));
        app.Post($"/api/Integration/{provider}/Configure", async context =>
        {
            calls.Add("create");
            var request = await ReadConfiguration(context);
            request.ShouldBe(new Configuration(provider, url, apiKey, category, 1));
            detail = detail.Apply(request);
            integrations.Add(Summary(provider, detail));
            return detail;
        });
        app.Post($"/api/Integration/{provider}/{id}/Setup", _ =>
        {
            calls.Add("setup:" + id);
            detail = detail with { ProvisioningState = IntegrationProvisioningState.Configured };
            integrations[0] = Summary(provider, detail);
            return BrowserApp.Result(detail);
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/integrations");
            await page.GetByTestId("add-integration").ClickAsync();
            await page.GetByTestId("integration-type-" + provider.ToLowerInvariant()).ClickAsync();
            foreach (var field in new[] { "name", "base-url", "arr-key", "category" })
            {
                var input = page.GetByTestId("integration-" + field);
                await input.FocusAsync();
                if (field == "category") await input.ClearAsync();
                await input.BlurAsync();
                await Expect(page.Locator(".q-field").Filter(new() { Has = input })).ToContainTextAsync("Required");
            }
            await Expect(page.GetByTestId("integration-save")).ToBeDisabledAsync();
            await Expect(page.GetByTestId("integration-test")).ToBeDisabledAsync();
            await page.GetByTestId("integration-name").FillAsync(provider);
            await page.GetByTestId("integration-base-url").FillAsync(url);
            await page.GetByTestId("integration-arr-key").FillAsync(apiKey);
            await page.GetByTestId("integration-category").FillAsync(category);
            await ConfirmDownloadFolder(page);
            await page.GetByTestId("integration-test").ClickAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToContainTextAsync("Connection successful");
            calls.ShouldBeEmpty();
            await Expect(page.GetByTestId("integration-setup")).ToContainTextAsync("Save & Setup");
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId("integration-setup").ClickAsync(), r => r.Url == app.Url($"/api/Integration/{provider}/{id}/Setup") && r.Status == 200);
            await Expect(page.GetByTestId("integration-setup-dialog")).ToBeVisibleAsync();
            calls.ShouldBe(["create", "setup:" + id]);
            await page.GetByTestId("integration-setup-dialog").GetByTestId("dialog-close-button").ClickAsync();
            await Expect(page.GetByTestId("integration-setup-dialog")).ToBeHiddenAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToBeHiddenAsync();
            await Expect(page.GetByTestId("integration-card")).ToContainTextAsync("Configured");
        });
    }

    [Test]
    [Arguments("Sonarr", SONARR_ID, "http://localhost:8989", "sonarr")]
    [Arguments("Radarr", RADARR_ID, "http://localhost:7878", "radarr")]
    public async Task ShouldSetupExistingIntegrationAndDisplayProgress(string provider, string id, string url, string category)
    {
        var app = new BrowserApp(servers: 0);
        var detail = Detail(id, provider, url, category + "-key", category);
        IntegrationSummary[] integrations = [Summary(provider, detail)];
        var setupRequests = new List<string>();
        var setupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSetup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Integration", _ => BrowserApp.Result(integrations));
        app.Get($"/api/Integration/{provider}/{id}", _ => BrowserApp.Result(detail));
        app.Post($"/api/Integration/{provider}/{id}/Setup", async context =>
        {
            setupRequests.Add(context.Request.Path);
            setupEntered.TrySetResult();
            await finishSetup.Task.WaitAsync(context.RequestAborted);
            detail = detail with { ProvisioningState = IntegrationProvisioningState.Configured };
            integrations[0] = Summary(provider, detail);
            return detail;
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/integrations");
            await page.GetByTestId("integration-card").ClickAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToBeVisibleAsync();
            try
            {
                await page.GetByTestId("integration-setup").ClickAsync();
                await Expect(page.GetByTestId("integration-setup-dialog")).ToBeVisibleAsync();
                await setupEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                setupRequests.ShouldHaveSingleItem();
                var stageNames = new[] { "Connecting", "DownloadClient", "Indexer", "Validation", "Done" };
                var selectors = new[] { "connect", "download-client", "indexer", "validation", "done" };
                foreach (var selector in selectors)
                    await Expect(page.GetByTestId("integration-setup-step-" + selector)).ToHaveAttributeAsync("data-status", "pending");

                for (var index = 0; index < stageNames.Length - 1; index++)
                {
                    var stage = stageNames[index];
                    var stageElement = page.GetByTestId("integration-setup-step-" + selectors[index]);
                    await app.SendAsync("progress", "IntegrationSetupProgress", new IntegrationSetupProgressDTO
                    {
                        IntegrationId = Guid.Parse(id), Stage = Enum.Parse<IntegrationSetupProgressStage>(stage), IsRunning = true, IsSuccess = false,
                    });
                    await Expect(stageElement).ToHaveAttributeAsync("data-status", "running");
                    await app.SendAsync("progress", "IntegrationSetupProgress", new IntegrationSetupProgressDTO
                    {
                        IntegrationId = Guid.Parse(id), Stage = Enum.Parse<IntegrationSetupProgressStage>(stage), IsRunning = false,
                        IsSuccess = false, Error = provider + " " + stage + " failed",
                    });
                    await Expect(stageElement).ToHaveAttributeAsync("data-status", "error");
                    if (index == 0)
                    {
                        await app.SendAsync("progress", "IntegrationSetupProgress", new IntegrationSetupProgressDTO
                        {
                            IntegrationId = Guid.Parse(id), Stage = IntegrationSetupProgressStage.DownloadClient, IsRunning = false,
                            IsSuccess = false, Error = "Ignored after connection failure",
                        });
                        await Expect(page.GetByTestId("integration-setup-step-connect")).ToHaveAttributeAsync("data-status", "error");
                        await Expect(page.GetByTestId("integration-setup-step-download-client")).ToHaveAttributeAsync("data-status", "pending");
                    }
                    for (var previous = 0; previous < index; previous++)
                        await Expect(page.GetByTestId("integration-setup-step-" + selectors[previous])).ToHaveAttributeAsync("data-status", "success");
                    for (var next = index + 1; next < selectors.Length; next++)
                        await Expect(page.GetByTestId("integration-setup-step-" + selectors[next])).ToHaveAttributeAsync("data-status", "pending");
                    await app.SendAsync("progress", "IntegrationSetupProgress", new IntegrationSetupProgressDTO
                    {
                        IntegrationId = Guid.Parse(id), Stage = Enum.Parse<IntegrationSetupProgressStage>(stage), IsRunning = false, IsSuccess = true,
                    });
                    await Expect(stageElement).ToHaveAttributeAsync("data-status", "success");
                }
                await app.SendAsync("progress", "IntegrationSetupProgress", new IntegrationSetupProgressDTO
                {
                    IntegrationId = Guid.Parse(id), Stage = IntegrationSetupProgressStage.Done, IsRunning = false, IsSuccess = true,
                });
                await Expect(page.GetByTestId("integration-setup-step-done")).ToHaveAttributeAsync("data-status", "success");
                var refreshed = await page.RunAndWaitForResponseAsync(() =>
                {
                    finishSetup.SetResult();
                    return Task.CompletedTask;
                }, r => r.Request.Method == "GET" && r.Url == app.Url("/api/Integration"));
                refreshed.Status.ShouldBe(200);
                await Expect(page.GetByTestId("integration-setup-step-done")).ToHaveAttributeAsync("data-status", "success");
                await page.GetByTestId("integration-setup-dialog").GetByTestId("dialog-close-button").ClickAsync();
                await Expect(page.GetByTestId("integration-setup-dialog")).ToBeHiddenAsync();
                await Expect(page.GetByTestId("integration-card")).ToContainTextAsync("Configured");
                setupRequests.ShouldHaveSingleItem();
                await page.RunAndWaitForResponseAsync(() => page.GetByTestId("integration-setup").ClickAsync(), r => r.Url == app.Url($"/api/Integration/{provider}/{id}/Setup") && r.Status == 200);
                await Expect(page.GetByTestId("integration-setup-dialog")).ToBeVisibleAsync();
                setupRequests.Count.ShouldBe(2);
                foreach (var selector in selectors)
                    await Expect(page.GetByTestId("integration-setup-step-" + selector)).ToHaveAttributeAsync("data-status", "pending");
                finishSetup.TrySetResult();
                await page.GetByTestId("integration-setup-dialog").GetByTestId("dialog-close-button").ClickAsync();
                await Expect(page.GetByTestId("integration-setup-dialog")).ToBeHiddenAsync();
            }
            finally
            {
                finishSetup.TrySetResult();
            }
        });
    }

    [Test]
    [Arguments("Sonarr", "00000000-0000-0000-0000-000000000011", "00000000-0000-0000-0000-000000000012")]
    [Arguments("Radarr", "00000000-0000-0000-0000-000000000021", "00000000-0000-0000-0000-000000000022")]
    public async Task ShouldKeepCurrentIntegrationWhenPreviousDetailRequestCompletesLate(string provider, string firstId, string secondId)
    {
        var app = new BrowserApp(servers: 0);
        var first = Detail(firstId, provider + " A", $"https://{provider.ToLowerInvariant()}-a.example.test", "key-a", "category-a");
        var second = Detail(secondId, provider + " B", $"https://{provider.ToLowerInvariant()}-b.example.test", "key-b", "category-b");
        IntegrationSummary[] integrations = [Summary(provider, first), Summary(provider, second)];
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Get("/api/Integration", _ => BrowserApp.Result(integrations));
        app.Get($"/api/Integration/{provider}/{firstId}", async context =>
        {
            firstEntered.TrySetResult();
            await releaseFirst.Task.WaitAsync(context.RequestAborted);
            return first;
        });
        app.Get($"/api/Integration/{provider}/{secondId}", async context =>
        {
            secondEntered.TrySetResult();
            await releaseSecond.Task.WaitAsync(context.RequestAborted);
            return second;
        });

        await app.RunAsync(Browser, async page =>
        {
            try
            {
                await page.GotoAsync("/settings/integrations");
                var cards = page.GetByTestId("integration-card");
                await cards.Nth(0).ClickAsync();
                await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await page.GetByTestId("integration-dialog").GetByTestId("dialog-close-button").ClickAsync();
                await cards.Nth(1).ClickAsync();
                await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                async Task Loading()
                {
                    await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync("");
                    await Expect(page.GetByTestId("integration-base-url")).ToHaveValueAsync("");
                    await Expect(page.GetByTestId("integration-save")).ToBeDisabledAsync();
                }
                await Loading();
                var firstResponse = await page.RunAndWaitForResponseAsync(() =>
                {
                    releaseFirst.SetResult();
                    return Task.CompletedTask;
                }, r => r.Request.Method == "GET" && r.Url == app.Url($"/api/Integration/{provider}/{firstId}"));
                firstResponse.Status.ShouldBe(200);
                await BrowserApp.WaitForRequestSettlementAsync(page, firstResponse.Request);
                await Loading();
                releaseSecond.SetResult();
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider + " B");
                await Expect(page.GetByTestId("integration-base-url")).ToHaveValueAsync(second.Url);
            }
            finally
            {
                releaseFirst.TrySetResult();
                releaseSecond.TrySetResult();
            }
        });
    }

    [Test]
    [Arguments("Sonarr", "00000000-0000-0000-0000-000000000011", "00000000-0000-0000-0000-000000000012")]
    [Arguments("Radarr", "00000000-0000-0000-0000-000000000021", "00000000-0000-0000-0000-000000000022")]
    public async Task ShouldNotOpenSetupForSecondIntegrationFromLateSaveAndSetup(string provider, string firstId, string secondId)
    {
        var app = new BrowserApp(servers: 0);
        var first = Detail(firstId, provider + " A", $"https://{provider.ToLowerInvariant()}-a.example.test", "key-a", "category-a");
        var second = Detail(secondId, provider + " B", $"https://{provider.ToLowerInvariant()}-b.example.test", "key-b", "category-b");
        IntegrationSummary[] integrations = [Summary(provider, first), Summary(provider, second)];
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var committed = false;
        var setupTargets = new List<string>();
        app.Get("/api/Integration", async context =>
        {
            if (committed && refreshEntered.TrySetResult())
            {
                await releaseRefresh.Task.WaitAsync(context.RequestAborted);
            }
            return integrations;
        });
        app.Get($"/api/Integration/{provider}/{firstId}", _ => BrowserApp.Result(first));
        app.Get($"/api/Integration/{provider}/{secondId}", _ => BrowserApp.Result(second));
        app.Get($"/api/Integration/{provider}/TestConnection", _ => BrowserApp.Result(new { result = "Success", errorMessage = (string?)null, httpStatusCode = 200, testedAt = "2026-01-01T00:00:00Z" }));
        app.Put($"/api/Integration/{provider}/{firstId}/Configure", async context =>
        {
            saveEntered.TrySetResult();
            await releaseSave.Task.WaitAsync(context.RequestAborted);
            var request = (await context.Request.ReadFromJsonAsync<Configuration>())!;
            first = first.Apply(request);
            integrations[0] = Summary(provider, first);
            committed = true;
            return first;
        });
        app.Post($"/api/Integration/{provider}/{firstId}/Setup", _ =>
        {
            setupTargets.Add(firstId);
            return BrowserApp.Result(first);
        });
        await app.RunAsync(Browser, async page =>
        {
            try
            {
                await page.GotoAsync("/settings/integrations");
                var cards = page.GetByTestId("integration-card");
                await cards.Nth(0).ClickAsync();
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider + " A");
                await page.GetByTestId("integration-name").FillAsync(provider + " A setup");
                await page.GetByTestId("integration-test").ClickAsync();
                await Expect(page.GetByTestId("integration-dialog")).ToContainTextAsync("Connection successful");
                await Expect(page.GetByTestId("integration-setup")).ToContainTextAsync("Save & Setup");
                await page.GetByTestId("integration-setup").ClickAsync();
                await Expect(page.GetByTestId("integration-setup").Locator(".q-spinner")).ToBeVisibleAsync();
                await saveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await page.GetByTestId("integration-dialog").GetByTestId("dialog-close-button").ClickAsync();
                await cards.Nth(1).ClickAsync();
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(second.Name);
                releaseSave.TrySetResult();
                await refreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(second.Name);
                releaseRefresh.SetResult();
                await Expect(cards.First).ToContainTextAsync(provider + " A setup");
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(second.Name);
                await Expect(page.GetByTestId("integration-setup-dialog")).ToHaveCountAsync(0);
                setupTargets.ShouldBeEmpty();
            }
            finally
            {
                releaseSave.TrySetResult();
                releaseRefresh.TrySetResult();
            }
        });
    }

    [Test]
    [Arguments("Sonarr", "00000000-0000-0000-0000-000000000011", "00000000-0000-0000-0000-000000000012")]
    [Arguments("Radarr", "00000000-0000-0000-0000-000000000021", "00000000-0000-0000-0000-000000000022")]
    public async Task ShouldKeepSecondEditOwnedWhileEarlierSaveAndRefreshComplete(string provider, string firstId, string secondId)
    {
        var app = new BrowserApp(servers: 0);
        var first = Detail(firstId, provider + " A", $"https://{provider.ToLowerInvariant()}-a.example.test", "key-a", "category-a");
        var second = Detail(secondId, provider + " B", $"https://{provider.ToLowerInvariant()}-b.example.test", "key-b", "category-b");
        IntegrationSummary[] integrations = [Summary(provider, first), Summary(provider, second)];
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var committed = false;
        app.Get("/api/Integration", async context =>
        {
            if (committed && refreshEntered.TrySetResult())
            {
                await releaseRefresh.Task.WaitAsync(context.RequestAborted);
            }
            return integrations;
        });
        app.Get($"/api/Integration/{provider}/{firstId}", _ => BrowserApp.Result(first));
        app.Get($"/api/Integration/{provider}/{secondId}", _ => BrowserApp.Result(second));
        app.Put($"/api/Integration/{provider}/{firstId}/Configure", async context =>
        {
            saveEntered.TrySetResult();
            await releaseSave.Task.WaitAsync(context.RequestAborted);
            var request = (await context.Request.ReadFromJsonAsync<Configuration>())!;
            first = first.Apply(request);
            integrations[0] = Summary(provider, first);
            committed = true;
            return first;
        });
        var secondSaving = new TaskCompletionSource<Configuration>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Put($"/api/Integration/{provider}/{secondId}/Configure", async context =>
        {
            var request = (await context.Request.ReadFromJsonAsync<Configuration>())!;
            secondSaving.SetResult(request);
            await finishSecond.Task.WaitAsync(context.RequestAborted);
            second = second.Apply(request);
            integrations[1] = Summary(provider, second);
            return second;
        });

        await app.RunAsync(Browser, async page =>
        {
            try
            {
                await page.GotoAsync("/settings/integrations");
                var cards = page.GetByTestId("integration-card");
                await cards.Nth(0).ClickAsync();
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider + " A");
                await page.GetByTestId("integration-name").FillAsync(provider + " A Saved");
                await page.GetByTestId("integration-save").ClickAsync();
                await saveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await page.GetByTestId("integration-dialog").GetByTestId("dialog-close-button").ClickAsync();
                await cards.Nth(1).ClickAsync();
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider + " B");
                await page.GetByTestId("integration-name").FillAsync(provider + " B Saved");
                await page.GetByTestId("integration-save").ClickAsync();
                var secondRequest = await secondSaving.Task.WaitAsync(TimeSpan.FromSeconds(5));
                secondRequest.ShouldBe(new Configuration(provider + " B Saved", second.Url, second.ApiKey, second.Category, second.DownloadFolderId));
                releaseSave.SetResult();
                await refreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider + " B Saved");
                await Expect(page.GetByTestId("integration-save").Locator(".q-spinner")).ToBeVisibleAsync();
                releaseRefresh.SetResult();
                await Expect(cards.First).ToContainTextAsync(provider + " A Saved");
                await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider + " B Saved");
                await Expect(page.GetByTestId("integration-base-url")).ToHaveValueAsync(second.Url);
                await Expect(page.GetByTestId("integration-save").Locator(".q-spinner")).ToBeVisibleAsync();
                finishSecond.SetResult();
                await Expect(page.GetByTestId("integration-dialog")).ToHaveCountAsync(0);
                await Expect(page.GetByTestId("integration-card").Filter(new LocatorFilterOptions { HasText = provider + " A Saved" })).ToBeVisibleAsync();
                await Expect(page.GetByTestId("integration-card").Filter(new LocatorFilterOptions { HasText = provider + " B Saved" })).ToBeVisibleAsync();
            }
            finally
            {
                finishSecond.TrySetResult();
                releaseSave.TrySetResult();
                releaseRefresh.TrySetResult();
            }
        });
    }

    [Test]
    [Arguments("Sonarr", SONARR_ID, "http://localhost:8989", "sonarr", "sonarr-key")]
    [Arguments("Radarr", RADARR_ID, "http://localhost:7878", "radarr", "radarr-key")]
    public async Task ShouldRejectInvalidUrlThenTestAndSaveEditedIntegration(string provider, string id, string url, string category, string apiKey)
    {
        var app = new BrowserApp(servers: 0);
        var detail = Detail(id, provider, url, apiKey, category);
        IntegrationSummary[] integrations = [Summary(provider, detail)];
        var testRequests = new List<string>();
        var updateRequests = new List<Configuration>();
        app.Get("/api/Integration", _ => BrowserApp.Result(integrations));
        app.Get($"/api/Integration/{provider}/{id}", _ => BrowserApp.Result(detail));
        app.Get($"/api/Integration/{provider}/TestConnection", context =>
        {
            testRequests.Add(context.Request.QueryString.Value ?? "");
            return BrowserApp.Result(new { result = "Success", errorMessage = (string?)null, httpStatusCode = 200, testedAt = "2026-01-01T00:00:00Z" });
        });
        app.Put($"/api/Integration/{provider}/{id}/Configure", async context =>
        {
            var request = await ReadConfiguration(context);
            updateRequests.Add(request);
            detail = detail.Apply(request) with { ProvisioningState = IntegrationProvisioningState.ChangesPending };
            integrations[0] = Summary(provider, detail);
            return detail;
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/integrations");
            await page.GetByTestId("integration-card").ClickAsync();
            await Expect(page.GetByTestId("integration-name")).ToHaveValueAsync(provider);
            await Expect(page.GetByTestId("integration-arr-key")).ToHaveValueAsync(apiKey);
            await Expect(page.GetByTestId("integration-download-folder")).ToContainTextAsync("Download");
            await page.GetByTestId("integration-base-url").FillAsync("ftp://bad.invalid");
            await page.GetByTestId("integration-base-url").BlurAsync();
            await Expect(page.Locator(".q-field:has([data-cy=integration-base-url])")).ToContainTextAsync("URL must be an absolute http/https URL.");
            await Expect(page.GetByTestId("integration-save")).ToBeDisabledAsync();
            await Expect(page.GetByTestId("integration-test")).ToBeDisabledAsync();
            await Expect(page.GetByTestId("integration-setup")).ToBeDisabledAsync();
            testRequests.ShouldBeEmpty();
            updateRequests.ShouldBeEmpty();
            var updatedUrl = "https://updated.example.test/arr";
            await page.GetByTestId("integration-base-url").FillAsync(updatedUrl);
            await page.GetByTestId("integration-test").ClickAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToContainTextAsync("Connection successful");
            testRequests.ShouldHaveSingleItem();
            testRequests[0].ShouldContain("integrationId=" + id);
            await page.GetByTestId("integration-name").FillAsync(provider + " Updated");
            await Expect(page.GetByTestId("integration-setup")).ToContainTextAsync("Save & Setup");
            await page.GetByTestId("integration-save").ClickAsync();
            await Expect(page.GetByTestId("integration-card")).ToContainTextAsync(provider + " Updated");
            updateRequests.ShouldHaveSingleItem();
            updateRequests[0].ShouldBe(new Configuration(provider + " Updated", updatedUrl, apiKey, category, 1));
        });
    }

    [Test]
    [Arguments("Sonarr", SONARR_ID, "http://localhost:8989", "sonarr")]
    [Arguments("Radarr", RADARR_ID, "http://localhost:7878", "radarr")]
    public async Task ShouldRetryFailedConnectionAndDeleteOnlyAfterRetrySucceeds(string provider, string id, string url, string category)
    {
        var app = new BrowserApp(servers: 0);
        var detail = Detail(id, provider, url, category + "-key", category);
        IntegrationSummary[] integrations = [Summary(provider, detail)];
        var testCount = 0;
        var deleteCount = 0;
        var deleteStatuses = new List<int>();
        var deleted = false;
        app.Get("/api/Integration", _ => BrowserApp.Result(deleted ? Array.Empty<IntegrationSummary>() : integrations));
        app.Get($"/api/Integration/{provider}/{id}", _ => BrowserApp.Result(detail));
        app.Get($"/api/Integration/{provider}/TestConnection", _ =>
        {
            testCount++;
            return BrowserApp.Result(testCount == 1
                ? new { result = "ConnectionFailed", errorMessage = (string?)"Connection refused", httpStatusCode = (int?)null, testedAt = "2026-01-01T00:00:00Z" }
                : new { result = "Success", errorMessage = (string?)null, httpStatusCode = (int?)200, testedAt = "2026-01-01T00:00:00Z" });
        });
        app.Delete($"/api/Integration/{provider}/{id}", context =>
        {
            context.Request.Query["force"].ToString().ShouldBe("true");
            deleteCount++;
            if (deleteCount == 1)
            {
                deleteStatuses.Add(503);
                return Task.FromResult<object?>(BrowserApp.Error(503, "cleanup failed"));
            }
            deleted = true;
            deleteStatuses.Add(204);
            return Task.FromResult<object?>(Results.NoContent());
        });

        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/settings/integrations");
            await page.GetByTestId("integration-card").ClickAsync();
            await page.GetByTestId("integration-test").ClickAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToContainTextAsync("Connection failed");
            await page.GetByTestId("integration-test").ClickAsync();
            await Expect(page.GetByTestId("integration-dialog")).ToContainTextAsync("Connection successful");
            testCount.ShouldBe(2);
            await page.GetByTestId("integration-delete").ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToBeVisibleAsync();
            await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToContainTextAsync($"Delete {provider}?");
            await Expect(page.GetByTestId("confirmation-dialog")).ToContainTextAsync($"If {provider} is offline or cleanup fails");
            await Expect(page.GetByTestId("confirmation-dialog").GetByRole(AriaRole.Alert)).ToContainTextAsync($"Could not confirm deletion of “{provider}”. Refresh the integration list before retrying.");
            deleteCount.ShouldBe(1);
            deleteStatuses.ShouldBe([503]);
            if (provider == "Radarr")
            {
                await page.GetByTestId("confirmation-dialog-cancel-button").ClickAsync();
                await Expect(page.GetByTestId("confirmation-dialog")).ToBeHiddenAsync();
                await page.GetByTestId("integration-delete").ClickAsync();
                await Expect(page.GetByTestId("confirmation-dialog")).ToContainTextAsync($"Delete {provider}?");
            }
            await page.GetByTestId("confirmation-dialog-confirmation-button").ClickAsync();
            await Expect(page.GetByTestId("confirmation-dialog")).ToBeHiddenAsync();
            await Expect(page.GetByTestId("integration-card")).ToHaveCountAsync(0);
            deleteCount.ShouldBe(2);
            deleteStatuses.ShouldBe([503, 204]);
        });
    }

    private sealed record Configuration(string Name, string Url, string ApiKey, string Category, int DownloadFolderId);

    private static async Task<Configuration> ReadConfiguration(HttpContext context)
    {
        var payload = await context.Request.ReadFromJsonAsync<JsonElement>();
        var request = payload.Deserialize<Configuration>(JsonSerializerOptions.Web)!;
        JsonElement.DeepEquals(payload, JsonSerializer.SerializeToElement(request, JsonSerializerOptions.Web)).ShouldBeTrue(payload.GetRawText());
        return request;
    }

    private sealed record IntegrationDetail(Guid Id, string Name, string Url, string ApiKey, string Category, int DownloadFolderId)
    {
        public IntegrationProvisioningState ProvisioningState { get; init; } = IntegrationProvisioningState.Unconfigured;

        public IntegrationDetail Apply(Configuration request) => this with
        {
            Name = request.Name, Url = request.Url, ApiKey = request.ApiKey, Category = request.Category,
            DownloadFolderId = request.DownloadFolderId,
        };
    }

    private static IntegrationDetail Detail(string id, string name, string url, string apiKey, string category) =>
        new(Guid.Parse(id), name, url, apiKey, category, 1);

    private static IntegrationSummary Summary(string provider, IntegrationDetail detail) => new()
    {
        Id = detail.Id, Type = Enum.Parse<IntegrationType>(provider), Name = detail.Name, BaseUrl = detail.Url,
        Category = detail.Category, Enabled = true, Configured = detail.ProvisioningState == IntegrationProvisioningState.Configured,
    };
}
