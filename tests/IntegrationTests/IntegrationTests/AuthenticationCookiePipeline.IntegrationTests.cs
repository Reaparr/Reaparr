using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace Reaparr.IntegrationTests;

public class AuthenticationCookiePipelineIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldIssueAuthoritativeCookieWithIdentityAndPersistence_WhenPasswordLoginSucceeds(
        bool rememberMe
    )
    {
        // Arrange
        using var container = await CreateRealAuthenticationContainer(17014);
        using var client = CreateUnauthenticatedClient(container);
        using var formData = new MultipartFormDataContent();
        formData.Add(new StringContent(DefaultUserAppCredentials.DefaultUsername), "Username");
        formData.Add(new StringContent(DefaultUserAppCredentials.DefaultPassword), "Password");
        formData.Add(new StringContent(rememberMe.ToString()), "RememberMe");
        var seededUser = await container
            .Resolve<IUserService>()
            .FindByNameAsync(DefaultUserAppCredentials.DefaultUsername);
        seededUser.ShouldNotBeNull();

        // Act
        var response = await client.PostAsync(ApiRoutes.LoginEndpoint, formData);

        response.IsSuccessStatusCode.ShouldBeTrue();
        GetSetCookieHeaders(response).Count.ShouldBe(1);
        var cookie = GetCookiePair(GetSingleAuthenticationCookie(response));
        var ticket = UnprotectCookie(container, cookie);

        ticket.Principal.Identity.ShouldNotBeNull();
        ticket.Principal.Identity.IsAuthenticated.ShouldBeTrue();
        ticket.Principal.Identity.Name.ShouldBe(DefaultUserAppCredentials.DefaultUsername);
        var nameIdentifierClaim = ticket.Principal.FindFirst(ClaimTypes.NameIdentifier);
        nameIdentifierClaim.ShouldNotBeNull();
        nameIdentifierClaim.Value.ShouldBe(seededUser.Id);
        ticket.Principal.IsInRole(DefaultUserAppCredentials.DefaultAdminRole).ShouldBeTrue();
        ticket.Properties.IsPersistent.ShouldBe(rememberMe);

        using var authenticatedClient = CreateUnauthenticatedClient(container);
        authenticatedClient.DefaultRequestHeaders.Add("Cookie", cookie);
        var protectedResponse = await authenticatedClient.GetAsync(ApiRoutes.SettingsController + "/");
        protectedResponse.IsSuccessStatusCode.ShouldBeTrue();

        using var removedDiagnostic = await authenticatedClient.PostAsync(
            ApiRoutes.DebugController + "/telemetry/diagnostic",
            content: null,
            CancellationToken
        );
        removedDiagnostic.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task ShouldClearAuthoritativeCookie_WhenLogoutSucceeds()
    {
        // Arrange
        using var container = await CreateRealAuthenticationContainer(17015);
        using var loginClient = CreateUnauthenticatedClient(container);
        using var formData = new MultipartFormDataContent();
        formData.Add(new StringContent(DefaultUserAppCredentials.DefaultUsername), "Username");
        formData.Add(new StringContent(DefaultUserAppCredentials.DefaultPassword), "Password");
        formData.Add(new StringContent("false"), "RememberMe");
        using var loginResponse = await loginClient.PostAsync(ApiRoutes.LoginEndpoint, formData, CancellationToken);
        loginResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var login = (await loginResponse.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken)).ShouldNotBeNull();
        (login.IsSuccess, login.Errors.Count).ShouldBe((true, 0));
        var statusUrl = ApiRoutes.AuthenticatedController + "/status";
        using var before = await loginClient.GetAsync(statusUrl, CancellationToken);
        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        var authenticated = (
            await before.Content.ReadFromJsonAsync<ResultDTO<UserClaimsDTO>>(CancellationToken)
        ).ShouldNotBeNull();
        (authenticated.IsSuccess, authenticated.Errors.Count).ShouldBe((true, 0));
        var user = authenticated.Value.ShouldNotBeNull();
        (user.IsLoggedIn, user.UserName).ShouldBe((true, DefaultUserAppCredentials.DefaultUsername));
        user.Claims.ShouldContain(ClaimTypes.Name);

        // Act
        using var logoutResponse = await loginClient.PostAsync(
            ApiRoutes.LogOutEndpoint,
            content: null,
            CancellationToken
        );

        // Assert
        logoutResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var logout = (
            await logoutResponse.Content.ReadFromJsonAsync<ResultDTO<string>>(CancellationToken)
        ).ShouldNotBeNull();
        (logout.IsSuccess, logout.Errors.Count, logout.Value).ShouldBe((true, 0, "Logout successful"));
        var deletedCookie = GetSingleAuthenticationCookie(logoutResponse);
        var deletedHeader = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(deletedCookie);
        deletedHeader.Value.ToString().ShouldBeEmpty();
        deletedHeader.Expires.ShouldNotBeNull();
        deletedHeader.Expires.Value.ShouldBeLessThan(DateTimeOffset.UtcNow);

        using var statusResponse = await loginClient.GetAsync(statusUrl, CancellationToken);
        statusResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var anonymous = (
            await statusResponse.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken)
        ).ShouldNotBeNull();
        (anonymous.IsSuccess, anonymous.Errors.Count).ShouldBe((false, 1));
    }

    [Test]
    public async Task ShouldRejectCookie_WhenUserIsDeletedAndRecreated()
    {
        // Arrange
        using var container = await CreateRealAuthenticationContainer(17019);
        using var loginClient = CreateUnauthenticatedClient(container);
        using var formData = new MultipartFormDataContent
        {
            { new StringContent(DefaultUserAppCredentials.DefaultUsername), "Username" },
            { new StringContent(DefaultUserAppCredentials.DefaultPassword), "Password" },
            { new StringContent("false"), "RememberMe" },
        };
        var loginResponse = await loginClient.PostAsync(ApiRoutes.LoginEndpoint, formData);
        loginResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var oldCookie = GetCookiePair(GetSingleAuthenticationCookie(loginResponse));

        var userService = container.Resolve<IUserService>();
        var existingUser = await userService.FindByNameAsync(DefaultUserAppCredentials.DefaultUsername);
        existingUser.ShouldNotBeNull();
        var existingUserId = existingUser.Id;

        // Act
        var deleteResult = await userService.DeleteAsync(existingUser);
        var recreatedUser = new AppUser { UserName = DefaultUserAppCredentials.DefaultUsername };
        var createResult = await userService.CreateAsync(recreatedUser, DefaultUserAppCredentials.DefaultPassword);

        // Assert
        deleteResult.Succeeded.ShouldBeTrue();
        createResult.Succeeded.ShouldBeTrue();
        recreatedUser.Id.ShouldNotBe(existingUserId);

        using var staleClient = CreateUnauthenticatedClient(container);
        staleClient.DefaultRequestHeaders.Add("Cookie", oldCookie);
        var staleResponse = await staleClient.GetAsync(ApiRoutes.SettingsController + "/");
        staleResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var staleDeletedHeader = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(
            GetSingleAuthenticationCookie(staleResponse)
        );
        staleDeletedHeader.Value.ToString().ShouldBeEmpty();
        staleDeletedHeader.Expires.ShouldNotBeNull();
        staleDeletedHeader.Expires.Value.ShouldBeLessThan(DateTimeOffset.UtcNow);

        using var freshLoginClient = CreateUnauthenticatedClient(container);
        using var freshFormData = new MultipartFormDataContent
        {
            { new StringContent(DefaultUserAppCredentials.DefaultUsername), "Username" },
            { new StringContent(DefaultUserAppCredentials.DefaultPassword), "Password" },
            { new StringContent("false"), "RememberMe" },
        };
        var freshLoginResponse = await freshLoginClient.PostAsync(ApiRoutes.LoginEndpoint, freshFormData);
        freshLoginResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var freshCookie = GetCookiePair(GetSingleAuthenticationCookie(freshLoginResponse));

        using var freshClient = CreateUnauthenticatedClient(container);
        freshClient.DefaultRequestHeaders.Add("Cookie", freshCookie);
        var freshResponse = await freshClient.GetAsync(ApiRoutes.SettingsController + "/");
        freshResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<BaseContainer> CreateRealAuthenticationContainer(int seed) =>
        await BaseContainer.Create(
            LogFactory.Create<AuthenticationCookiePipelineIntegrationTests>(),
            new Seed(seed),
            useTestAuthentication: false
        );

    private static HttpClient CreateUnauthenticatedClient(BaseContainer container)
    {
        var client = container.GetApiClient();
        client.DefaultRequestHeaders.Remove("Authorization");
        return client;
    }

    private static List<string> GetSetCookieHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? [.. values] : [];

    private static string GetSingleAuthenticationCookie(HttpResponseMessage response)
    {
        var cookies = GetSetCookieHeaders(response)
            .Where(x => x.StartsWith($"{DefaultUserAppCredentials.DefaultCookieName}=", StringComparison.Ordinal))
            .ToList();

        cookies.Count.ShouldBe(1);
        return cookies[0];
    }

    private static string GetCookiePair(string setCookie) => setCookie[..setCookie.IndexOf(';')];

    private static AuthenticationTicket UnprotectCookie(BaseContainer container, string cookie)
    {
        var cookieValue = cookie[(cookie.IndexOf('=') + 1)..];
        var options = container
            .Resolve<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);

        return options.TicketDataFormat.Unprotect(cookieValue).ShouldNotBeNull();
    }
}
