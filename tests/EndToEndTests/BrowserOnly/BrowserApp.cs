using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Reaparr.AppHost;
using Reaparr.Settings;
using Reaparr.Settings.Contracts;

namespace Reaparr.EndToEndTests;

internal sealed class BrowserApp
{
    private readonly Dictionary<(string Method, string Path), Func<HttpContext, Task<object?>>> _routes = [];
    private readonly ConcurrentQueue<string> _errors = new();
    private readonly ConcurrentDictionary<string, HubCallerContext> _connections = new();
    private WebApplication _host = null!;

    public List<BrowserServer> Servers { get; } = [];
    public List<PlexLibraryDTO> Libraries { get; } = [];
    public List<PlexAccountDTO> Accounts { get; } = [];
    public List<PlexServerConnectionDTO> Connections { get; } = [];
    public List<FolderPathDTO> Folders { get; } = [];
    public List<BrowserMedia> Media { get; } = [];
    public SettingsModelDTO Settings { get; set; }
    public string Platform { get; init; } = "docker";
    public string Version { get; init; } = "1.0.0";

    public BrowserApp(int servers = 1, string mediaType = "Movie")
    {
        var settings = new UserSettings();
        settings.GeneralSettings.FirstTimeSetup = false;
        settings.GeneralSettings.HasBeenInvitedToDiscord = true;
        settings.GeneralSettings.ShareUsageAndErrorReports = false;
        Settings = settings.ToDTO();
        foreach (var (type, folder, name) in new[]
        {
            (PlexMediaType.None, FolderType.DownloadFolder, "Download"),
            (PlexMediaType.Movie, FolderType.MovieFolder, "Movie"),
            (PlexMediaType.TvShow, FolderType.TvShowFolder, "TvShow"),
            (PlexMediaType.MusicArtist, FolderType.MusicFolder, "Music"),
            (PlexMediaType.PhotoAlbum, FolderType.PhotosFolder, "Photos"),
            (PlexMediaType.OtherVideos, FolderType.OtherVideosFolder, "OtherVideos"),
        })
            Folders.Add(new FolderPathDTO
            {
                Id = Folders.Count + 1, FolderType = folder, MediaType = type, DisplayName = name,
                Directory = "/media/" + name, IsDefault = true, IsValid = true, AvailableFreeSpace = 10000000000L,
            });
        Accounts.Add(Account() with { PlexServerAccess = [.. Enumerable.Range(1, servers)] });
        for (var id = 1; id <= servers; id++)
        {
            Servers.Add(new BrowserServer(id));
            Connections.Add(Connection(id, id));
            AddLibrary(id, mediaType);
        }

        Get("/api/Authentication/status", _ => Result(new { isLoggedIn = true, userName = "test", claims = Array.Empty<string>() }));
        Get("/api/Authentication", _ => Result(new { userName = "test", password = "masked-password", isDefaultCredentials = false }));
        Get("/api/Integration/NotificationEvents", _ => Result(Array.Empty<object>()));
        Get("/api/Telemetry/bootstrap", _ => Result(null));
        Get("/api/Settings", _ => Result(Settings));
        Put("/api/Settings", async ctx => Settings = (await ctx.Request.ReadFromJsonAsync<SettingsModelDTO>())!);
        Get("/api/PlexServer", _ => Result(Servers));
        Get("/api/PlexServer/{id:int}", ctx => Result(Servers.Single(x => x.Id == RouteId(ctx))));
        Get("/api/PlexServerConnection", _ => Result(Connections));
        Get("/api/PlexAccount", _ => Result(Accounts));
        Get("/api/PlexLibrary", _ => Result(Libraries));
        Get("/api/PlexLibrary/{id:int}", ctx => Result(Libraries.Single(x => x.Id == RouteId(ctx))));
        Get("/api/PlexLibrary/{id:int}/metadata", _ => Result(new
        {
            mediaCount = Media.Count, countries = Array.Empty<object>(), genres = Array.Empty<object>(), roles = Array.Empty<object>(), qualities = Array.Empty<object>(),
            roleCount = 0, countryCount = 0, genreCount = 0, qualityCount = 0,
            supportedSorts = mediaType == "MusicArtist" ? new[] { "title", "addedAt", "updatedAt", "mediaSize", "comparisonState" }
                : ["title", "year", "addedAt", "updatedAt", "duration", "mediaSize", "videoQuality", "comparisonState"],
        }));
        Get("/api/PlexLibrary/{id:int}/metadata-filter", _ => Result(Filters()));
        Get("/api/PlexMedia", ctx =>
        {
            var query = ctx.Request.Query;
            var search = query["q"].ToString();
            var items = Media.Where(x => (!query.ContainsKey("plexLibraryId") || x.PlexLibraryId.ToString() == query["plexLibraryId"])
                && x.Title.Contains(search, StringComparison.OrdinalIgnoreCase));
            return Result(Stats(items, int.TryParse(query["page"], out var page) ? page : 1, search));
        });
        Get("/api/PlexMedia/detail/{id:int}", ctx => Result(Media.Single(x => x.Id == RouteId(ctx))));
        Get("/api/PlexMedia/enrichment/{id:int}", ctx =>
        {
            var item = Media.Single(x => x.Id == RouteId(ctx));
            ctx.Request.Query["type"].ToString().ShouldBe(item.Type);
            return Result(new PlexMediaEnrichmentDTO
            {
                Directors = null, Writers = null, Cast = null, CastPortraits = null, Creators = null, Members = null,
                OriginalTitle = null, EditionTitle = null, ImdbRating = null, TmdbRating = null, Status = null,
                Network = null, EndYear = null, EpisodeRuntimeMinutes = null, Links = [],
            });
        });
        Get("/api/PlexMedia/file-info/{id:int}", ctx =>
        {
            var item = Media.Single(x => x.Id == RouteId(ctx));
            ctx.Request.Query["type"].ToString().ShouldBe(item.Type);
            return Result(Array.Empty<PlexMediaFileInfoDTO>());
        });
        Post("/api/PlexMedia/file-info/batch", async ctx =>
        {
            var request = (await ctx.Request.ReadFromJsonAsync<GetMediaFileInfoBatchEndpointRequest>()).ShouldNotBeNull();
            var root = Media.Single(x => x.Id == request.RootId);
            request.RootType.ToString().ShouldBe(root.Type);
            var playableIds = root.Children.SelectMany(group => group.Children).Where(item => item.MediaData.Count > 0).Select(item => item.Id).ToHashSet();
            request.MediaIds.ShouldNotBeEmpty();
            return request.MediaIds.Select(id =>
            {
                playableIds.Remove(id).ShouldBeTrue();
                return new PlexMediaFileInfoBatchItemDTO { MediaId = id, Files = [] };
            }).ToArray();
        });
        Get("/api/Download", _ => Result(new { downloads = Array.Empty<object>(), patchSequenceByServer = new { } }));
        Get("/api/FolderPath", _ => Result(Folders));
        Get("/api/Update/Check", _ => Result(new { isUpdateAvailable = false, newestVersion = "1.0.0", currentVersion = "1.0.0", releaseNotes = Array.Empty<string>() }));
        foreach (var route in new[] { "BackgroundJobs", "Debug/logs", "Integration", "Notification", "PlexServer/deletions", "PlexLibrary/sync-status" })
            Get("/api/" + route, _ => Result(Array.Empty<object>()));
    }

    private static int RouteId(HttpContext ctx) => int.Parse(ctx.Request.RouteValues["id"]!.ToString()!);

    public static PlexAccountDTO Account(int id = 1) => new()
    {
        Id = id, DisplayName = "Test account", Username = "test", Password = "", IsEnabled = true, IsMain = true,
        IsValidated = true, ValidatedAt = null, Uuid = "", PlexId = 0, Email = "", Title = "", HasPassword = false,
        CustomAuthenticationToken = "", AuthenticationToken = "", ClientId = "", VerificationCode = "", Is2Fa = false,
        PlexServerAccess = [], PlexLibraryAccess = [], SubscriptionStatus = PlexSubscriptionStatus.Unknown,
    };

    public static PlexServerConnectionDTO Connection(int serverId, int id) => new()
    {
        Id = id, PlexServerId = serverId, Url = "http://plex.invalid", Address = "plex.invalid", Port = 80, Protocol = "http",
        ChosenConnection = true, IsCustom = false, IsPlexTvConnection = false, Local = false, Relay = false,
        IPv4 = true, IPv6 = false, Type = PlexConnectionTypes.Public,
        LatestConnectionStatus = new PlexServerStatusDTO
        {
            Id = id, PlexServerId = serverId, PlexServerConnectionId = id, IsSuccessful = true,
            StatusCode = 200, StatusMessage = "Connected", LastChecked = DateTime.UtcNow,
        },
    };

    public PlexLibraryDTO AddLibrary(int serverId, string type = "Movie")
    {
        var id = Libraries.Count + 1;
        var mediaType = Enum.Parse<PlexMediaType>(type);
        var library = new PlexLibraryDTO
        {
            Id = id, Key = id.ToString(), Title = $"Library {id}", Type = mediaType, PlexServerId = serverId, IsEnabled = true,
            SyncedAt = DateTime.UtcNow, Count = 1, MediaSize = 1024, SeasonCount = 0, EpisodeCount = 0,
            DefaultDestinationId = Folders.Single(x => x.MediaType == mediaType).Id, DefaultDestination = null,
            CreatedAt = null, UpdatedAt = null, ScannedAt = null, Uuid = "", Outdated = false,
            MusicArtistCount = 0, MusicAlbumCount = 0, MusicTrackCount = 0, PhotoAlbumCount = 0, PhotoImageCount = 0,
            PhotoClipCount = 0, OtherVideoCount = 0,
        };
        Libraries.Add(library);
        foreach (var account in Accounts) account.PlexLibraryAccess.Add(id);
        return library;
    }

    public static PlexMediaFilterMetadataDTO Filters(params List<string> subtitleLanguages) => new()
    {
        Countries = [], Genres = [], Roles = [], Qualities = [], LanguageEquivalents = [],
        AudioLanguages = [], SubtitleLanguages = subtitleLanguages, LyricsLanguages = [],
    };

    public static BrowserMedia Item(int id, string type, string title, int libraryId = 1) => new()
    {
        Id = id, Type = type, Title = title, PlexApiRatingKey = id, PlexApiMetaDataKey = id,
        PlexLibraryId = libraryId, PlexServerId = libraryId,
    };

    public static BrowserMediaStats Stats(IEnumerable<BrowserMedia> items, int page = 1, string query = "")
    {
        var rows = items as IList<BrowserMedia> ?? items.ToList();
        var movies = rows.Count(x => x.Type == nameof(PlexMediaType.Movie));
        var shows = rows.Count(x => x.Type == nameof(PlexMediaType.TvShow));
        return new BrowserMediaStats
        {
            MediaList = [.. rows.Skip((page - 1) * 100).Take(100)], MediaCount = rows.Count, TotalCount = rows.Count,
            Page = page, PageSize = 100, QueryHash = $"browse-{query}", MediaSize = rows.Count * 1024, TotalMediaSize = rows.Count * 1024,
            MovieCount = movies, TotalMovieCount = movies, TvShowCount = shows, TotalTvShowCount = shows,
            NavigationIndexes = [.. rows.Select((x, index) => new BrowserNavigationIndex(x.Title[..1].ToLowerInvariant(), index)).DistinctBy(x => x.Label)],
        };
    }

    public static Task<object?> Result(object? value) => Task.FromResult(value);
    public static IResult Error(int status, string message) => Results.Json(new { isSuccess = false, statusCode = status,
        errors = new[] { new { message, reasons = Array.Empty<object>(), metadata = new { } } }, successes = Array.Empty<object>() }, statusCode: status);
    public void Get(string path, Func<HttpContext, Task<object?>> action) => _routes[("GET", path)] = action;
    public void Post(string path, Func<HttpContext, Task<object?>> action) => _routes[("POST", path)] = action;
    public void Delete(string path, Func<HttpContext, Task<object?>> action) => _routes[("DELETE", path)] = action;
    public void Put(string path, Func<HttpContext, Task<object?>> action) => _routes[("PUT", path)] = action;
    public void Patch(string path, Func<HttpContext, Task<object?>> action) => _routes[("PATCH", path)] = action;
    public string Url(string path) => new Uri(new Uri(_host.Urls.Single()), path).AbsoluteUri;

    public static async Task WaitForRequestSettlementAsync(IPage page, IRequest request)
    {
        var timeout = TimeSpan.FromSeconds(10);
        if (await request.ResponseAsync().WaitAsync(timeout) is { } response)
        {
            response.Status.ShouldBe(200);
            await response.FinishedAsync().WaitAsync(timeout);
        }
        else
        {
            request.Failure.ShouldBe("net::ERR_ABORTED");
        }
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(resolve))");
    }

    public async Task RunAsync(BrowserSession browser, Func<IPage, Task> journey)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = browser.ClientRoot });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(browser.ListenAddress, 0));
        builder.Services.AddSingleton(this);
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.ApplyStandardConfiguration());
        builder.Services.AddReaparrSignalR();
        await using var host = builder.Build();
        _host = host;
        host.UseStaticFiles();
        foreach (var hub in new[] { "progress", "notifications", "download", "logs" }) host.MapHub<BrowserHub>("/" + hub);
        foreach (var ((method, path), handle) in _routes)
        {
            host.MapMethods(path, [method], async (HttpContext ctx) =>
            {
                ctx.Response.Headers["x-reaparr-version"] = Version;
                ctx.Response.Headers["x-reaparr-platform"] = Platform;
                try
                {
                    var value = await handle(ctx);
                    return value as IResult ?? Results.Json(new { isSuccess = true, statusCode = 200, value, errors = Array.Empty<object>(), successes = Array.Empty<object>() });
                }
                catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { return Results.Empty; }
                catch (Exception ex)
                {
                    _errors.Enqueue($"{method} {path}: {ex.Message}");
                    throw;
                }
            });
        }
        host.Map("/api/{**missing}", (HttpContext ctx) =>
        {
            _errors.Enqueue($"Unexpected {ctx.Request.Method} {ctx.Request.Path}");
            return Results.NotFound();
        });
        host.MapFallbackToFile("index.html");
        await host.StartAsync(TestContext.Current!.Execution.CancellationToken);
        await browser.RunAsync(new Uri(host.Urls.Single()), async page =>
        {
            // Browserless resets device metrics on navigation, after Playwright creates the context.
            if (!IPAddress.IsLoopback(browser.ListenAddress))
            {
                var session = await page.Context.NewCDPSessionAsync(page);
                page.Load += (_, _) =>
                {
                    if (page.ViewportSize is { } size)
                        _ = session.SendAsync("Emulation.setDeviceMetricsOverride", new Dictionary<string, object>
                        {
                            ["width"] = size.Width, ["height"] = size.Height, ["deviceScaleFactor"] = 1, ["mobile"] = false,
                        });
                };
            }
            page.SetDefaultTimeout(10000);
            try
            {
                await journey(page);
            }
            catch
            {
                foreach (var error in _errors) Console.Error.WriteLine(error);
                throw;
            }
            _errors.ShouldBeEmpty();
        });
    }

    public Task SendAsync(string hub, string method, object data) => _host.Services.GetRequiredService<IHubContext<BrowserHub>>()
        .Clients.Client(_connections[hub].ConnectionId).SendAsync(method, data);

    public Task DisconnectAsync(string hub)
    {
        // Drop the transport; a SignalR close frame from HubCallerContext.Abort disables reconnect.
        _connections[hub].GetHttpContext()!.Abort();
        return Task.CompletedTask;
    }

    internal sealed class BrowserHub(BrowserApp app) : Hub
    {
        private string Name => Context.GetHttpContext()!.Request.Path.Value!.TrimStart('/');
        public override Task OnConnectedAsync()
        {
            app._connections[Name] = Context;
            return Task.CompletedTask;
        }

        public override Task OnDisconnectedAsync(Exception? exception)
        {
            app._connections.TryRemove(new KeyValuePair<string, HubCallerContext>(Name, Context));
            return Task.CompletedTask;
        }
    }
}

internal sealed class BrowserServer(int id)
{
    public int Id { get; } = id;
    public string Name { get; set; } = $"Server {id}";
    public string MachineIdentifier { get; } = $"server-{id}";
    public string Product => "Plex Media Server";
    public string Platform => "Linux";
    public int PreferredConnectionId { get; set; } = id;
    public bool IsEnabled { get; set; } = true;
    public bool Synced => true;
    public bool Owned { get; set; }
    public bool IsDownloadsPausedByUser { get; set; }
    public long OwnerId { get; set; }
    public string? PublicAddress { get; set; }
    public bool Presence { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
}
