using System.Collections.Concurrent;
using Microsoft.Playwright;
using TUnit.Core.Interfaces;

namespace Reaparr.EndToEndTests;

public sealed class BrowserSession : IAsyncInitializer, IAsyncDisposable
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public IPAddress ListenAddress { get; private set; } = IPAddress.Loopback;

    public string ClientRoot { get; } = Path.GetFullPath(
        "../../../../../src/AppHost/ClientApp/.output/public",
        AppContext.BaseDirectory
    );

    public async Task InitializeAsync()
    {
        if (!File.Exists(Path.Combine(ClientRoot, "index.html")))
            throw new FileNotFoundException("Run PLATFORM=docker NUXT_PUBLIC_RP_KEY=phc_playwright bun run generate in src/AppHost/ClientApp first.");

        _playwright = await Playwright.CreateAsync();
        _playwright.Selectors.SetTestIdAttribute("data-cy");
        var endpoint = System.Environment.GetEnvironmentVariable("PLAYWRIGHT_CDP_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            _browser = await _playwright.Chromium.LaunchAsync(new() { Args = ["--disable-webgl"] });
            return;
        }

        var address = System.Environment.GetEnvironmentVariable("REAPARR_E2E_LISTEN_ADDRESS");
        if (!IPAddress.TryParse(address, out var ip) || ip.GetAddressBytes() is not (
            [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]))
            throw new InvalidOperationException("Set REAPARR_E2E_LISTEN_ADDRESS to a private IPv4 address for remote Chromium.");

        ListenAddress = ip;
        _browser = await _playwright.Chromium.ConnectOverCDPAsync(endpoint);
    }

    public async Task RunAsync(Uri address, Func<IPage, Task> journey)
    {
        await using var context = await _browser!.NewContextAsync(new()
        {
            BaseURL = address.AbsoluteUri,
            ViewportSize = new() { Width = 1920, Height = 1080 },
            Locale = "en-US",
            TimezoneId = "UTC",
        });
        await context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true });
        var page = await context.NewPageAsync();
        var errors = new ConcurrentQueue<string>();
        page.PageError += (_, error) => errors.Enqueue(error);
        try
        {
            await journey(page);
            errors.ShouldBeEmpty();
        }
        catch
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "TestResults", Guid.NewGuid().ToString("N"));
            async Task CaptureAsync(string filename, Func<string, Task> capture)
            {
                var path = Path.Combine(directory, filename);
                try
                {
                    Directory.CreateDirectory(directory);
                    await capture(path);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Failed to capture Playwright artifact {path}: {ex}");
                }
            }

            Console.Error.WriteLine($"Playwright failure artifacts: {directory}");
            await CaptureAsync("trace.zip", path => context.Tracing.StopAsync(new() { Path = path }));
            if (!page.IsClosed)
                await CaptureAsync("failure.png", path => page.ScreenshotAsync(new() { Path = path }));
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
            await _browser.DisposeAsync();
        _playwright?.Dispose();
    }
}
