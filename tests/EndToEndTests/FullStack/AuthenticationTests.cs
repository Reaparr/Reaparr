using Moq.Contrib.HttpClient;
using Reaparr.IntegrationTests;
using Reaparr.Settings.Contracts;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Reaparr.EndToEndTests;

[Category("FullStack")]
public sealed class AuthenticationTests
{
    [Test]
    [NotInParallel("IntegrationTests")]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldRetainLoginAcrossReloadAndRevokeAccessOnLogout(BrowserSession browser)
    {
        // Arrange
        using var app = await BaseContainer.Create(
            LogFactory.Create<AuthenticationTests>(),
            new Seed(17020),
            config =>
            {
                config.BrowserClientRoot = browser.ClientRoot;
                config.BrowserListenAddress = browser.ListenAddress;
                config.OverrideServices = DisableExternalUpdates;
            },
            useTestAuthentication: false
        );
        var settings = app.Resolve<IUserSettings>().GeneralSettings;
        settings.FirstTimeSetup = false;
        settings.HasBeenInvitedToDiscord = true;
        settings.ShareUsageAndErrorReports = false;

        await browser.RunAsync(app.BaseAddress, async page =>
        {
            var submit = page.GetByTestId("login-submit-button");
            var account = page.GetByTestId("account-selector-btn");
            var login = new Uri(app.BaseAddress, "/login").AbsoluteUri;
            var protectedUrl = new Uri(app.BaseAddress, ApiRoutes.SettingsController + "/").AbsoluteUri;
            await page.GotoAsync("/");
            await Expect(page).ToHaveURLAsync(login);
            await Expect(submit).ToBeEnabledAsync();

            // Act
            await page.GetByTestId("login-username-input").FillAsync(DefaultUserAppCredentials.DefaultUsername);
            await page.GetByTestId("login-password-input").FillAsync(DefaultUserAppCredentials.DefaultPassword);
            await page.GetByTestId("login-remember-me-input").ClickAsync();
            var signedIn = await page.RunAndWaitForResponseAsync(
                () => submit.ClickAsync(),
                new Uri(app.BaseAddress, ApiRoutes.LoginEndpoint).AbsoluteUri
            );

            // Assert
            signedIn.Status.ShouldBe(200);
            await Expect(account).ToBeVisibleAsync();
            var cookie = (await page.Context.CookiesAsync()).Single(c => c.Name == DefaultUserAppCredentials.DefaultCookieName);
            cookie.HttpOnly.ShouldBeTrue();
            cookie.Expires.ShouldBeGreaterThan(0);
            await page.ReloadAsync();
            await Expect(account).ToBeVisibleAsync();
            await Expect(page).ToHaveURLAsync(app.BaseAddress.AbsoluteUri);
            (await page.Context.APIRequest.GetAsync(protectedUrl)).Status.ShouldBe(200);

            await account.ClickAsync();
            var signedOut = await page.RunAndWaitForResponseAsync(
                () => page.GetByText("Logout", new() { Exact = true }).ClickAsync(),
                new Uri(app.BaseAddress, ApiRoutes.LogOutEndpoint).AbsoluteUri
            );
            signedOut.Status.ShouldBe(200);
            await Expect(page).ToHaveURLAsync(login);
            (await page.Context.CookiesAsync()).ShouldNotContain(c => c.Name == DefaultUserAppCredentials.DefaultCookieName);
            (await page.Context.APIRequest.GetAsync(protectedUrl)).Status.ShouldBe(401);
            await page.ReloadAsync();
            await Expect(submit).ToBeEnabledAsync();
            await Expect(page).ToHaveURLAsync(login);
        });
    }

    private static void DisableExternalUpdates(ContainerBuilder builder)
    {
        builder.RegisterInstance(CreateClients(new Mock<HttpMessageHandler>(MockBehavior.Strict))).As<IHttpClientFactory>();
        DisableUpdateManager(builder);
    }

    internal static IHttpClientFactory CreateClients(Mock<HttpMessageHandler> handler)
    {
        handler.SetupRequest(HttpMethod.Get, "https://api.github.com/repos/Reaparr/Reaparr/releases?per_page=100&page=1")
            .ReturnsResponse(HttpStatusCode.OK, "[]", "application/json");
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        clients.Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns((string name) => new HttpClient(handler.Object, disposeHandler: false)
            {
                BaseAddress = name == "GitHub" ? new Uri("https://api.github.com/") : null,
            });
        return clients.Object;
    }

    internal static void DisableUpdateManager(ContainerBuilder builder)
    {
        var manager = new Mock<UpdateManager>(new Mock<IUpdateSource>().Object, null!, new Mock<IVelopackLocator>(MockBehavior.Loose).Object);
        manager.Setup(x => x.CheckForUpdatesAsync()).ReturnsAsync((UpdateInfo?)null);
        builder.RegisterInstance(manager.Object).As<UpdateManager>();
    }
}
