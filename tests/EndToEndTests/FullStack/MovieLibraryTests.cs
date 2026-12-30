using System.Text.Json;
using DownloadService = Downloader.DownloadService;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using Moq.Contrib.HttpClient;
using Reaparr.IntegrationTests;
using Reaparr.Settings.Contracts;

namespace Reaparr.EndToEndTests;

[Category("FullStack")]
[NotInParallel("IntegrationTests")]
public sealed class MovieLibraryTests
{
    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldPopulateEmptyLibraryWhenRefreshingFromPlex(BrowserSession browser)
    {
        var ct = TestContext.Current!.Execution.CancellationToken;
        using var app = await CreateApp(browser, new Seed(8932), config =>
        {
            config.BaseMockHttpClientOptions = plex =>
            {
                plex.GenerateFromDatabase = true;
                plex.PlexServerAccessCount = 0;
                plex.MoviesPerLibraryCount = 2;
            };
        });
        var library = await app.DbContext.PlexLibraries.SingleAsync(ct);
        (await app.DbContext.PlexMovies.AnyAsync(ct)).ShouldBeFalse();

        await browser.RunAsync(app.BaseAddress, async page =>
        {
            await SignIn(page);
            await page.GotoAsync($"/movies/{library.Id}");
            await page.GetByTestId("media-overview-bar-mobile-menu").ClickAsync();
            await page.GetByTestId("media-overview-bar-mobile-refresh-button").ClickAsync();
            var response = await page.RunAndWaitForResponseAsync(
                () => page.GetByTestId("refresh-mode-full-reset-button").ClickAsync(),
                r => r.Request.Method == "POST" && new Uri(r.Url).AbsolutePath == $"{ApiRoutes.PlexLibraryController}/refresh/{library.Id}"
            );
            response.Status.ShouldBe(200);
            var request = JsonSerializer.Deserialize<RefreshLibraryMediaEndpointRequest>(response.Request.PostData!, DefaultJsonSerializerOptions.ConfigStandard).ShouldNotBeNull();
            request.ForceLibrarySync.ShouldBeTrue();
            request.ForceMediaRefresh.ShouldBeTrue();

            var posters = page.Locator("#poster-table .media-poster-card");
            await Expect(posters).ToHaveCountAsync(2, new() { Timeout = 20000 });
            using var db = await app.Resolve<IReaparrDbContextFactory>().CreateAsync();
            var job = await db.LibrarySyncJobQueues.SingleAsync(ct);
            job.PlexLibraryId.ShouldBe(library.Id);
            job.ForceMediaRefresh.ShouldBeFalse();
            job.Status.ShouldBe(LibrarySyncJobStatus.Completed);
            var synced = await db.PlexLibraries.Include(x => x.Movies).SingleAsync(ct);
            synced.SyncedAt.ShouldNotBeNull();
            synced.MovieCount.ShouldBe(2);
            synced.Movies.Count.ShouldBe(2);
            await page.ReloadAsync();
            foreach (var movie in synced.Movies)
                await Expect(page.Locator("#poster-table")).ToContainTextAsync(movie.Title);
        });
    }

    [Test]
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public async Task ShouldDeliverSelectedMovieFromPlexToDestination(BrowserSession browser)
    {
        var ct = TestContext.Current!.Execution.CancellationToken;
        using var app = await CreateApp(browser, new Seed(231156), config =>
        {
            config.DatabaseOptions += data =>
            {
                data.MovieCount = 1;
                data.DownloadFileSizeInMb = 1;
            };
            config.MockDownloadServiceFactory = _ => options => new DownloadService(options, loggerFactory: null);
        });
        app.Resolve<IDownloadManagerSettings>().DownloadSegments = 1;
        await app.DbContext.PlexMovies.ExecuteUpdateAsync(update => update
            .SetProperty(x => x.HasThumb, false).SetProperty(x => x.HasArt, false), ct);
        var movie = await app.DbContext.PlexMovies.Include(x => x.MediaDataList).SingleAsync(ct);
        var part = movie.MediaDataList.Single();
        var bytes = new byte[part.Size];
        new Random(231156).NextBytes(bytes);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var plex = builder.Build();
        plex.MapMethods(part.Key, ["HEAD", "GET"], async (HttpContext context) =>
        {
            if (string.IsNullOrEmpty(context.Request.Query["X-Plex-Token"]))
                return Results.Unauthorized();
            if (HttpMethods.IsGet(context.Request.Method))
                await release.Task.WaitAsync(context.RequestAborted);
            return Results.Bytes(bytes, "video/mp4", enableRangeProcessing: true);
        });
        await plex.StartAsync(ct);
        var source = new Uri(plex.Urls.Single());
        app.Resolve<Mock<HttpMessageHandler>>()
            .SetupRequest(request => request.RequestUri!.GetLeftPart(UriPartial.Path) == new Uri(source, part.Key).AbsoluteUri)
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        (await app.DbContext.PlexServerConnections.ExecuteUpdateAsync(update => update
            .SetProperty(x => x.Url, source.GetLeftPart(UriPartial.Authority))
            .SetProperty(x => x.Protocol, source.Scheme)
            .SetProperty(x => x.Address, source.Host)
            .SetProperty(x => x.Port, source.Port), ct)).ShouldBe(1);

        await browser.RunAsync(app.BaseAddress, async page =>
        {
            await SignIn(page);
            await page.GotoAsync($"/movies/{movie.PlexLibraryId}/details/{movie.Id}");
            await Expect(page.GetByText(part.GetFileName, new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = $"Selection {part.GetFileName}" }).ClickAsync();
            await page.GetByTestId("media-overview-bar-mobile-menu").ClickAsync();
            await page.GetByTestId("media-overview-bar-mobile-download-button").ClickAsync();
            var submit = page.GetByTestId("download-confirmation-submit").GetByRole(AriaRole.Button, new() { Name = "Download", Exact = true });
            var created = await page.RunAndWaitForResponseAsync(() => submit.ClickAsync(),
                r => r.Request.Method == "POST" && new Uri(r.Url).AbsolutePath == ApiRoutes.DownloadController + "/create");
            created.Status.ShouldBe(200);
            var root = await app.DbContext.DownloadTaskMovie.SingleAsync(ct);
            var status = page.GetByTestId($"column-status-{root.Id}");
            try
            {
                await page.GotoAsync("/downloads");
                await Expect(page.GetByTestId("downloads-scroll")).ToContainTextAsync(movie.Title);
                await Expect(status).ToHaveTextAsync("Downloading", new() { Timeout = 15000 });
            }
            finally
            {
                release.TrySetResult();
            }
            await Expect(status).ToHaveTextAsync("Completed", new() { Timeout = 20000 });
            using var db = await app.Resolve<IReaparrDbContextFactory>().CreateAsync();
            var file = await db.DownloadTaskMovieFile.SingleAsync(ct);
            file.ParentId.ShouldBe(root.Id);
            file.PlexApiPartId.ShouldBe(part.PlexApiPartId);
            file.DownloadStatus.ShouldBe(DownloadStatus.Completed);
            var destination = Path.Combine(app.PathProvider.DefaultMovieDestinationFolder, movie.Title.SanitizeFolderName(), part.GetFileName);
            file.DestinationFilePath.ShouldBe(destination);
            (await File.ReadAllBytesAsync(destination, ct)).AsSpan().SequenceEqual(bytes).ShouldBeTrue();
            File.Exists(file.DownloadFilePath).ShouldBeFalse();
            await page.ReloadAsync();
            await Expect(status).ToHaveTextAsync("Completed");
        });
    }
    private static async Task<BaseContainer> CreateApp(BrowserSession browser, Seed seed, Action<UnitTestDataConfig> configure)
    {
        var app = await BaseContainer.Create(LogFactory.Create<MovieLibraryTests>(), seed, config =>
        {
            config.BrowserClientRoot = browser.ClientRoot;
            config.BrowserListenAddress = browser.ListenAddress;
            config.DatabaseOptions = data =>
            {
                data.PlexAccountCount = 1;
                data.PlexMovieLibraryCount = 1;
                data.PlexServerConnectionPerServerCount = 1;
            };
            config.BaseMockHttpClientOptions = plex => plex.PlexServerAccessCount = 0;
            config.OverrideServices = builder =>
            {
                builder.Register(context =>
                {
                    var handler = context.Resolve<Mock<HttpMessageHandler>>();
                    handler.SetupIdentityRequest(seed);
                    return AuthenticationTests.CreateClients(handler);
                }).As<IHttpClientFactory>().SingleInstance();
                AuthenticationTests.DisableUpdateManager(builder);
            };
            configure(config);
        }, useTestAuthentication: false);
        var settings = app.Resolve<IUserSettings>().GeneralSettings;
        settings.FirstTimeSetup = false;
        settings.HasBeenInvitedToDiscord = true;
        settings.ShareUsageAndErrorReports = false;
        return app;
    }

    private static async Task SignIn(IPage page)
    {
        await page.SetViewportSizeAsync(800, 600);
        await page.GotoAsync("/login");
        await page.GetByTestId("login-username-input").FillAsync(DefaultUserAppCredentials.DefaultUsername);
        await page.GetByTestId("login-password-input").FillAsync(DefaultUserAppCredentials.DefaultPassword);
        await page.GetByTestId("login-submit-button").ClickAsync();
        await Expect(page.GetByTestId("account-selector-btn")).ToBeVisibleAsync();
    }
}
