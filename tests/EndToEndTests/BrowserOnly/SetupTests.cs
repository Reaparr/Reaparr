using System.Text.Json;
using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class SetupTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldCompleteSetupFlowAndPersistFirstRunState()
    {
        var app = DirectoryBrowserTests.Paths();
        app.Settings.GeneralSettings.FirstTimeSetup = true;
        app.Settings.GeneralSettings.HasAgreedToDisclaimer = false;
        var credentials = new { isDefaultCredentials = true, userName = "admin", password = "masked" };
        app.Get("/api/Authentication", _ => BrowserApp.Result(credentials));
        app.Put("/api/Authentication", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<UpdateCredentialsEndpointRequest>())!;
            request.Username.ShouldBe("SetupAdmin22");
            request.Password.ShouldBe("TUnit!Setup123");
            credentials = new { isDefaultCredentials = false, userName = "SetupAdmin22", password = "masked" };
            return null;
        });
        app.Post("/api/PlexAccount/validate/credentials", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<ValidatePlexCredentialsEndpointRequest>())!;
            return new ValidatePlexCredentialsDTO
            {
                Username = request.Username, Password = request.Password, IsValidated = true, Is2Fa = false,
                AuthenticationToken = "fixture-token", ClientId = "fixture-client", IsUnAuthorized = false,
                Email = "", Title = "", PlexId = 0, Uuid = "", ValidatedAt = null,
            };
        });
        app.Post("/api/PlexAccount", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<PlexAccountDTO>())!;
            request.IsValidated.ShouldBeTrue();
            var account = request with { Id = 99, PlexServerAccess = [], PlexLibraryAccess = [] };
            app.Accounts.Add(account);
            return account;
        });
        app.Get("/api/PlexAccount/99", _ => BrowserApp.Result(app.Accounts.Single()));
        await app.RunAsync(Browser, async page =>
        {
            async Task Step(int active, int max)
            {
                await Expect(page.GetByTestId($"setup-panel-{active}")).ToBeVisibleAsync();
                for (var index = 1; index <= 6; index++)
                {
                    var tab = page.GetByTestId($"setup-header-tab-{index}");
                    if (index == active) await Expect(tab).ToContainClassAsync("q-tab--active");
                    if (index <= max) await Expect(tab).Not.ToContainClassAsync("disabled");
                    else await Expect(tab).ToContainClassAsync("disabled");
                }
            }
            await page.GotoAsync("/setup");
            await page.GetByTestId("close-alert-dialog").ClickAsync();
            await Step(1, 1);
            await page.GetByTestId("setup-disclaimer-accept-button").ClickAsync();
            await Step(2, 3);
            await page.GetByTestId("setup-page-next-button").ClickAsync();
            await Step(3, 3);
            var next = page.GetByTestId("setup-page-next-button");
            await Expect(next).ToBeDisabledAsync();
            var username = page.GetByTestId("app-username-input");
            await username.FillAsync("SetupAdmin22");
            var password = page.GetByTestId("app-password-input");
            await password.FillAsync("TUnit!Setup123");
            await page.GetByTestId("app-confirm-password-input").FillAsync("TUnit!Setup123");
            var credentialResponse = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("save-credentials-button").ClickAsync(), response => response.Request.Method == "PUT" && response.Url == app.Url("/api/Authentication"));
            credentialResponse.Status.ShouldBe(200);
            await Expect(next).ToBeEnabledAsync();
            await next.ClickAsync();
            await Step(4, 4);
            await Expect(next).ToBeDisabledAsync();
            await DirectoryBrowserTests.Correct(page, "download-folder", "Downloads");
            await DirectoryBrowserTests.Correct(page, "movie-folder", "Movies");
            await DirectoryBrowserTests.Correct(page, "tv-show-folder", "TvShows");
            await next.ClickAsync();
            await Step(5, 5);
            await Expect(next).ToBeDisabledAsync();
            await page.GetByTestId("account-overview-add-account").ClickAsync();
            await page.GetByTestId("account-form-display-name-input").FillAsync("Setup account");
            await page.GetByTestId("account-form-username-input").FillAsync("plex-user");
            await page.GetByTestId("account-form-password-input").FillAsync("plex-password");
            await page.GetByTestId("account-dialog-validate-button").ClickAsync();
            await page.GetByTestId("account-dialog-save-button").ClickAsync();
            await Expect(page.GetByTestId("account-dialog-form")).ToHaveCountAsync(0);
            await page.GetByTestId("check-server-connection-dialog-hide-btn").ClickAsync();
            await Expect(page.GetByTestId("account-card-id-99")).ToContainTextAsync("Setup account");
            await next.ClickAsync();
            await Step(6, 6);
            await Expect(page.GetByTestId("finish-setup-links")).ToBeVisibleAsync();
            for (var link = 0; link < 4; link++) await Expect(page.GetByTestId($"link-list-item-{link}-link")).ToBeVisibleAsync();
            for (var step = 1; step <= 6; step++)
            {
                await page.GetByTestId($"setup-header-tab-{step}").ClickAsync();
                await Expect(page.GetByTestId($"setup-panel-{step}")).ToBeVisibleAsync();
                if (step == 1) await page.GetByTestId("setup-disclaimer-accept-button").ClickAsync();
            }
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId("setup-page-skip-setup-button").ClickAsync(), r => r.Request.Method == "PUT" && r.Url == app.Url("/api/Settings") && !JsonSerializer.Deserialize<SettingsModelDTO>(r.Request.PostData!, DefaultJsonSerializerOptions.ConfigStandard)!.GeneralSettings.FirstTimeSetup);
            app.Settings.GeneralSettings.FirstTimeSetup.ShouldBeFalse();
            app.Settings.GeneralSettings.HasAgreedToDisclaimer.ShouldBeTrue();
            await Expect(page).ToHaveURLAsync(app.Url("/"));
        });
    }
}
