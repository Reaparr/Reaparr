using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reactive.Linq;
using Moq.Contrib.HttpClient;
using Reaparr.External.Contracts;
using Reaparr.Settings.Contracts;

namespace Reaparr.IntegrationTests;

public class CreateDownloadTasksEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldRejectMixedIntegrationRequestBeforeCreatingMovie_WhenMusicIsIncluded()
    {
        // Arrange
        var seed = new Seed(231166);
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexAccountCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 1;
                x.PlexMusicLibraryCount = 1;
                x.MusicArtistCount = 1;
                x.RadarrIntegrationCount = 1;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var db = await factory.CreateAsync();
        var movie = await db.PlexMovies.SingleAsync(CancellationToken);
        var artist = await db.PlexMusicArtists.SingleAsync(CancellationToken);
        var integrationId = await db.RadarrIntegrations.Select(x => x.Id).SingleAsync(CancellationToken);
        var movieSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            PlexLibraryId = movie.PlexLibraryId,
            PlexServerId = movie.PlexServerId,
            MediaIds = [movie.Id],
            Qualities = [],
            SelectionKind = null,
        };
        var request = new CreateDownloadTasksRequest(
            [
                movieSelection,
                movieSelection with
                {
                    Type = PlexMediaType.MusicArtist,
                    PlexLibraryId = artist.PlexLibraryId,
                    PlexServerId = artist.PlexServerId,
                    MediaIds = [artist.Id],
                },
            ],
            integration: new IntegrationIdentity(IntegrationType.Radarr, integrationId)
        );
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var create = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            BaseResultDTO
        >(new CreateDownloadTasksEndpointRequest { Request = request });

        // Assert
        create.Response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        create.Result.IsSuccess.ShouldBeFalse();
        create
            .Result.Errors.SelectMany(x => x.Reasons)
            .Select(x => x.Message)
            .ShouldContain(
                "Integration downloads support only movie and TV selections.",
                await create.Response.Content.ReadAsStringAsync(CancellationToken)
            );
        using var final = await factory.CreateAsync();
        (await final.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        (await final.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await final.DownloadTaskMovieFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
        (await final.DownloadTaskMusicArtists.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    [Arguments("first", 0)]
    [Arguments("second", 1)]
    [Arguments("reordered", 0)]
    [Arguments("missing", -1)]
    [Arguments("replaced part", -1)]
    [Arguments("ambiguous", -1)]
    public async Task ShouldStreamOnlyTheSelectedOtherVideoOriginal_WhenPlexListsMultipleVersions(
        string scenario,
        int expectedIndex
    )
    {
        // Arrange
        var seed = new Seed(231167);
        var wrapper = new Mock<IDashMpdCliWrapper>(MockBehavior.Strict);
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 2;
                x.PlexMovieLibraryCount = 1;
                x.PlexOtherVideoLibraryCount = 1;
                x.OtherVideoCount = 1;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
            config.OverrideServices = builder =>
                builder.RegisterInstance(wrapper.Object).As<IDashMpdCliWrapper>().ExternallyOwned();
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        var fileSystem = container.Resolve<IFileSystem>();
        using var db = await factory.CreateAsync();
        var video = await db.PlexOtherVideos.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var first = video.MediaDataList.Single();
        var second = FakeData
            .GetPlexOtherVideoMediaData(seed)
            .RuleFor(x => x.PlexOtherVideoId, _ => video.Id)
            .RuleFor(x => x.PlexLibraryId, _ => video.PlexLibraryId)
            .RuleFor(x => x.PlexServerId, _ => video.PlexServerId)
            .RuleFor(x => x.PlexApiRatingKey, _ => video.PlexApiRatingKey)
            .Generate();
        db.PlexOtherVideoData.Add(second);
        await db.SaveChangesAsync(CancellationToken);
        second.PlexApiMediaId.ShouldNotBe(first.PlexApiMediaId);
        second.PlexApiPartId.ShouldNotBe(first.PlexApiPartId);
        var selected = scenario == "first" ? first : second;
        var secondary = await db.PlexAccounts.OrderBy(x => x.Id).LastAsync(CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == secondary.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsMain, false), CancellationToken);
        await db.PlexAccountServers.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.AuthToken, x => x.PlexAccountId == secondary.Id ? "secondary" : "main"),
            CancellationToken
        );
        var removed = await db
            .PlexAccountLibraries.Where(x => x.PlexLibraryId == video.PlexLibraryId && x.PlexAccountId == secondary.Id)
            .ExecuteDeleteAsync(CancellationToken);
        removed.ShouldBe(1);
        var machineId = await db.GetPlexServerMachineIdentifierById(video.PlexServerId);
        var settings = container.Resolve<IUserSettings>().ServerSettings;
        settings.SetServerName(machineId);
        settings.Data.Single(x => x.MachineIdentifier == machineId).AllowStreamDownloader = true;
        (await db.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(0);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.OtherVideos,
            SelectionKind = null,
            PlexServerId = video.PlexServerId,
            PlexLibraryId = video.PlexLibraryId,
            MediaIds = [video.Id],
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaId = video.Id,
                    DataId = selected.Id,
                    MediaDataType = PlexMediaType.OtherVideos,
                    VideoQuality = selected.VideoQuality,
                },
            ],
        };
        PlexOtherVideoMediaData[] inventory = scenario switch
        {
            "reordered" => [second, first],
            "missing" => [first],
            "ambiguous" => [first, second, second],
            _ => [first, second],
        };
        var metadataPath = $"/library/metadata/{video.PlexApiRatingKey}";
        const string decisionPath = "/video/:/transcode/universal/decision";
        const string manifestPath = "/video/:/transcode/universal/start.mpd";
        var metadata = new
        {
            MediaContainer = new
            {
                Metadata = new[]
                {
                    new
                    {
                        ratingKey = video.PlexApiRatingKey.ToString(),
                        key = metadataPath,
                        type = "movie",
                        title = video.Title,
                        Media = inventory.Select(x => new
                        {
                            id = x.PlexApiMediaId,
                            Part = new[]
                            {
                                new
                                {
                                    id = scenario == "replaced part" && x == selected
                                        ? Math.Max(first.PlexApiPartId, second.PlexApiPartId) + 1
                                        : x.PlexApiPartId,
                                    key = x.Key,
                                    file = x.OriginalFilename,
                                },
                            },
                        }),
                    },
                },
            },
        };
        using var client = container.GetApiClient();
        await client.SignIn();
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        container
            .Resolve<Mock<HttpMessageHandler>>()
            .SetupRequest(request =>
                request.RequestUri!.AbsolutePath.StartsWith("/library/")
                || request.RequestUri.AbsolutePath.StartsWith("/video/")
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    requests.Enqueue(request);
                    var path = request.RequestUri!.AbsolutePath;
                    if (path == metadataPath)
                        return metadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                    if (path == decisionPath)
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(
                                FakePlexApiData.GetMakeDecisionMediaContainerJsonText(),
                                System.Text.Encoding.UTF8,
                                "application/json"
                            ),
                        };
                    if (path == manifestPath)
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(
                                """<MPD xmlns="urn:mpeg:dash:schema:mpd:2011"><Period><AdaptationSet mimeType="video/mp4"><Representation width="1920" height="1080" /></AdaptationSet></Period></MPD>"""
                            ),
                        };
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }
            );
        byte[] bytes = [1, 2, 3, 4];
        Action<DashDownloadCompletedEventArgs>? completed = null;
        wrapper.SetupGet(x => x.Progress).Returns(Observable.Empty<DashDownloadProgress>());
        wrapper
            .SetupGet(x => x.DownloadCompleted)
            .Returns(Observable.FromEvent<DashDownloadCompletedEventArgs>(h => completed += h, h => completed -= h));
        wrapper
            .Setup(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()))
            .Returns<DashMpdCliOptions>(async options =>
            {
                await fileSystem.File.WriteAllBytesAsync(options.Output, bytes, CancellationToken);
                completed.ShouldNotBeNull().Invoke(new DashDownloadCompletedEventArgs(false, 0, Result.Ok()));
                return Result.Ok();
            });
        wrapper.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask);

        // Act
        var response = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(new CreateDownloadTasksEndpointRequest { Request = new CreateDownloadTasksRequest([selection]) });

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.Count.ShouldBe(0);
        response.Result.Value.ShouldNotBeNull().OtherVideos.ShouldBe(1);
        response.Result.Value.Total.ShouldBe(1);
        var status = expectedIndex < 0 ? DownloadStatus.SourceUnavailable : DownloadStatus.Completed;
        await WaitForDatabaseConditionAsync(async () =>
        {
            using var poll = await factory.CreateAsync();
            return await poll.DownloadTaskOtherVideoFiles.AnyAsync(x => x.DownloadStatus == status, CancellationToken)
                && container.MockDownloadHubService.DownloadPatchList.Any(x => x.Upserts.Any(p => p.Status == status));
        });
        using var final = await factory.CreateAsync();
        var file = await final.DownloadTaskOtherVideoFiles.Include(x => x.Parent).SingleAsync(CancellationToken);
        file.Parent!.DownloadStatus.ShouldBe(status);
        file.DownloadStatus.ShouldBe(status);
        file.PlexLibraryId.ShouldBe(video.PlexLibraryId);
        file.PlexServerId.ShouldBe(video.PlexServerId);
        file.PlexApiRatingKey.ShouldBe(video.PlexApiRatingKey);
        file.PlexApiMediaId.ShouldBe(selected.PlexApiMediaId);
        file.PlexApiPartId.ShouldBe(selected.PlexApiPartId);
        file.FileLocationUrl.ShouldBe(selected.Key);
        container
            .MockDownloadHubService.DownloadPatchList.Where(x => x.ServerId == video.PlexServerId)
            .SelectMany(x => x.Upserts)
            .ShouldContain(x => x.Id == file.Id && x.ParentId == file.ParentId && x.Status == status);
        var calls = requests.ToArray();
        calls.ShouldAllBe(x => x.Method == HttpMethod.Get);
        calls[0].RequestUri!.AbsolutePath.ShouldBe(metadataPath);
        calls[0].Headers.GetValues("X-Plex-Token").Single().ShouldBe("main");
        var destination = Path.Combine(
            container.PathProvider.DefaultOtherDestinationFolder,
            video.Title.SanitizeFolderName(),
            selected.OriginalFilename
        );
        fileSystem.File.Exists(file.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeFalse();
        if (expectedIndex < 0)
        {
            calls.Length.ShouldBe(1);
            wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Never());
            file.DataReceived.ShouldBe(0);
            fileSystem.File.Exists(destination).ShouldBeFalse();
            return;
        }
        calls
            .Select(x => x.RequestUri!.AbsolutePath)
            .ShouldBe([metadataPath, decisionPath, metadataPath, decisionPath, manifestPath]);
        foreach (var request in calls[1..4])
            request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("main");
        foreach (var call in calls.Where(x => x.RequestUri!.AbsolutePath != metadataPath))
        {
            var query = System.Web.HttpUtility.ParseQueryString(call.RequestUri!.Query);
            query["path"].ShouldBe(metadataPath);
            query["mediaIndex"].ShouldBe(expectedIndex.ToString());
            query["partIndex"].ShouldBe("0");
        }
        var manifest = calls[4].RequestUri!;
        System.Web.HttpUtility.ParseQueryString(manifest.Query)["X-Plex-Token"].ShouldBe("main");
        wrapper.Verify(x => x.StartAsync(It.IsAny<DashMpdCliOptions>()), Times.Once());
        wrapper.Verify(x => x.StartAsync(It.Is<DashMpdCliOptions>(o => new Uri(o.MpdUrl) == manifest)), Times.Once());
        file.DestinationFilePath.ShouldBe(destination);
        file.DataReceived.ShouldBe(bytes.Length);
        file.FileDataTransferred.ShouldBe(bytes.Length);
        (await fileSystem.File.ReadAllBytesAsync(destination, CancellationToken)).ShouldBe(bytes);
    }

    [Test]
    public async Task ShouldCompleteOriginalDownloadsForAllFiveFamilies_WhenCreatedThroughHttp()
    {
        // Arrange
        const int fileSize = 1024 * 1024;
        var seed = new Seed(231156);
        var originalBytes = new ConcurrentDictionary<string, byte[]>();
        var downloadRequests = new ConcurrentBag<(string Url, string TargetPath)>();
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 3;
                x.PlexTvShowLibraryCount = 1;
                x.TvShowCount = 1;
                x.TvShowSeasonCount = 1;
                x.TvShowEpisodeCount = 1;
                x.PlexMusicLibraryCount = 1;
                x.MusicArtistCount = 1;
                x.MusicAlbumCount = 1;
                x.MusicTrackCount = 1;
                x.PlexPhotoLibraryCount = 1;
                x.PhotoAlbumCount = 1;
                x.PhotoCount = 1;
                x.PhotoClipCount = 1;
                x.PlexOtherVideoLibraryCount = 1;
                x.OtherVideoDownloadTasksCount = 1;
                x.OtherVideoFileDownloadTasksCount = 1;
                x.OtherVideoCount = 1;
                x.DownloadFileSizeInMb = 1;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
            config.MockDownloadServiceFactory = file =>
                configuration =>
                {
                    var downloader = MockDownloadService.SuccessFactory(file)(configuration);
                    var mock = Mock.Get(downloader);
                    mock.Setup(x =>
                            x.DownloadFileTaskAsync(
                                It.IsAny<string>(),
                                It.IsAny<string>(),
                                It.IsAny<CancellationToken>()
                            )
                        )
                        .Returns<string, string, CancellationToken>(
                            async (url, targetPath, cancellationToken) =>
                            {
                                downloadRequests.Add((url, targetPath));
                                await file.WriteAllBytesAsync(
                                    targetPath,
                                    originalBytes[new Uri(url).AbsolutePath],
                                    cancellationToken
                                );
                                mock.Raise(
                                    x => x.DownloadFileCompleted += null,
                                    downloader,
                                    new AsyncCompletedEventArgs(null, false, downloader.Package)
                                );
                            }
                        );
                    return downloader;
                };
        });
        container.Resolve<IDownloadManagerSettings>().DownloadSegments = 1;
        var factory = container.Resolve<IReaparrDbContextFactory>();
        var fileSystem = container.Resolve<IFileSystem>();
        var paths = container.PathProvider;
        using var arrangeContext = await factory.CreateAsync();
        var movies = await arrangeContext
            .PlexMovies.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var show = await arrangeContext.PlexTvShows.SingleAsync(CancellationToken);
        var season = await arrangeContext.PlexTvShowSeason.SingleAsync(CancellationToken);
        var episode = await arrangeContext
            .PlexTvShowEpisodes.Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var artist = await arrangeContext.PlexMusicArtists.SingleAsync(CancellationToken);
        var album = await arrangeContext.PlexMusicAlbums.SingleAsync(CancellationToken);
        var track = await arrangeContext.PlexMusicTracks.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var photoLibrary = await arrangeContext.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var photoAlbum = await arrangeContext.PlexPhotoAlbums.SingleAsync(CancellationToken);
        var photos = await arrangeContext
            .PlexPhotoMediaData.Where(x => x.PlexLibraryId == photoLibrary.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var video = await arrangeContext.PlexOtherVideos.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        movies.Count.ShouldBe(3);
        photos.Count.ShouldBe(2);
        (
            await arrangeContext.PlexPhotoAlbumMemberships.CountAsync(
                x => x.PlexPhotoAlbumId == photoAlbum.Id,
                CancellationToken
            )
        ).ShouldBe(2);
        var movieOriginals = movies.Select(x => x.MediaDataList.OrderBy(data => data.Id).First()).ToList();
        var episodeOriginal = episode.MediaDataList.PickMediaQuality();
        episodeOriginal.ShouldNotBeNull();
        var trackOriginal = track.MediaDataList.Single();
        var videoOriginal = video.MediaDataList.Single();
        var photoServer = await arrangeContext.PlexServers.SingleAsync(
            x => x.Id == photoLibrary.PlexServerId,
            CancellationToken
        );
        var photoRootName = $"{photoServer.Name} - {photoLibrary.Title}".SanitizeFolderName();
        var expectedFiles =
            new List<(
                DownloadTaskType Type,
                int RatingKey,
                long MediaId,
                long PartId,
                int LibraryId,
                string FileName,
                string Key,
                string Destination
            )>();
        foreach (var movie in movies)
        {
            var original = movieOriginals.Single(x => x.PlexMovieId == movie.Id);
            expectedFiles.Add(
                (
                    DownloadTaskType.MovieData,
                    original.PlexApiRatingKey,
                    original.PlexApiMediaId,
                    original.PlexApiPartId,
                    movie.PlexLibraryId,
                    original.GetFileName,
                    original.Key,
                    Path.Combine(
                        paths.DefaultMovieDestinationFolder,
                        movie.Title.SanitizeFolderName(),
                        original.GetFileName
                    )
                )
            );
        }
        expectedFiles.Add(
            (
                DownloadTaskType.EpisodeData,
                episodeOriginal.PlexApiRatingKey,
                episodeOriginal.PlexApiMediaId,
                episodeOriginal.PlexApiPartId,
                episode.PlexLibraryId,
                episodeOriginal.GetFileName,
                episodeOriginal.Key,
                Path.Combine(
                    paths.DefaultTvShowsDestinationFolder,
                    show.Title.SanitizeFolderName(),
                    season.Title.SanitizeFolderName(),
                    episodeOriginal.GetFileName
                )
            )
        );
        expectedFiles.Add(
            (
                DownloadTaskType.MusicTrackData,
                trackOriginal.PlexApiRatingKey,
                trackOriginal.PlexApiMediaId,
                trackOriginal.PlexApiPartId,
                track.PlexLibraryId,
                trackOriginal.OriginalFilename.GetFileName(),
                trackOriginal.Key,
                Path.Combine(
                    paths.DefaultMusicDestinationFolder,
                    artist.Title.SanitizeFolderName(),
                    album.Title.SanitizeFolderName(),
                    trackOriginal.OriginalFilename.GetFileName()
                )
            )
        );
        foreach (var photo in photos)
        {
            expectedFiles.Add(
                (
                    DownloadTaskType.PhotoAsset,
                    photo.PlexApiRatingKey,
                    photo.PlexApiMediaId,
                    photo.PlexApiPartId,
                    photo.PlexLibraryId,
                    photo.OriginalFilename.GetFileName(),
                    photo.Key,
                    Path.Combine(
                        paths.DefaultPhotosDestinationFolder,
                        photoRootName,
                        photo.OriginalFilename.GetFileName()
                    )
                )
            );
        }
        expectedFiles.Add(
            (
                DownloadTaskType.OtherVideoData,
                videoOriginal.PlexApiRatingKey,
                videoOriginal.PlexApiMediaId,
                videoOriginal.PlexApiPartId,
                video.PlexLibraryId,
                videoOriginal.OriginalFilename.GetFileName(),
                videoOriginal.Key,
                Path.Combine(
                    paths.DefaultOtherDestinationFolder,
                    video.Title.SanitizeFolderName(),
                    videoOriginal.OriginalFilename.GetFileName()
                )
            )
        );
        foreach (var (key, index) in expectedFiles.Select(x => x.Key).Distinct().Select((key, index) => (key, index)))
            originalBytes[key] = Enumerable.Repeat((byte)(index + 1), fileSize).ToArray();
        _ = container.Resolve<IHttpClientFactory>();
        container
            .Resolve<Mock<HttpMessageHandler>>()
            .SetupRequest(request => request.RequestUri!.AbsolutePath.StartsWith("/library/parts/"))
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    var path = request.RequestUri!.AbsolutePath;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(originalBytes[path]),
                    };
                }
            );
        var control = await arrangeContext
            .DownloadTaskOtherVideoFiles.AsTracking()
            .Include(x => x.Parent)
            .SingleAsync(CancellationToken);
        control.DownloadStatus = DownloadStatus.Paused;
        control.Parent!.DownloadStatus = DownloadStatus.Paused;
        control.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        control.DirectoryMeta.DestinationRootPath = paths.DefaultOtherDestinationFolder;
        arrangeContext.Entry(control).Property(nameof(DownloadTaskFileBase.DirectoryMeta)).IsModified = true;
        await arrangeContext.SaveChangesAsync(CancellationToken);
        byte[] controlBytes = [9, 8, 7];
        fileSystem.Directory.CreateDirectory(control.DownloadDirectory);
        await fileSystem.File.WriteAllBytesAsync(control.DownloadFilePath, controlBytes, CancellationToken);
        var controlSourcePath = control.DownloadFilePath;
        var controlDestinationPath = control.DestinationFilePath;
        var selections = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Movie,
                SelectionKind = null,
                MediaIds = movies.Select(x => x.Id).ToList(),
                PlexServerId = movies[0].PlexServerId,
                PlexLibraryId = movies[0].PlexLibraryId,
                Qualities = movieOriginals
                    .Select(x => new PlexMediaQualityDTO
                    {
                        MediaDataType = PlexMediaType.Movie,
                        MediaId = x.PlexMovieId,
                        DataId = x.Id,
                        VideoQuality = x.VideoQuality,
                    })
                    .ToList(),
            },
            new()
            {
                Type = PlexMediaType.TvShow,
                SelectionKind = null,
                MediaIds = [show.Id],
                PlexServerId = show.PlexServerId,
                PlexLibraryId = show.PlexLibraryId,
                Qualities = [],
            },
            new()
            {
                Type = PlexMediaType.MusicArtist,
                SelectionKind = null,
                MediaIds = [artist.Id],
                PlexServerId = artist.PlexServerId,
                PlexLibraryId = artist.PlexLibraryId,
                Qualities = [],
            },
            CreatePhotoSelection(
                PlexMediaType.PhotoAlbum,
                PhotoItemKind.Album,
                (photoAlbum.Id, photoAlbum.PlexServerId, photoAlbum.PlexLibraryId)
            ),
            new()
            {
                Type = PlexMediaType.OtherVideos,
                SelectionKind = null,
                MediaIds = [video.Id],
                PlexServerId = video.PlexServerId,
                PlexLibraryId = video.PlexLibraryId,
                Qualities = [],
            },
        };
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var response = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(new CreateDownloadTasksEndpointRequest { Request = new CreateDownloadTasksRequest(selections) });

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.Count.ShouldBe(0);
        response.Result.Value.ShouldNotBeNull();
        response.Result.Value.ShouldBe(
            new DownloadTaskCreationReportDTO
            {
                Movies = 3,
                TvShows = 1,
                Seasons = 1,
                Episodes = 1,
                PhotoFolders = 1,
                PhotoImages = 2,
                MusicArtists = 1,
                MusicAlbums = 1,
                MusicTracks = 1,
                OtherVideos = 1,
            }
        );
        response.Result.Value.Total.ShouldBe(13);
        await WaitForDatabaseConditionAsync(
            async () =>
            {
                using var pollContext = await factory.CreateAsync();
                var tasks = await pollContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
                var targets = tasks.Where(x => x.Id != control.ParentId).Flatten(x => x.Children).ToList();
                return targets.Count > expectedFiles.Count
                    && targets.All(x => x.DownloadStatus == DownloadStatus.Completed)
                    && expectedFiles.All(x => fileSystem.File.Exists(x.Destination));
            },
            maxRetries: 120,
            delayMs: 1000
        );
        using var finalContext = await factory.CreateAsync();
        var roots = await finalContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var nodes = roots.Where(x => x.Id != control.ParentId).Flatten(x => x.Children).ToList();
        nodes.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Completed);
        nodes.Select(x => x.Id).Distinct().Count().ShouldBe(nodes.Count);
        var photoFolder = nodes.Single(x => x.DownloadTaskType == DownloadTaskType.PhotoFolder);
        photoFolder.Children.Count.ShouldBe(2);
        photoFolder.Children.ShouldAllBe(x => x.DownloadTaskType == DownloadTaskType.PhotoAsset);
        photoFolder.Children.ShouldAllBe(x => x.ParentId == photoFolder.Id);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.Movie).ShouldBe(3);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.TvShow).ShouldBe(1);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.Season).ShouldBe(1);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.Episode).ShouldBe(1);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.MusicArtist).ShouldBe(1);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.MusicAlbum).ShouldBe(1);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.MusicTrack).ShouldBe(1);
        nodes.Count(x => x.DownloadTaskType == DownloadTaskType.OtherVideo).ShouldBe(1);
        var photoFolders = await finalContext
            .DownloadTaskPhotoFolders.Include(x => x.Files)
            .Where(x => x.PlexLibraryId == photoLibrary.Id)
            .ToListAsync(CancellationToken);
        photoFolders.Count.ShouldBe(1);
        photoFolders[0].Children.ShouldBeEmpty();
        photoFolders[0].Files.Count.ShouldBe(2);
        photoFolders[0].Files.ShouldAllBe(x => x.ParentId == photoFolders[0].Id);
        var files = new List<DownloadTaskFileBase>();
        files.AddRange(await finalContext.DownloadTaskMovieFile.ToListAsync(CancellationToken));
        files.AddRange(await finalContext.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken));
        files.AddRange(await finalContext.DownloadTaskMusicTrackFiles.ToListAsync(CancellationToken));
        files.AddRange(await finalContext.DownloadTaskPhotoImageFiles.ToListAsync(CancellationToken));
        files.AddRange(
            await finalContext.DownloadTaskOtherVideoFiles.Where(x => x.Id != control.Id).ToListAsync(CancellationToken)
        );
        files.Count.ShouldBe(expectedFiles.Count);
        files
            .Select(x =>
                (
                    x.DownloadTaskType,
                    x.PlexApiRatingKey,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.PlexLibraryId,
                    x.FileName,
                    x.FileLocationUrl,
                    x.DestinationFilePath
                )
            )
            .OrderBy(x => x.DownloadTaskType)
            .ThenBy(x => x.PlexApiPartId)
            .ShouldBe(expectedFiles.OrderBy(x => x.Type).ThenBy(x => x.PartId));
        files.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Completed);
        files.ShouldAllBe(x => x.DataReceived == fileSize && x.FileDataTransferred == fileSize);
        foreach (var file in files)
        {
            (await fileSystem.File.ReadAllBytesAsync(file.DestinationFilePath, CancellationToken)).ShouldBe(
                originalBytes[file.FileLocationUrl]
            );
            fileSystem.File.Exists(file.DownloadFilePath).ShouldBeFalse();
            fileSystem.File.Exists(file.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeFalse();
            fileSystem.Directory.Exists(file.DownloadDirectory).ShouldBeFalse();
            var logResult = await finalContext.GetDownloadTaskLogsAsync(file.ToKey(), null, null, CancellationToken);
            logResult.IsSuccess.ShouldBeTrue();
            logResult.Errors.Count.ShouldBe(0);
            logResult.Value.ShouldContain(x => x.Status == DownloadStatus.Queued);
            logResult.Value.ShouldContain(x => x.Status == DownloadStatus.Completed);
            logResult.Value.Where(x => x.LogLevel == NotificationLevel.Error).ShouldBeEmpty();
        }
        var photoFiles = files.OfType<DownloadTaskPhotoImageFile>().ToList();
        photoFiles.Count.ShouldBe(2);
        (
            await finalContext
                .DownloadTaskPhotoImageFileLogs.Select(x => x.DownloadTaskFileId)
                .ToListAsync(CancellationToken)
        )
            .Distinct()
            .Order()
            .ShouldBe(photoFiles.Select(x => x.Id).Order());
        var retainedControl = await finalContext.DownloadTaskOtherVideoFiles.SingleAsync(x => x.Id == control.Id);
        retainedControl.ParentId.ShouldBe(control.ParentId);
        retainedControl.DownloadStatus.ShouldBe(DownloadStatus.Paused);
        retainedControl.DownloadFilePath.ShouldBe(controlSourcePath);
        retainedControl.DestinationFilePath.ShouldBe(controlDestinationPath);
        (await fileSystem.File.ReadAllBytesAsync(controlSourcePath, CancellationToken)).ShouldBe(controlBytes);
        fileSystem.File.Exists(controlDestinationPath).ShouldBeFalse();
        downloadRequests.Count.ShouldBe(files.Count);
        downloadRequests
            .Select(x => new Uri(x.Url).AbsolutePath)
            .Order()
            .ShouldBe(files.Select(x => x.FileLocationUrl).Order());
    }

    [Test]
    public async Task ShouldCreateAndTransferDeduplicatedPhotoFiles_WhenAlbumAndDirectSelectionsOverlap()
    {
        // Arrange
        var expectedContent = new Dictionary<string, byte[]>();
        var downloaded = new ConcurrentBag<string>();
        var seed = new Seed(231156);
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexPhotoLibraryCount = 1;
                x.PhotoAlbumCount = 1;
                x.PhotoCount = 1;
                x.PhotoClipCount = 1;
                x.DownloadFileSizeInMb = 1;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
            config.MockDownloadServiceFactory = file =>
                configuration =>
                {
                    var downloader = MockDownloadService.SuccessFactory(file)(configuration);
                    var mock = Mock.Get(downloader);
                    mock.Setup(x =>
                            x.DownloadFileTaskAsync(
                                It.IsAny<string>(),
                                It.IsAny<string>(),
                                It.IsAny<CancellationToken>()
                            )
                        )
                        .Returns<string, string, CancellationToken>(
                            async (url, targetPath, cancellationToken) =>
                            {
                                var key = new Uri(url).AbsolutePath;
                                downloaded.Add(key);
                                await file.WriteAllBytesAsync(
                                    targetPath.RemoveReapTempSuffix(),
                                    expectedContent[key],
                                    cancellationToken
                                );
                                mock.Raise(
                                    x => x.DownloadFileCompleted += null,
                                    downloader,
                                    new AsyncCompletedEventArgs(null, false, downloader.Package)
                                );
                            }
                        );
                    return downloader;
                };
        });
        container.Resolve<IDownloadManagerSettings>().DownloadSegments = 1;
        var factory = container.Resolve<IReaparrDbContextFactory>();
        var fileSystem = container.Resolve<IFileSystem>();
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var album = await context.PlexPhotoAlbums.SingleAsync(x => x.PlexLibraryId == library.Id, CancellationToken);
        var assets = await context
            .PlexPhotoMediaData.Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        assets.Select(x => x.AssetKind).Order().ShouldBe([PhotoAssetKind.Image, PhotoAssetKind.VideoClip]);
        foreach (var asset in assets)
            expectedContent.Add(
                asset.Key,
                Enumerable.Repeat((byte)(asset.AssetKind == PhotoAssetKind.Image ? 1 : 2), 1024 * 1024).ToArray()
            );
        _ = container.Resolve<IHttpClientFactory>();
        container
            .Resolve<Mock<HttpMessageHandler>>()
            .SetupRequest(request => request.RequestUri!.AbsolutePath.StartsWith("/library/parts/"))
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(expectedContent[request.RequestUri!.AbsolutePath]),
                    }
            );
        var selection = CreatePhotoSelection(
            PlexMediaType.PhotoImage,
            PhotoItemKind.Asset,
            (assets[0].Id, assets[0].PlexServerId, assets[0].PlexLibraryId)
        );
        var albumSelection = CreatePhotoSelection(
            PlexMediaType.PhotoAlbum,
            PhotoItemKind.Album,
            (album.Id, album.PlexServerId, album.PlexLibraryId)
        );
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var preview = await client.POSTAsync<
            GetDownloadPreviewEndpoint,
            DownloadPreviewRequest,
            ResultDTO<DownloadPreviewContainerDTO>
        >(new DownloadPreviewRequest { DownloadMedias = [albumSelection, selection] });
        var create = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest([albumSelection, selection]),
            }
        );

        // Assert
        preview.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        preview.Result.IsSuccess.ShouldBeTrue();
        preview.Result.Errors.Count.ShouldBe(0);
        preview.Result.Value.ShouldNotBeNull().Previews.SelectMany(x => x.Qualities).ShouldBeEmpty();
        create.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        create.Result.IsSuccess.ShouldBeTrue();
        create.Result.Errors.Count.ShouldBe(0);
        create.Result.Value.ShouldBe(PhotoReport(folders: 1, images: assets.Count));

        await WaitForDatabaseConditionAsync(
            async () =>
            {
                using var pollContext = await factory.CreateAsync();
                return await pollContext.DownloadTaskPhotoFolders.AnyAsync(
                        x => x.PlexLibraryId == library.Id && x.DownloadStatus == DownloadStatus.Completed,
                        CancellationToken
                    )
                    && await pollContext.DownloadTaskPhotoImageFiles.CountAsync(
                        x => x.PlexLibraryId == library.Id && x.DownloadStatus == DownloadStatus.Completed,
                        CancellationToken
                    ) == assets.Count;
            },
            maxRetries: 120,
            delayMs: 250
        );

        using var finalContext = await factory.CreateAsync();
        var folders = await finalContext
            .DownloadTaskPhotoFolders.Include(x => x.Files)
            .Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(CancellationToken);
        folders.Count.ShouldBe(1);
        folders[0].ParentId.ShouldBeNull();
        folders[0].Children.ShouldBeEmpty();
        folders[0].Files.Count.ShouldBe(assets.Count);
        folders[0].DownloadRootPath.ShouldContain("Downloads");
        folders[0].DestinationRootPath.ShouldBe(container.PathProvider.DefaultPhotosDestinationFolder);

        var files = folders[0].Files.OrderBy(x => x.PlexApiPartId).ToList();
        folders[0].DownloadStatus.ShouldBe(DownloadStatus.Completed);
        files.Select(x => x.ParentId).ShouldAllBe(x => x == folders[0].Id);
        downloaded.Order().ShouldBe(expectedContent.Keys.Order());
        files
            .Select(x => (x.PlexApiPartId, x.AssetKind, x.FileLocationUrl, x.FileName))
            .ShouldBe(
                assets
                    .OrderBy(x => x.PlexApiPartId)
                    .Select(x => (x.PlexApiPartId, x.AssetKind, x.Key, x.OriginalFilename))
            );
        files.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Completed);
        files.ShouldAllBe(x =>
            x.DataTotal == 1024 * 1024 && x.DataReceived == x.DataTotal && x.FileDataTransferred == x.DataTotal
        );
        files.ShouldAllBe(x =>
            x.DirectoryMeta.DestinationRootPath == container.PathProvider.DefaultPhotosDestinationFolder
        );
        files.ShouldAllBe(x => x.DestinationFilePath.StartsWith(container.PathProvider.DefaultPhotosDestinationFolder));
        files.ShouldAllBe(x => !x.DestinationFilePath.Contains("/Photos/Photos", StringComparison.Ordinal));
        files.ShouldAllBe(x => fileSystem.File.Exists(x.DestinationFilePath));
        files.ShouldAllBe(x => !fileSystem.File.Exists(x.DownloadFilePath));
        files.ShouldAllBe(x => !fileSystem.File.Exists(x.DownloadFilePath.RemoveReapTempSuffix()));
        var logs = await finalContext.DownloadTaskPhotoImageFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        logs.Select(x => x.DownloadTaskFileId).Distinct().Order().ShouldBe(files.Select(x => x.Id).Order());
        logs.Where(x => x.LogLevel == NotificationLevel.Error || x.Status == DownloadStatus.MoveError).ShouldBeEmpty();
        foreach (var file in files)
        {
            (await fileSystem.File.ReadAllBytesAsync(file.DestinationFilePath, CancellationToken)).ShouldBe(
                expectedContent[file.FileLocationUrl]
            );
            logs.Where(x => x.DownloadTaskFileId == file.Id)
                .Select(x => x.Status)
                .Where(x =>
                    x is DownloadStatus.DownloadFinished or DownloadStatus.MoveFinished or DownloadStatus.Completed
                )
                .ShouldBe([DownloadStatus.DownloadFinished, DownloadStatus.MoveFinished, DownloadStatus.Completed]);
        }

        var folderDto = await client.GETAsync<
            GetDownloadTaskByGuidEndpoint,
            GetDownloadTaskByGuidRequest,
            ResultDTO<DownloadTaskDTO>
        >(new GetDownloadTaskByGuidRequest(DownloadTaskType.PhotoFolder) { DownloadTaskGuid = folders[0].Id });
        var fileDto = await client.GETAsync<
            GetDownloadTaskByGuidEndpoint,
            GetDownloadTaskByGuidRequest,
            ResultDTO<DownloadTaskDTO>
        >(new GetDownloadTaskByGuidRequest(DownloadTaskType.PhotoAsset) { DownloadTaskGuid = files[0].Id });
        folderDto.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        folderDto.Result.IsSuccess.ShouldBeTrue();
        folderDto.Result.Errors.Count.ShouldBe(0);
        folderDto.Result.Value.ShouldNotBeNull().Id.ShouldBe(folders[0].Id);
        fileDto.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        fileDto.Result.IsSuccess.ShouldBeTrue();
        fileDto.Result.Errors.Count.ShouldBe(0);
        fileDto.Result.Value.ShouldNotBeNull().Id.ShouldBe(files[0].Id);
        var token = await finalContext.PlexAccountServers.Select(x => x.AuthToken).SingleAsync(CancellationToken);
        System
            .Web.HttpUtility.ParseQueryString(new Uri(fileDto.Result.Value.DownloadUrl).Query)["X-Plex-Token"]
            .ShouldBe(token);
        var revoked = await finalContext
            .PlexAccountLibraries.Where(x => x.PlexLibraryId == library.Id)
            .ExecuteDeleteAsync(CancellationToken);
        revoked.ShouldBe(1);

        var detailUrl = $"{ApiRoutes.DownloadController}/detail/{files[0].Id}";
        using var detail = await client.GetAsync($"{detailUrl}?type=PhotoAsset", CancellationToken);
        detail.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = System.Text.Json.JsonDocument.Parse(await detail.Content.ReadAsStringAsync(CancellationToken));
        var task = body.RootElement.GetProperty("value");
        task.GetProperty("id").GetGuid().ShouldBe(files[0].Id);
        task.GetProperty("downloadTaskType").GetString().ShouldBe("PhotoAsset");
        task.GetProperty("downloadUrl").GetString().ShouldBeEmpty();
        foreach (var invalid in new[] { "PhotoImage", "13", "Movie,TvShow", "Movie&type=TvShow" })
        {
            using var rejected = await client.GetAsync($"{detailUrl}?type={invalid}", CancellationToken);
            rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
    }

    [Test]
    public async Task ShouldRejectSameDestinationCollisionsWithoutCreatingFoldersOrFiles()
    {
        // Arrange
        var seed = new Seed(231157);
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexPhotoLibraryCount = 1;
                x.PhotoCount = 2;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using (var arrangeContext = await factory.CreateAsync())
        {
            var photoLibraryId = await arrangeContext
                .PlexLibraries.Where(x => x.Type == PlexMediaType.PhotoAlbum)
                .Select(x => x.Id)
                .SingleAsync(CancellationToken);
            var files = await arrangeContext
                .PlexPhotoMediaData.AsTracking()
                .Where(x => x.PlexLibraryId == photoLibraryId)
                .OrderBy(x => x.Id)
                .ToListAsync(CancellationToken);
            files.Count.ShouldBe(2);
            arrangeContext.Entry(files[1]).Property(nameof(PlexPhotoMediaData.OriginalFilename)).CurrentValue = files[
                0
            ].OriginalFilename;
            await arrangeContext.SaveChangesAsync(CancellationToken);
        }
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var filesToSelect = await context
            .PlexPhotoMediaData.Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.PhotoImage,
            SelectionKind = PhotoItemKind.Asset,
            MediaIds = filesToSelect.Select(x => x.Id).ToList(),
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            Qualities = [],
        };
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var create = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(new CreateDownloadTasksEndpointRequest { Request = new CreateDownloadTasksRequest([selection]) });

        // Assert
        create.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        create.Result.IsSuccess.ShouldBeTrue();
        create.Result.Errors.Count.ShouldBe(0);
        create.Result.Value.ShouldBe(PhotoReport());
        using var finalContext = await factory.CreateAsync();
        (await finalContext.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
        (await finalContext.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldReuseCapturedRootForRepeatedSelection_ButSeparateDestinationContexts()
    {
        // Arrange
        var seed = new Seed(231158);
        string alternateDestination;
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexPhotoLibraryCount = 1;
                x.PhotoCount = 1;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
        });
        alternateDestination = Path.Combine(container.PathProvider.DefaultPhotosDestinationFolder, "alternate");
        var fileSystem = container.Resolve<IFileSystem>();
        fileSystem.Directory.CreateDirectory(alternateDestination);
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var originalLibraryTitle = library.Title;
        var file = await context.PlexPhotoMediaData.SingleAsync(x => x.PlexLibraryId == library.Id, CancellationToken);
        var selection = CreatePhotoSelection(
            PlexMediaType.PhotoImage,
            PhotoItemKind.Asset,
            (file.Id, file.PlexServerId, file.PlexLibraryId)
        );
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var first = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest(
                    [selection],
                    customDestinationFolderPath: container.PathProvider.DefaultPhotosDestinationFolder
                ),
            }
        );
        using (var changedContext = await factory.CreateAsync())
        {
            var changedLibrary = await changedContext
                .PlexLibraries.AsTracking()
                .SingleAsync(x => x.Id == library.Id, CancellationToken);
            changedLibrary.Title = "Renamed Photos";
            await changedContext.SaveChangesAsync(CancellationToken);
        }
        var repeated = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest(
                    [selection],
                    customDestinationFolderPath: container.PathProvider.DefaultPhotosDestinationFolder
                ),
            }
        );
        var alternate = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest(
                    [selection],
                    customDestinationFolderPath: alternateDestination
                ),
            }
        );

        // Assert
        first.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Result.IsSuccess.ShouldBeTrue();
        first.Result.Errors.Count.ShouldBe(0);
        first.Result.Value.ShouldBe(PhotoReport(folders: 1, images: 1));
        repeated.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        repeated.Result.IsSuccess.ShouldBeTrue();
        repeated.Result.Errors.Count.ShouldBe(0);
        repeated.Result.Value.ShouldBe(PhotoReport());
        alternate.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        alternate.Result.IsSuccess.ShouldBeTrue();
        alternate.Result.Errors.Count.ShouldBe(0);
        alternate.Result.Value.ShouldBe(PhotoReport(folders: 1, images: 1));

        using var finalContext = await factory.CreateAsync();
        var folders = await finalContext
            .DownloadTaskPhotoFolders.Include(x => x.Files)
            .Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.DestinationRootPath)
            .ToListAsync(CancellationToken);
        folders.Count.ShouldBe(2);
        folders.Select(x => x.ParentId).ShouldAllBe(x => x == null);
        folders.Select(x => x.Files.Count).ShouldBe([1, 1]);
        var defaultFolder = folders.Single(x =>
            x.DestinationRootPath == container.PathProvider.DefaultPhotosDestinationFolder
        );
        var alternateFolder = folders.Single(x => x.DestinationRootPath == alternateDestination);
        defaultFolder.Title.ShouldContain(originalLibraryTitle);
        alternateFolder.Title.ShouldContain("Renamed Photos");
        defaultFolder.Title.ShouldNotBe(alternateFolder.Title);
        folders
            .Select(x => x.DestinationRootPath)
            .Order()
            .ShouldBe(new[] { alternateDestination, container.PathProvider.DefaultPhotosDestinationFolder }.Order());
        folders.ShouldAllBe(folder =>
            folder.Files.All(folderFile =>
                folderFile.DirectoryMeta.PhotoFolder.StartsWith(folder.Title, StringComparison.Ordinal)
            )
        );
    }

    private static DownloadMediaDTO CreatePhotoSelection(
        PlexMediaType type,
        PhotoItemKind selectionKind,
        (int Id, int ServerId, int LibraryId) identity
    ) =>
        new()
        {
            Type = type,
            SelectionKind = selectionKind,
            MediaIds = [identity.Id],
            PlexServerId = identity.ServerId,
            PlexLibraryId = identity.LibraryId,
            Qualities = [],
        };

    private static DownloadTaskCreationReportDTO PhotoReport(int folders = 0, int images = 0) =>
        new()
        {
            Movies = 0,
            TvShows = 0,
            Seasons = 0,
            Episodes = 0,
            PhotoFolders = folders,
            PhotoImages = images,
            MusicArtists = 0,
            MusicAlbums = 0,
            MusicTracks = 0,
            OtherVideos = 0,
        };
}
