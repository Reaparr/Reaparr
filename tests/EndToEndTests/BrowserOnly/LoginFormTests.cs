using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class LoginFormTests
{
    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldBlockDuplicateSubmissionAndShowTheCorrectLoginError(BrowserSession browser)
    {
        // Arrange
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = browser.ClientRoot });
        builder.WebHost.ConfigureKestrel(options => options.Listen(browser.ListenAddress, 0));
        await using var app = builder.Build();
        app.UseStaticFiles();
        app.MapFallbackToFile("index.html");
        await app.StartAsync(TestContext.Current!.Execution.CancellationToken);
        var address = new Uri(app.Urls.Single());
        var unexpected = new ConcurrentQueue<string>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;

        await browser.RunAsync(address, async page =>
        {
            await page.RouteAsync("**/api/**", async route =>
            {
                var request = route.Request;
                var url = new Uri(request.Url);
                var status = 0;
                if (url.GetLeftPart(UriPartial.Authority) == address.GetLeftPart(UriPartial.Authority) && request.Method == "GET")
                {
                    if (url.AbsolutePath == ApiRoutes.AuthenticatedController + "/status")
                        status = 401;
                    else if (url.AbsolutePath == ApiRoutes.TelemetryController + "/bootstrap")
                        status = 200;
                }
                else if (url == new Uri(address, ApiRoutes.LoginEndpoint) && request.Method == "POST")
                {
                    status = Interlocked.Increment(ref attempts) == 1 ? 401 : 403;
                    await release.Task;
                }

                if (status == 0)
                {
                    unexpected.Enqueue($"{request.Method} {url.AbsolutePath}");
                    await route.AbortAsync();
                    return;
                }

                await route.FulfillAsync(new()
                {
                    Status = status,
                    Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["x-reaparr-version"] = "1.0.0",
                        ["x-reaparr-platform"] = "docker",
                    },
                    Json = new
                    {
                        isSuccess = status == 200,
                        statusCode = status,
                        value = (object?)null,
                        errors = status == 200 ? Array.Empty<object>() : [new
                        {
                            message = status == 401 ? "Unauthorized" : "Locked out",
                            reasons = Array.Empty<object>(),
                            metadata = new { },
                        }],
                        successes = Array.Empty<string>(),
                    },
                });
            });

            // Act
            await page.GotoAsync("/");
            var submit = page.GetByTestId("login-submit-button");
            var username = page.GetByTestId("login-username-input");
            var password = page.GetByTestId("login-password-input");
            await Expect(page).ToHaveURLAsync(new Uri(address, "/login").AbsoluteUri);
            await username.FillAsync("admin");
            await password.FillAsync("invalid");
            try
            {
                await page.RunAndWaitForRequestAsync(() => submit.ClickAsync(), new Uri(address, ApiRoutes.LoginEndpoint).AbsoluteUri);
                await Expect(submit).ToBeDisabledAsync();
                await Expect(username).ToBeDisabledAsync();
                await Expect(password).ToBeDisabledAsync();
                await submit.ClickAsync(new() { Force = true });
            }
            finally
            {
                release.TrySetResult();
            }

            // Assert
            await Expect(page.GetByTestId("login-invalid-credentials-alert")).ToBeVisibleAsync();
            await Expect(submit).ToBeEnabledAsync();
            attempts.ShouldBe(1);
            await submit.ClickAsync();
            await Expect(page.GetByTestId("login-locked-out-alert")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("login-invalid-credentials-alert")).ToHaveCountAsync(0);
            await Expect(page).ToHaveURLAsync(new Uri(address, "/login").AbsoluteUri);
            attempts.ShouldBe(2);
            unexpected.ShouldBeEmpty();
        });
    }
}
