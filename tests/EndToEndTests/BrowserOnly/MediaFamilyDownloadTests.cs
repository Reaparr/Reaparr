using System.Text.Json;
using Reaparr.Settings.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using Reaparr.SignalR;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class MediaFamilyDownloadTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    private sealed record Target(int Id, string Type, string Title)
    {
        public Guid TaskId => Guid.Parse($"00000625-0000-4000-8000-{Id:D12}");
    }

    private static readonly Target _artist = new(100, "MusicArtist", "Synth collection");
    private static readonly Target _album = new(110, "MusicAlbum", "Synth album");
    private static readonly Target _track = new(111, "MusicTrack", "Synth track");
    private static readonly Target _video = new(100, "OtherVideos", "Original video");

    internal static BrowserApp Family(string type)
    {
        var app = new BrowserApp(mediaType: type);
        var root = BrowserApp.Item(100, type, type == "MusicArtist" ? "Synth collection" : "Original video");
if (type == "OtherVideos")
    root.MediaData =
    [
        new() { Id = 10001, PlexApiMediaId = 100, PlexApiPartId = 10001, FileName = "original-part-1.mp4", AudioCodec = "aac", AudioQuality = "None", VideoCodec = "h264", VideoQuality = "FullHD", Duration = 6000, Size = 1024 },
        new() { Id = 10002, PlexApiMediaId = 100, PlexApiPartId = 10002, FileName = "original-part-2.mp4", AudioCodec = "aac", AudioQuality = "None", VideoCodec = "h264", VideoQuality = "FullHD", Duration = 6000, Size = 1024 },
        new() { Id = 10003, PlexApiMediaId = 101, PlexApiPartId = 10003, FileName = "alternate-original.mkv", AudioCodec = "flac", AudioQuality = "None", VideoCodec = "hevc", VideoQuality = "FullHD", Duration = 6000, Size = 1024 },
    ];
        else
        {
            foreach (var id in new[] { 110, 120 })
            {
                var album = BrowserApp.Item(id, "MusicAlbum", id == 110 ? _album.Title : "Second album");
album.ParentId = 100;
                for (var index = 1; index <= 2; index++)
                {
                    var key = id + index;
                    var track = BrowserApp.Item(key, "MusicTrack", key == 111 ? _track.Title : $"Recording {key}");
track.ParentId = id;
track.DiscNumber = index;
track.TrackNumber = 1;
track.SortIndex = index;
for (var part = 0; part < 3; part++)
    track.MediaData.Add(new() { Id = key * 100 + part, PlexApiMediaId = key * 10 + part / 2, PlexApiPartId = key * 100 + part, FileName = $"track-{key}-{part}.flac", AudioCodec = "flac", AudioQuality = "Unknown", VideoCodec = "", VideoQuality = "None", Duration = 6000, Size = 1024 });
album.Children.Add(track);
                }
                album.ChildCount = 2;
root.Children.Add(album);
            }
            root.ChildCount = 2;
root.GrandChildCount = 4;
        }
        app.Media.Add(root);
        app.Libraries[0].Count = 1;
        app.Get($"/api/PlexMedia/detail/100", _ => BrowserApp.Result(root));
        app.Folders.Add(new FolderPathDTO
        {
            Id = 42, FolderType = type == "MusicArtist" ? FolderType.MusicFolder : FolderType.OtherVideosFolder,
            MediaType = Enum.Parse<PlexMediaType>(type), DisplayName = "Archive", Directory = "/media/Archive",
            IsDefault = false, IsValid = true, AvailableFreeSpace = 500000,
        });
        app.Post("/api/Download/preview", _ => BrowserApp.Result(Preview([type == "MusicArtist" ? _artist : _video])));
        return app;
    }

    private static object Preview(Target[] targets) => new
    {
        previews = targets.Select(t => new { key = $"preview-{t.Id}", title = t.Title, type = t.Type, size = 1024, qualities = Array.Empty<object>(), children = Array.Empty<object>() }),
        totalSize = targets.Length * 1024, expanded = new { },
    };

    private static DownloadMediaDTO Command(Target target, int? part = null) => new()
    {
        MediaIds = [target.Id], Type = Enum.Parse<PlexMediaType>(target.Type), PlexServerId = 1, PlexLibraryId = 1,
        Qualities = part.HasValue ? [new PlexMediaQualityDTO { DataId = part.Value, MediaDataType = Enum.Parse<PlexMediaType>(target.Type), MediaId = target.Id, VideoQuality = VideoQuality.FullHD }] : [],
        SelectionKind = null, KeepCompletedInDownloadFolder = false,
    };

    private static async Task SelectTrack(IPage page, int album, string title)
    {
        var panel = page.GetByTestId($"music-album-{album}");
        await panel.Locator(".q-expansion-item__container > .q-item").First.ClickAsync();
        await panel.Locator("[data-cy=media-q-table-mobile-card], tbody tr").Filter(new() { HasText = title }).GetByRole(AriaRole.Checkbox).ClickAsync();
    }

    private static async Task OpenDownload(IPage page, bool mobile = false)
    {
        if (mobile) await page.GetByTestId("media-overview-bar-mobile-menu").ClickAsync();
        await page.GetByTestId(mobile ? "media-overview-bar-mobile-download-button" : "media-overview-bar-download-button").ClickAsync();
    }

    private async Task Download(BrowserApp app, Target[] targets, DownloadMediaDTO[] commands, Func<IPage, Task> select,
        bool mobile = false, string destination = "default", bool confirm = true, bool lifecycle = true)
    {
        var first = targets[0];
        var id = first.TaskId;
        var status = "Queued";
        var queued = false;
        var creates = 0;
        var previews = 0;
        var folder = first == _video ? "/media/OtherVideos" : "/media/Music";
        var custom = destination == "custom" ? "/custom/originals" : "";
        int? folderId = destination == "override" ? 42 : null;
        JsonElement Expected(int? destinationFolderPathId, string customDestinationFolderPath) => JsonSerializer.SerializeToElement(new DownloadPreviewRequest
        {
            DownloadMedias = [.. commands], DestinationFolderPathId = destinationFolderPathId, CustomDestinationFolderPath = customDestinationFolderPath,
        }, JsonSerializerOptions.Web);
        app.Post("/api/Download/preview", async ctx =>
        {
            var initial = Interlocked.Increment(ref previews) == 1;
            var request = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            JsonElement.DeepEquals(request, initial ? Expected(null, "") : Expected(folderId, custom)).ShouldBeTrue(request.GetRawText());
            return Preview(targets);
        });
        app.Post("/api/Download/create", async ctx =>
        {
            var request = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            JsonElement.DeepEquals(request, Expected(folderId, custom)).ShouldBeTrue(request.GetRawText());
            Interlocked.Increment(ref creates);
            queued = true;
            return new { movies = 0, tvShows = 0, seasons = 0, episodes = 0, musicArtists = targets.Count(t => t == _artist), musicAlbums = targets.Count(t => t == _album), musicTracks = targets.Count(t => t.Type == "MusicTrack"), photoFolders = 0, photoImages = 0, otherVideos = first == _video ? commands.Length : 0, total = commands.Length };
        });
        app.Get("/api/Download", _ => BrowserApp.Result(new
        {
            downloads = queued ? new[] { new { id = 1, downloadableTasksCount = targets.Length, downloads = targets.Select(t => DownloadQueueTests.Progress(t.TaskId, t.Title, status, status == "Queued" ? 0 : 50, status == "Queued" ? 0 : 512, 1024, t.Id, 1, t.Type)).ToArray() } } : [],
            patchSequenceByServer = new Dictionary<int, long>(),
        }));
        var taskType = first == _video ? "OtherVideo" : first.Type;
        app.Get($"/api/Download/detail/{id}", _ => BrowserApp.Result(new { id, title = first.Title, fullTitle = first.Title, mediaType = first.Type, downloadTaskType = taskType, status, percentage = 0, dataReceived = 0, dataTotal = 1024, audioQuality = "None", createdAt = "2026-11-04T10:00:00Z", fileName = "owned-original", timeRemaining = 0, downloadDirectory = "/downloads", destinationDirectory = folderId.HasValue ? "/media/Archive" : custom.Length > 0 ? custom : folder, fileLocationUrl = "", downloadSpeed = 0, fileTransferSpeed = 0, downloadUrl = "", plexServerId = 1, plexLibraryId = 1, parentId = Guid.Empty, children = Array.Empty<object>() }));
        app.Get($"/api/Download/logs/{id}", ctx =>
        {
            ctx.Request.Query["type"].ToString().ShouldBe(taskType);
            ctx.Request.Query["plexLibraryId"].ToString().ShouldBe("1");
            ctx.Request.Query["plexServerId"].ToString().ShouldBe("1");
            return BrowserApp.Result(Array.Empty<object>());
        });
        foreach (var action in new[] { "start", "pause", "stop", "restart" })
            app.Put($"/api/Download/{action}/{id}", _ => BrowserApp.Result(null));
        app.Delete("/api/Download/delete", async ctx =>
        {
            (await ctx.Request.ReadFromJsonAsync<Guid[]>()).ShouldBe([id]);
            queued = false;
            return null;
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.SetViewportSizeAsync(mobile ? 320 : 1280, mobile ? 568 : 800);
            var created = page.WaitForResponseAsync(app.Url("/api/Download/create"));
            await select(page);
            var dialog = page.GetByTestId("download-confirmation-dialog");
            if (confirm)
            {
                await Expect(dialog).ToContainTextAsync(folder);
                foreach (var target in targets)
                {
                    await Expect(dialog.GetByTestId($"column-title-preview-{target.Id}")).ToHaveTextAsync(target.Title);
                    await Expect(dialog.GetByTestId($"column-dataTotal-preview-{target.Id}")).ToHaveTextAsync("1.02 kB");
                }
                if (first != _video) await Expect(dialog.Locator("[data-cy^=column-qualities-], th:text-is('Quality')")).ToHaveCountAsync(0);
                await Expect(dialog.Locator("input, [role=checkbox], [role=radio]")).ToHaveCountAsync(0);
                var submit = page.GetByTestId("download-confirmation-submit");
                if (destination != "default")
                {
                    await submit.Locator("button[aria-haspopup]").ClickAsync();
                    if (folderId.HasValue)
                        await page.GetByTestId("download-confirmation-destination-42").ClickAsync();
                    else
                    {
                        await page.GetByTestId("download-confirmation-destination-custom").ClickAsync();
                        var originals = page.GetByTestId("directory-browser-row-0");
                        await Expect(originals).ToContainTextAsync("Originals");
                        var directory = await page.RunAndWaitForResponseAsync(() => originals.ClickAsync(),
                            r => new Uri(r.Url).AbsolutePath == "/api/FolderPath/directory");
                        Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(directory.Url).Query)["path"].ToString().ShouldBe(custom);
                        await page.GetByTestId("directory-browser-confirm-button").ClickAsync();
                    }
                    await Expect(dialog).ToContainTextAsync(folderId.HasValue ? "/media/Archive" : custom);
                    await page.Keyboard.PressAsync("Escape");
                    await Expect(dialog.GetByTestId($"column-title-preview-{first.Id}")).ToHaveTextAsync(first.Title);
                }
                creates.ShouldBe(0);
                await submit.Locator("button").First.ClickAsync();
            }
            (await created).Ok.ShouldBeTrue();
            previews.ShouldBe(!confirm ? 0 : destination == "default" ? 1 : 2);
            await Expect(dialog).ToHaveCountAsync(0);
            await page.GotoAsync("/downloads");
            ILocator Column(string name, Guid key) => page.Locator($"[data-cy=column-{name}-{key}]:visible");
            foreach (var target in targets)
            {
                await Expect(Column("title", target.TaskId)).ToHaveTextAsync(target.Title);
                await Expect(Column("status", target.TaskId)).ToHaveTextAsync("Queued");
            }
            if (targets.Length > 1)
            {
                await page.ReloadAsync();
                foreach (var target in targets) await Expect(Column("title", target.TaskId)).ToHaveTextAsync(target.Title);
            }
            creates.ShouldBe(1);
            if (!lifecycle) return;
            var details = Column("actions-details", id);
            await Expect(details).ToHaveAttributeAsync("aria-label", $"Details: {first.Title}");
            var logs = await page.RunAndWaitForResponseAsync(() => details.ClickAsync(), r => new Uri(r.Url).AbsolutePath == $"/api/Download/logs/{id}");
            logs.Ok.ShouldBeTrue();
            await Expect(page.GetByTestId("download-details-dialog-title")).ToHaveTextAsync(first.Title);
            await page.Locator("[data-cy=dialog-close-button]:visible").ClickAsync();
            async Task Publish(DownloadStatus next)
            {
                status = next.ToString();
                await app.SendAsync("download", "ServerDownloadProgress", new ServerDownloadProgressMessagePackDTO
                {
                    Id = 1, DownloadableTasksCount = 1,
                    Downloads = [new DownloadProgressMessagePackDTO
                    {
                        Id = id, Title = first.Title, MediaType = Enum.Parse<PlexMediaType>(first.Type), Status = next,
                        Percentage = 50, DataReceived = 512, DataTotal = 1024,
                        DownloadSpeed = next == DownloadStatus.Downloading ? 1024 : 0, TimeRemaining = 0, Children = [],
                    }],
                });
                await Expect(Column("status", id)).ToHaveTextAsync(status);
            }
            async Task Action(string name, DownloadStatus next)
            {
                var response = await page.RunAndWaitForResponseAsync(() => Column($"actions-{name}", id).ClickAsync(), app.Url($"/api/Download/{name}/{id}"));
                response.Ok.ShouldBeTrue();
                await Publish(next);
            }
            if (first == _video)
            {
                await Publish(DownloadStatus.Downloading);
                await Action("stop", DownloadStatus.Stopped);
                await Expect(Column("actions-start", id)).ToHaveCountAsync(0);
                await Action("restart", DownloadStatus.Downloading);
                await Action("stop", DownloadStatus.Stopped);
                await Column("actions-delete", id).ClickAsync();
                await Expect(page.GetByTestId("downloads-empty")).ToBeVisibleAsync();
            }
            else
            {
                await Action("start", DownloadStatus.Downloading);
                await Action("pause", DownloadStatus.Paused);
            }
        });
    }

    [Test]
    [Arguments("artist")]
    [Arguments("album")]
    [Arguments("track")]
    public async Task ShouldDownloadMostSpecificSelectedMusicAncestor(string scope)
    {
        var target = scope == "artist" ? _artist : scope == "album" ? _album : _track;
        await Download(Family("MusicArtist"), [target], [Command(target)], async page =>
        {
            await page.GotoAsync("/music/1/details/100");
            await SelectTrack(page, 110, _track.Title);
            var panel = page.GetByTestId("music-album-110");
            await Expect(panel).ToContainTextAsync("Recording 112");
            if (target != _track) await page.GetByTestId("music-album-checkbox-110").ClickAsync();
            if (target == _artist) await page.GetByTestId("music-artist-checkbox").ClickAsync();
            var toggle = panel.Locator(".q-expansion-item__container > .q-item").First;
            var row = panel.Locator("[data-cy=media-q-table-mobile-card], tbody tr").Filter(new() { HasText = _track.Title });
            await toggle.ClickAsync();
            await Expect(row).ToBeHiddenAsync();
            await toggle.ClickAsync();
            await Expect(row.GetByRole(AriaRole.Checkbox)).ToHaveAttributeAsync("aria-checked", "true");
            await OpenDownload(page, target == _track);
        }, mobile: target == _track, destination: target == _album ? "override" : "default");
    }

    [Test]
    public async Task ShouldConfirmMixedAlbumAndTrackWhenOnlyTrackRequiresApproval()
    {
        var app = Family("MusicArtist");
        app.Settings.ConfirmationSettings.AskDownloadMusicAlbumConfirmation = false;
app.Settings.ConfirmationSettings.AskDownloadMusicTrackConfirmation = true;
        var other = new Target(121, "MusicTrack", "Recording 121");
        await Download(app, [_album, other], [Command(_album), Command(other)], async page =>
        {
            await page.GotoAsync("/music/1/details/100");
            await page.GetByTestId("music-album-checkbox-110").ClickAsync();
            await SelectTrack(page, 120, other.Title);
            await OpenDownload(page);
        }, lifecycle: false);
    }

    [Test]
    [Arguments("MusicArtist", "music")]
    [Arguments("OtherVideos", "other-videos")]
    public async Task ShouldRecoverFromPreviewAndCreateFailuresBeforeQueueRefresh(string type, string route)
    {
        var app = Family(type);
        var previews = 0;
        var creates = 0;
        var queued = false;
        var status = "Queued";
        var taskId = Guid.Parse("60606060-6060-4060-8060-606060606060");
        app.Post("/api/Download/preview", async ctx =>
        {
            await ctx.Request.ReadFromJsonAsync<DownloadPreviewRequest>();
            if (Interlocked.Increment(ref previews) == 1)
                return BrowserApp.Error(StatusCodes.Status503ServiceUnavailable, "Preview unavailable");
            return new { previews = new[] { new { key = "root", title = type == "MusicArtist" ? "Synth collection" : "Original video", type, size = 1024, qualities = Array.Empty<object>(), children = Array.Empty<object>() } }, totalSize = 1024, expanded = new { } };
        });
        app.Post("/api/Download/create", async ctx =>
        {
            await ctx.Request.ReadFromJsonAsync<CreateDownloadTasksRequest>();
            if (Interlocked.Increment(ref creates) == 1)
                return BrowserApp.Error(StatusCodes.Status503ServiceUnavailable, "Queue unavailable");
            queued = true;
            return new { movies = 0, tvShows = 0, seasons = 0, episodes = 0, musicArtists = 1, musicAlbums = 0, musicTracks = 0, photoFolders = 0, photoImages = 0, otherVideos = 1, total = 1 };
        });
        app.Put($"/api/Download/start/{taskId}", _ => { status = "Downloading"; return BrowserApp.Result(null); });
        app.Get("/api/Download", _ => BrowserApp.Result(new
        {
            downloads = queued ? new[] { new { id = 1, downloadableTasksCount = 1, downloads = new[] { DownloadQueueTests.Progress(taskId, type == "MusicArtist" ? _artist.Title : _video.Title, status, status == "Downloading" ? 25 : 0, status == "Downloading" ? 256 : 0, 1024, 100, 1, type) } } } : [],
            patchSequenceByServer = new Dictionary<int, long>(),
        }));
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync($"/{route}/1/details/100");
            await page.GetByTestId(type == "MusicArtist" ? "music-artist-checkbox" : "other-video-root-checkbox").ClickAsync();
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-error")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("download-confirmation-submit").Locator("button").First).ToBeDisabledAsync();
            await page.GetByTestId("download-confirmation-retry").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-submit").Locator("button").First).ToBeEnabledAsync();
            var failedCreate = page.WaitForResponseAsync(response => response.Url.Contains("/api/Download/create", StringComparison.Ordinal));
            await page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync();
            (await failedCreate).Status.ShouldBe(StatusCodes.Status503ServiceUnavailable);
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToHaveCountAsync(0);
            queued.ShouldBeFalse();
            await OpenDownload(page);
            var successfulCreate = page.WaitForResponseAsync(response => response.Url.Contains("/api/Download/create", StringComparison.Ordinal));
            await page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync();
            (await successfulCreate).Ok.ShouldBeTrue();
            await Expect(page.GetByTestId("download-confirmation-submit")).ToHaveCountAsync(0);
            await page.GotoAsync("/downloads");
            var queueStatus = page.GetByTestId($"column-status-{taskId}");
            await Expect(queueStatus).ToHaveTextAsync("Queued");
            await page.RunAndWaitForResponseAsync(() => page.GetByTestId($"column-actions-start-{taskId}").ClickAsync(), app.Url($"/api/Download/start/{taskId}"));
            await app.SendAsync("notifications", "RefreshNotification", "DownloadTasks");
            await Expect(queueStatus).ToHaveTextAsync("Downloading");
            previews.ShouldBe(3);
            creates.ShouldBe(2);
        });
    }

    [Test]
    [Arguments("music", "music-track")]
    [Arguments("other-videos", "other-videos")]
    public async Task ShouldSkipOnlySavedFamilyPreference(string route, string control)
    {
        var target = route == "music" ? _track : _video;
        var app = Family(target == _track ? _artist.Type : _video.Type);
        DownloadMediaDTO[] commands = target == _track ? [Command(_track)] : [Command(_video, 10001), Command(_video, 10002), Command(_video, 10003)];
        await Download(app, [target], commands, async page =>
        {
            await page.GotoAsync("/settings/ui");
            var toggle = page.GetByTestId($"ask-download-{control}-confirmation");
            var saved = await page.RunAndWaitForResponseAsync(() => toggle.ClickAsync(), r => r.Request.Method == "PUT" && r.Url == app.Url("/api/Settings"));
            var preferences = JsonSerializer.Deserialize<SettingsModelDTO>(saved.Request.PostData!, DefaultJsonSerializerOptions.ConfigStandard)!.ConfirmationSettings;
            (target == _track ? preferences.AskDownloadMusicTrackConfirmation : preferences.AskDownloadOtherVideosConfirmation).ShouldBeFalse();
            preferences.AskDownloadMovieConfirmation.ShouldBeTrue();
            preferences.AskDownloadTvShowConfirmation.ShouldBeTrue();
            await page.ReloadAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-checked", "false");
            await page.GotoAsync($"/{route}/1/details/100");
            if (target == _track) await SelectTrack(page, 110, _track.Title);
            else await page.GetByTestId("other-video-root-checkbox").ClickAsync();
            await OpenDownload(page);
        }, confirm: false, lifecycle: false);
    }

    [Test]
    public async Task ShouldKeepMusicQualityInformationalAndConfirmArtistFromPoster()
    {
        var app = Family("MusicArtist");
        app.Media[0].Qualities = [new() { MediaId = 100, DataId = -1, MediaDataType = PlexMediaType.MusicArtist, AudioQuality = AudioQuality.FLAC_16Bit_44_1kHz, VideoQuality = VideoQuality.None }];
        await Download(app, [_artist], [Command(_artist)], async page =>
        {
            var requests = 0;
            page.Request += (_, r) => { if (r.Url == app.Url("/api/Download/preview") || r.Url == app.Url("/api/Download/create")) Interlocked.Increment(ref requests); };
            await page.GotoAsync("/music/1");
            var label = page.Locator(".media-poster-quality-bar .q-chip");
            await Expect(label).ToContainTextAsync("FLAC 16-bit 44.1 kHz");
            (await label.EvaluateAsync<bool>("el => el.classList.contains('q-chip--clickable')")).ShouldBeFalse();
            await label.ClickAsync();
            requests.ShouldBe(0);
            await page.GetByTestId("media-poster-menu-trigger").ClickAsync();
            await page.GetByTestId("media-poster-menu-download").ClickAsync();
        }, mobile: true, lifecycle: false);
    }

    [Test]
    public async Task ShouldRecoverInvalidMusicRoutesWithoutRequestingDetails()
    {
        var app = Family("MusicArtist");
        await app.RunAsync(Browser, async page =>
        {
            var details = 0;
            page.Request += (_, r) => { if (r.Url.Contains("/api/PlexMedia/detail/")) Interlocked.Increment(ref details); };
            foreach (var (path, back) in new[] { ("/music/Infinity/details/100", "/music"), ("/music/1/details/not-an-id", "/music/1") })
            {
                await page.GotoAsync(path);
                var error = page.GetByTestId("music-details-error");
                await Expect(error).ToContainTextAsync("Invalid music library or artist.");
                await error.GetByRole(AriaRole.Button, new() { Name = "Back" }).ClickAsync();
                await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == back);
            }
            await Expect(page.Locator(".media-poster-card")).ToContainTextAsync(_artist.Title);
            details.ShouldBe(0);
        });
    }

    [Test]
    [Arguments("default")]
    [Arguments("override")]
    [Arguments("custom")]
    public async Task ShouldRetainOriginalPartsAndDestinationThroughQueueLifecycle(string destination)
    {
        var app = Family("OtherVideos");
        app.Get("/api/FolderPath/directory", ctx =>
        {
            var path = ctx.Request.Query["path"].ToString();
            return BrowserApp.Result(new
            {
                current = new { name = path.Length == 0 ? "Root" : "Archive", path, type = "Folder", extension = "", size = 0, hasReadPermission = true, hasWritePermission = true },
                directories = path.Length == 0 ? new[] { new { name = "Originals", path = "/custom/originals", type = "Folder", extension = "", size = 0, hasReadPermission = true, hasWritePermission = true } } : Array.Empty<object>(),
                files = Array.Empty<object>(), parent = "/",
            });
        });
        int[] parts = destination == "default" ? [10001, 10002, 10003] : [destination == "custom" ? 10003 : 10001];
        await Download(app, [_video], parts.Select(part => Command(_video, part)).ToArray(), async page =>
        {
            await page.GotoAsync("/other-videos/1/details/100");
            await Expect(page.GetByTestId("other-video-media-list")).ToContainTextAsync("original-part-2.mp4");
            var control = destination == "default" ? page.GetByTestId("other-video-root-checkbox") : page.GetByLabel(destination == "custom" ? "Selection alternate-original.mkv" : "Selection original-part-1.mp4");
            await control.ClickAsync();
            if (destination == "custom")
            {
                var box = (await control.BoundingBoxAsync())!;
                Math.Min(box.Width, box.Height).ShouldBeGreaterThanOrEqualTo(44f);
            }
            await OpenDownload(page, destination == "custom");
        }, mobile: destination == "custom", destination: destination);
    }

    [Test]
    public async Task ShouldSubmitSelectedOriginalPartsFromTwoVersions()
    {
        var app = Family("OtherVideos");
        CreateDownloadTasksRequest? create = null;
        app.Post("/api/Download/create", async ctx =>
        {
            create = await ctx.Request.ReadFromJsonAsync<CreateDownloadTasksRequest>();
            return new { movies = 0, tvShows = 0, seasons = 0, episodes = 0, musicArtists = 0, musicAlbums = 0, musicTracks = 0, photoFolders = 0, photoImages = 0, otherVideos = 2, total = 2 };
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/other-videos/1/details/100");
            await page.GetByLabel("Selection original-part-1.mp4").ClickAsync();
            await page.GetByLabel("Selection alternate-original.mkv").ClickAsync();
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToBeVisibleAsync();
            var response = page.WaitForResponseAsync(item => item.Url.Contains("/api/Download/create", StringComparison.Ordinal));
            await page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync();
            (await response).Ok.ShouldBeTrue();
            var selections = create.ShouldNotBeNull().DownloadMedias;
            selections.Count.ShouldBe(2);
            selections.Select(item => item.Qualities.Single().DataId).ShouldBe(new[] { 10001, 10003 });
            selections.Select(item => item.Qualities.Single().MediaId).ShouldBe(new[] { 100, 100 });
        });
    }

    [Test]
    public async Task ShouldSubmitOnlySelectedOriginalPartsWithTheirExactVersionQualities()
    {
        var app = Family("OtherVideos");
        DownloadRequest? preview = null;
        DownloadRequest? create = null;
        app.Post("/api/Download/preview", async ctx =>
        {
            preview = new(await ctx.Request.ReadFromJsonAsync<JsonElement>());
            return new { previews = new[] { new { key = "original", title = "Original video", type = "OtherVideos", size = 1024, qualities = Array.Empty<object>(), children = Array.Empty<object>() } }, totalSize = 1024, expanded = new { } };
        });
        app.Post("/api/Download/create", async ctx =>
        {
            create = new(await ctx.Request.ReadFromJsonAsync<JsonElement>());
            return new { movies = 0, tvShows = 0, seasons = 0, episodes = 0, musicArtists = 0, musicAlbums = 0, musicTracks = 0, photoFolders = 0, photoImages = 0, otherVideos = 1, total = 1 };
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/other-videos/1/details/100");
            await page.GetByLabel("Selection original-part-1.mp4").ClickAsync();
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToBeVisibleAsync();
            var response = page.WaitForResponseAsync(item => item.Url.Contains("/api/Download/create", StringComparison.Ordinal));
            await page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync();
            (await response).Ok.ShouldBeTrue();
            var selection = create.ShouldNotBeNull().Body.DownloadMedias.Single();
            selection.Type.ShouldBe(PlexMediaType.OtherVideos);
            selection.MediaIds.ShouldBe(new[] { 100 });
            var quality = selection.Qualities.Single();
            quality.DataId.ShouldBe(10001);
            quality.MediaId.ShouldBe(100);
            quality.VideoQuality.ShouldBe(VideoQuality.FullHD);
            preview.ShouldNotBeNull().Selections.GetRawText().ShouldBe(create.Selections.GetRawText());
            create.Body.DestinationFolderPathId.ShouldBeNull();
        });
    }
}
