using System.Collections.Concurrent;
using System.Text.Json;
using Moq.Protected;
using PostHog;

namespace Reaparr.IntegrationTests;

public class CreateDownloadTasksEndpointPhotoSelectionIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldPreviewAndCreateRecursiveFolderSelectionThroughHttp()
    {
        var telemetryBodies = new ConcurrentQueue<string>();
        PostHogClient? telemetryClient = null;
        var buildInfo = new MockAppBuildInfo
        {
            TelemetryHost = "https://telemetry.example.test",
            TelemetryProjectToken = "phc_test",
        };
        using var container = await CreatePhotoContainerAsync(new Seed(231159), photoCount: 2, config =>
        {
            config.OverrideAppBuildInfo = buildInfo;
            config.OverrideServices = builder =>
            {
                var handler = new Mock<HttpMessageHandler>();
                handler
                    .Protected()
                    .Setup<Task<HttpResponseMessage>>(
                        "SendAsync",
                        ItExpr.IsAny<HttpRequestMessage>(),
                        ItExpr.IsAny<CancellationToken>()
                    )
                    .Returns(
                        async (HttpRequestMessage request, CancellationToken token) =>
                        {
                            telemetryBodies.Enqueue(await request.Content!.ReadAsStringAsync(token));
                            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
                        }
                    );
                var httpClient = new HttpClient(handler.Object);
                var factory = new Mock<IHttpClientFactory>();
                factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);
                telemetryClient = new PostHogClient(
                    new PostHogOptions
                    {
                        ProjectToken = buildInfo.TelemetryProjectToken,
                        HostUrl = new Uri(buildInfo.TelemetryHost),
                        EnableCompression = false,
                    },
                    httpClientFactory: factory.Object
                );
                builder.RegisterInstance(telemetryClient).As<IPostHogClient>();
            };
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var (media, selection) = await CreateRecursiveFolderSelectionAsync(context, library);
        await PauseServerAsync(container, library.PlexServerId);
        using var client = await CreateSignedInClientAsync(container);
        var destination = container.PathProvider.DefaultPhotosDestinationFolder;

        // Act
        var preview = await client.POSTAsync<
            GetDownloadPreviewEndpoint,
            DownloadPreviewRequest,
            ResultDTO<DownloadPreviewContainerDTO>
        >(new DownloadPreviewRequest { DownloadMedias = [selection], CustomDestinationFolderPath = destination });
        var create = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest([selection], customDestinationFolderPath: destination),
            }
        );

        // Assert
        preview.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        preview.Result.IsSuccess.ShouldBeTrue();
        preview.Result.Value.ShouldNotBeNull();
        var previewRoot = preview.Result.Value.Previews.Single();
        previewRoot.Children.Count.ShouldBe(1);
        previewRoot.Children.Single().Children.Count.ShouldBe(2);
        preview.Result.Value.TotalSize.ShouldBe(media.Sum(x => x.Size));
        create.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        create.Result.IsSuccess.ShouldBeTrue();
        create.Result.Value.ShouldBe(PhotoReport(folders: 3, images: 2));
        await telemetryClient!.FlushAsync();
        var nativeEvents = new List<JsonElement>();
        foreach (var body in telemetryBodies)
        {
            using var document = JsonDocument.Parse(body);
            nativeEvents.AddRange(
                document.RootElement.GetProperty("batch").EnumerateArray().Select(item => item.Clone())
            );
        }
        var previewEvents = nativeEvents
            .Where(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.DownloadPreviewFinished))
            .ToArray();
        previewEvents.Length.ShouldBe(1);
        var previewProperties = previewEvents.Single().GetProperty("properties");
        previewProperties
            .GetProperty(TelemetryProperty.Outcome)
            .GetString()
            .ShouldBe(nameof(TelemetryOutcome.Succeeded));
        previewProperties
            .GetProperty(TelemetryProperty.Downloads.SelectedCount)
            .GetInt32()
            .ShouldBe(selection.MediaIds.Count);
        previewProperties.GetProperty(TelemetryProperty.Downloads.SelectionCount).GetInt32().ShouldBe(1);
        previewProperties
            .GetProperty(TelemetryProperty.Downloads.SelectedMediaTypes)
            .EnumerateArray()
            .Select(item => item.GetString())
            .ShouldBe([nameof(PlexMediaType.PhotoImage)]);
        previewProperties
            .GetProperty(TelemetryProperty.Downloads.CustomDestinationFolderPath)
            .GetString()
            .ShouldBe(destination);
        previewProperties.GetProperty(TelemetryProperty.Downloads.PreviewCount).GetInt32().ShouldBe(1);
        previewProperties
            .GetProperty(TelemetryProperty.Downloads.PreviewTotalSize)
            .GetInt64()
            .ShouldBe(media.Sum(x => x.Size));
        previewProperties.GetProperty(TelemetryProperty.Downloads.PreviewTotalChildren).GetInt32().ShouldBe(2);
        var previewReport = previewProperties.GetProperty(TelemetryProperty.Downloads.Report).EnumerateArray().Single();
        previewReport.GetProperty(TelemetryProperty.Downloads.ReportId).GetInt32().ShouldBe(library.Id);
        previewReport.GetProperty(TelemetryProperty.Downloads.ReportTitle).GetString().ShouldBe(previewRoot.Title);
        previewReport.GetProperty(TelemetryProperty.Downloads.ReportSize).GetInt64().ShouldBe(media.Sum(x => x.Size));
        previewReport.GetProperty(TelemetryProperty.Downloads.ReportChildCount).GetInt32().ShouldBe(2);
        previewReport
            .GetProperty(TelemetryProperty.Downloads.ReportMediaType)
            .GetString()
            .ShouldBe(nameof(PlexMediaType.PhotoAlbum));
        var creationEvents = nativeEvents
            .Where(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.DownloadCreationProcessed))
            .ToArray();
        creationEvents.Length.ShouldBe(1);
        var creationProperties = creationEvents.Single().GetProperty("properties");
        creationProperties
            .GetProperty(TelemetryProperty.Outcome)
            .GetString()
            .ShouldBe(nameof(TelemetryOutcome.Succeeded));
        creationProperties
            .GetProperty(TelemetryProperty.Downloads.SelectedCount)
            .GetInt32()
            .ShouldBe(selection.MediaIds.Count);
        creationProperties.GetProperty(TelemetryProperty.Downloads.SelectionCount).GetInt32().ShouldBe(1);
        creationProperties
            .GetProperty(TelemetryProperty.Downloads.SelectedMediaTypes)
            .EnumerateArray()
            .Select(item => item.GetString())
            .ShouldBe([nameof(PlexMediaType.PhotoImage)]);
        creationProperties.GetProperty(TelemetryProperty.Downloads.CreatedTotal).GetInt32().ShouldBe(5);
        var createdReport = creationProperties.GetProperty(TelemetryProperty.Downloads.CreatedReport);
        createdReport.GetProperty(TelemetryProperty.Downloads.Movies).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.TvShows).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.Seasons).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.Episodes).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.PhotoFolders).GetInt32().ShouldBe(3);
        createdReport.GetProperty(TelemetryProperty.Downloads.PhotoImages).GetInt32().ShouldBe(2);
        createdReport.GetProperty(TelemetryProperty.Downloads.MusicArtists).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.MusicAlbums).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.MusicTracks).GetInt32().ShouldBe(0);
        createdReport.GetProperty(TelemetryProperty.Downloads.OtherVideos).GetInt32().ShouldBe(0);
        using var finalContext = await factory.CreateAsync();
        var server = await context.PlexServers.SingleAsync(x => x.Id == library.PlexServerId, CancellationToken);
        var expectedRootName =
            $"{server.Name.SanitizeFolderName()} - {library.Title.SanitizeFolderName()}".SanitizeFolderName();
        var expectedDownloadRoot = container.PathProvider.DefaultDownloadsDestinationFolder;
        var folders = await finalContext
            .DownloadTaskPhotoFolders.Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.RelativePath)
            .ToListAsync(CancellationToken);
        folders.Count.ShouldBe(3);
        folders.ShouldAllBe(x =>
            x.PlexServerId == library.PlexServerId
            && x.PlexLibraryId == library.Id
            && x.DownloadStatus == DownloadStatus.Queued
            && x.DownloadRootPath == expectedDownloadRoot
            && x.DestinationRootPath == destination
        );
        var taskNodes = (
            await finalContext.GetAllDownloadTasksByServerAsync(
                library.PlexServerId,
                cancellationToken: CancellationToken
            )
        )
            .Where(x => x.PlexLibraryId == library.Id && x.DownloadTaskType == DownloadTaskType.PhotoFolder)
            .Flatten(x => x.Children)
            .ToDictionary(x => x.Id);

        var rootFolder = folders.Single(x => x.ParentId is null);
        (rootFolder.RelativePath, rootFolder.Title, taskNodes[rootFolder.Id].DataTotal).ShouldBe(
            (string.Empty, expectedRootName, media.Sum(x => x.Size))
        );
        var tripsFolder = folders.Single(x => x.RelativePath == "Trips");
        (tripsFolder.ParentId, tripsFolder.Title, taskNodes[tripsFolder.Id].DataTotal).ShouldBe(
            (rootFolder.Id, "Trips", media.Sum(x => x.Size))
        );
        var dayFolder = folders.Single(x => x.RelativePath == "Trips/Day 1");
        (dayFolder.ParentId, dayFolder.Title, taskNodes[dayFolder.Id].DataTotal).ShouldBe(
            (tripsFolder.Id, "Day 1", media[1].Size)
        );
        var files = await finalContext
            .DownloadTaskPhotoImageFiles.Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.PlexApiPartId)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(2);
        files
            .Select(x => (x.PlexApiRatingKey, x.PlexApiMediaId, x.PlexApiPartId, x.AssetKind, x.DataTotal))
            .ShouldBe(
                media
                    .OrderBy(x => x.PlexApiPartId)
                    .Select(x => (x.PlexApiRatingKey, x.PlexApiMediaId, x.PlexApiPartId, x.AssetKind, x.Size))
                    .ToArray()
            );
        foreach (var file in files)
        {
            var source = media.Single(x => x.PlexApiPartId == file.PlexApiPartId);
            file.ParentId.ShouldBe(source.Id == media[0].Id ? tripsFolder.Id : dayFolder.Id);
            file.FileName.ShouldBe(source.OriginalFilename);
            file.FileLocationUrl.ShouldBe(source.Key);
            file.HashId.ShouldBeNull();
            file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
            file.DataReceived.ShouldBe(0);
            file.DirectoryMeta.DownloadRootPath.ShouldBe(expectedDownloadRoot);
            file.DirectoryMeta.DestinationRootPath.ShouldBe(destination);
            file.DestinationFolderPathId.ShouldBeNull();
        }
    }

    [Test]
    public async Task ShouldReturnSuccessfulEmptyPreviewForEmptyFolderThroughHttp()
    {
        // Arrange
        using var container = await CreatePhotoContainerAsync(new Seed(231160), photoCount: 1);
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var selection = await CreateEmptyFolderSelectionAsync(context, library);
        using var client = await CreateSignedInClientAsync(container);

        // Act
        var preview = await client.POSTAsync<
            GetDownloadPreviewEndpoint,
            DownloadPreviewRequest,
            ResultDTO<DownloadPreviewContainerDTO>
        >(new DownloadPreviewRequest { DownloadMedias = [selection] });

        // Assert
        preview.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        preview.Result.IsSuccess.ShouldBeTrue();
        preview.Result.Value.ShouldNotBeNull();
        preview.Result.Value.Previews.ShouldBeEmpty();
        preview.Result.Value.TotalSize.ShouldBe(0);
        using var emptyContext = await factory.CreateAsync();
        (await emptyContext.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldPreviewAndCreateSameAssetForNewDestinationAfterItWasQueued()
    {
        // Arrange
        using var container = await CreatePhotoContainerAsync(new Seed(231161), photoCount: 1);
        var factory = container.Resolve<IReaparrDbContextFactory>();
        var (destinationA, destinationB) = CreateDestinations(container);
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var file = await context.PlexPhotoMediaData.SingleAsync(x => x.PlexLibraryId == library.Id, CancellationToken);
        var selection = CreateAssetSelection(library, file);
        using var client = await CreateSignedInClientAsync(container);
        var first = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest([selection], customDestinationFolderPath: destinationA),
            }
        );

        // Act
        var preview = await client.POSTAsync<
            GetDownloadPreviewEndpoint,
            DownloadPreviewRequest,
            ResultDTO<DownloadPreviewContainerDTO>
        >(new DownloadPreviewRequest { DownloadMedias = [selection], CustomDestinationFolderPath = destinationB });
        var second = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest([selection], customDestinationFolderPath: destinationB),
            }
        );
        var repeatedA = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest([selection], customDestinationFolderPath: destinationA),
            }
        );

        // Assert
        first.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Result.IsSuccess.ShouldBeTrue();
        first.Result.Value.ShouldBe(PhotoReport(folders: 1, images: 1));
        preview.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        preview.Result.IsSuccess.ShouldBeTrue();
        preview.Result.Value.ShouldNotBeNull().Previews.ShouldNotBeEmpty();
        second.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Result.IsSuccess.ShouldBeTrue();
        second.Result.Value.ShouldBe(PhotoReport(folders: 1, images: 1));
        repeatedA.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        repeatedA.Result.IsSuccess.ShouldBeTrue();
        repeatedA.Result.Value.ShouldBe(PhotoReport());
        await AssertDestinationRootsAsync(factory, library.Id, destinationA, destinationB);
    }

    [Test]
    [Arguments(DownloadStatus.Completed, false)]
    [Arguments(DownloadStatus.Paused, false)]
    [Arguments(DownloadStatus.Completed, true)]
    [Arguments(DownloadStatus.Paused, true)]
    [Arguments(DownloadStatus.MovePaused, true)]
    [Arguments(DownloadStatus.Stopped, true)]
    public async Task ShouldRespectSharedPhotoOwnership_WhenDeletingDestinations(DownloadStatus status, bool deleteBoth)
    {
        using var container = await CreatePhotoContainerAsync(new Seed(231162), photoCount: 1);
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var context = await factory.CreateAsync();
        var library = await context.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var media = await context.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var selection = CreateAssetSelection(library, media);
        var (destinationA, destinationB) = CreateDestinations(container);
        await PauseServerAsync(container, library.PlexServerId);
        using var client = await CreateSignedInClientAsync(container);
        var first = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest(
                    [selection with { KeepCompletedInDownloadFolder = true }],
                    customDestinationFolderPath: destinationA
                ),
            }
        );
        first.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Result.Value.ShouldBe(PhotoReport(folders: 1, images: 1));
        var owner = await context.DownloadTaskPhotoImageFiles.AsTracking().SingleAsync(CancellationToken);
        owner.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBeTrue();
        owner.DirectoryMeta.DestinationRootPath.ShouldBe(destinationA);
        owner.DownloadStatus = status;
        owner.DataReceived = status switch
        {
            DownloadStatus.Completed or DownloadStatus.MovePaused => owner.DataTotal,
            DownloadStatus.Stopped => 0,
            _ => 2,
        };
        await context.SaveChangesAsync(CancellationToken);
        var fileSystem = container.Resolve<IFileSystem>();
        fileSystem.Directory.CreateDirectory(owner.DownloadDirectory);
        var plain = owner.DownloadFilePath.RemoveReapTempSuffix();
        var retained = status == DownloadStatus.Paused ? owner.DownloadFilePath : plain;
        var debris = status == DownloadStatus.Paused ? plain : owner.DownloadFilePath;
        byte[] content = [31, 47];
        await fileSystem.File.WriteAllBytesAsync(retained, content, CancellationToken);
        await fileSystem.File.WriteAllBytesAsync(debris, [59], CancellationToken);
        var second = await client.POSTAsync<
            CreateDownloadTasksEndpoint,
            CreateDownloadTasksEndpointRequest,
            ResultDTO<DownloadTaskCreationReportDTO>
        >(
            new CreateDownloadTasksEndpointRequest
            {
                Request = new CreateDownloadTasksRequest([selection], customDestinationFolderPath: destinationB),
            }
        );
        second.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Result.Value.ShouldBe(PhotoReport(folders: 1, images: 1));
        var target = await context.DownloadTaskPhotoImageFiles.SingleAsync(x => x.Id != owner.Id, CancellationToken);
        target.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        target.DirectoryMeta.DestinationRootPath.ShouldBe(destinationB);
        target.DownloadFilePath.ShouldBe(owner.DownloadFilePath);
        Guid[] selected = [target.Id];
        if (deleteBoth)
        {
            selected = [owner.Id, target.ParentId];
            if (status is DownloadStatus.MovePaused or DownloadStatus.Stopped)
            {
                (
                    await context
                        .DownloadTaskPhotoImageFiles.Where(x => x.Id == target.Id)
                        .ExecuteUpdateAsync(x => x.SetProperty(y => y.DownloadStatus, status), CancellationToken)
                ).ShouldBe(1);
                selected = [owner.Id, target.Id];
            }
        }
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(selected),
        };

        using var response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        using var after = await factory.CreateAsync();
        // The extra file was never written by the unstarted repeat. Only a selected transfer owns its partial.
        if (deleteBoth && status == DownloadStatus.MovePaused)
            fileSystem.File.Exists(debris).ShouldBeFalse();
        else
            (await fileSystem.File.ReadAllBytesAsync(debris, CancellationToken)).ShouldBe(new byte[] { 59 });
        if (deleteBoth)
        {
            (await after.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(0);
            (await after.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
            if (status == DownloadStatus.Paused)
                fileSystem.File.Exists(retained).ShouldBeFalse();
            else
                (await fileSystem.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
            return;
        }
        var remaining = await after.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        (remaining.ToKey(), remaining.ParentId, remaining.DownloadStatus, remaining.DataReceived).ShouldBe(
            (owner.ToKey(), owner.ParentId, status, owner.DataReceived)
        );
        (await after.DownloadTaskPhotoFolders.SingleAsync(CancellationToken)).Id.ShouldBe(owner.ParentId);
        (await fileSystem.File.ReadAllBytesAsync(retained, CancellationToken)).ShouldBe(content);

        if (status == DownloadStatus.Paused)
        {
            using var last = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
            {
                Content = JsonContent.Create(new[] { owner.ParentId }),
            };
            using var lastResponse = await client.SendAsync(last, CancellationToken);
            lastResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await after.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(0);
            (await after.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
            fileSystem.File.Exists(retained).ShouldBeFalse();
        }
    }

    [Test]
    public async Task ShouldKeepPhotoProgressAndAllowRetry_WhenPartialDeletionFails()
    {
        var file = new Mock<IFile>();
        using var container = await CreateContainer(231163, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexPhotoLibraryCount = 1;
                options.PhotoFolderDownloadTasksCount = 1;
                options.PhotoImageDownloadTasksCount = 1;
            };
            config.OverrideServices = builder => builder.RegisterInstance(file.Object).As<IFile>();
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var context = await factory.CreateAsync();
        var photo = await context.DownloadTaskPhotoImageFiles.AsTracking().SingleAsync(CancellationToken);
        await PauseServerAsync(container, photo.PlexServerId);
        photo.DownloadStatus = DownloadStatus.Paused;
        photo.DataReceived = 3;
        photo.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
        context.Entry(photo).State = EntityState.Modified;
        await context.SaveChangesAsync(CancellationToken);
        var fs = container.Resolve<IFileSystem>();
        var path = photo.DownloadFilePath;
        fs.Directory.CreateDirectory(photo.DownloadDirectory);
        byte[] bytes = [7, 9, 11];
        await fs.File.WriteAllBytesAsync(path, bytes, CancellationToken);
        file.Setup(x => x.Exists(path)).Returns(() => fs.File.Exists(path));
        file.Setup(x => x.Delete(path)).Throws(new IOException("Photo is locked"));
        using var client = await CreateSignedInClientAsync(container);
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(new[] { photo.Id }),
        };

        using var failed = await client.SendAsync(request, CancellationToken);

        failed.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var failure = await failed.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
        failure.ShouldNotBeNull();
        failure.IsSuccess.ShouldBeFalse();
        failure.Errors.Count.ShouldBe(2);
        using var after = await factory.CreateAsync();
        var retained = await after.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        (retained.ToKey(), retained.DownloadStatus, retained.DataReceived).ShouldBe(
            (photo.ToKey(), DownloadStatus.Paused, 3L)
        );
        (await fs.File.ReadAllBytesAsync(path, CancellationToken)).ShouldBe(bytes);
        file.Setup(x => x.Delete(path)).Callback(() => fs.File.Delete(path));
        using var retry = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(new[] { photo.Id }),
        };
        using var succeeded = await client.SendAsync(retry, CancellationToken);
        succeeded.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await after.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
        fs.File.Exists(path).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldResetOnlyRemovedPartial_WhenSecondPhotoDeleteFails()
    {
        var file = new Mock<IFile>();
        using var container = await CreateContainer(231164, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexPhotoLibraryCount = 1;
                options.PhotoFolderDownloadTasksCount = 1;
                options.PhotoImageDownloadTasksCount = 3;
            };
            config.OverrideServices = builder => builder.RegisterInstance(file.Object).As<IFile>();
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var context = await factory.CreateAsync();
        var photos = await context.DownloadTaskPhotoImageFiles.AsTracking().ToListAsync(CancellationToken);
        var folderId = photos.Select(x => x.ParentId).Distinct().Single();
        await PauseServerAsync(container, photos[0].PlexServerId);
        var fs = container.Resolve<IFileSystem>();
        byte[] bytes = [7, 9, 11];
        var attempted = new List<string>();
        foreach (var photo in photos)
        {
            photo.DownloadStatus = DownloadStatus.Paused;
            photo.DataReceived = bytes.Length;
            photo.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
            context.Entry(photo).State = EntityState.Modified;
            var path = photo.DownloadFilePath;
            fs.Directory.CreateDirectory(photo.DownloadDirectory);
            await fs.File.WriteAllBytesAsync(path, bytes, CancellationToken);
            file.Setup(x => x.Exists(path)).Returns(() => fs.File.Exists(path));
            file.Setup(x => x.Delete(path))
                .Callback(() =>
                {
                    attempted.Add(path);
                    if (attempted.Count == 2)
                        throw new IOException("Second photo is locked");
                    fs.File.Delete(path);
                });
        }
        await context.SaveChangesAsync(CancellationToken);
        using var client = await CreateSignedInClientAsync(container);
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(new[] { folderId }),
        };

        using var response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var result = await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(2);
        attempted.Count.ShouldBe(2);
        using var after = await factory.CreateAsync();
        (await after.DownloadTaskPhotoFolders.SingleAsync(CancellationToken)).Id.ShouldBe(folderId);
        var remaining = await after.DownloadTaskPhotoImageFiles.ToDictionaryAsync(x => x.Id, CancellationToken);
        remaining.Keys.Order().ShouldBe(photos.Select(x => x.Id).Order());
        var removedId = photos.Single(x => x.DownloadFilePath == attempted[0]).Id;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var reset = container
            .MockDownloadHubService.DownloadPatchList.GetConsumingEnumerable(deadline.Token)
            .SelectMany(x => x.Upserts)
            .First(x => x.Id == removedId && x.Status == DownloadStatus.Stopped);
        (reset.ParentId, reset.DataReceived, reset.Percentage).ShouldBe((folderId, 0L, 0m));
        foreach (var photo in photos)
        {
            var row = remaining[photo.Id];
            row.ParentId.ShouldBe(folderId);
            if (photo.DownloadFilePath == attempted[0])
            {
                (row.DownloadStatus, row.DataReceived).ShouldBe((DownloadStatus.Stopped, 0L));
                fs.File.Exists(photo.DownloadFilePath).ShouldBeFalse();
            }
            else
            {
                (row.DownloadStatus, row.DataReceived).ShouldBe((DownloadStatus.Paused, 3L));
                (await fs.File.ReadAllBytesAsync(photo.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
            }
        }
    }

    private static (string First, string Second) CreateDestinations(BaseContainer container)
    {
        var fileSystem = container.Resolve<IFileSystem>();
        var first = Path.Combine(container.PathProvider.DefaultPhotosDestinationFolder, "destination-a");
        var second = Path.Combine(container.PathProvider.DefaultPhotosDestinationFolder, "destination-b");
        fileSystem.Directory.CreateDirectory(first);
        fileSystem.Directory.CreateDirectory(second);
        return (first, second);
    }

    private static async Task<HttpClient> CreateSignedInClientAsync(BaseContainer container)
    {
        var client = container.GetApiClient();
        await client.SignIn();
        return client;
    }

    private async Task PauseServerAsync(BaseContainer container, int serverId)
    {
        using var context = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        await context
            .PlexServers.Where(x => x.Id == serverId)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsDownloadsPausedByUser, true), CancellationToken);
    }

    private Task<BaseContainer> CreatePhotoContainerAsync(
        Seed seed,
        int photoCount,
        Action<UnitTestDataConfig>? overrides = null
    ) => CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexPhotoLibraryCount = 1;
                x.PhotoCount = photoCount;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(seed);
            overrides?.Invoke(config);
        });

    private async Task<(
        List<PlexPhotoMediaData> Media,
        DownloadMediaDTO Selection
    )> CreateRecursiveFolderSelectionAsync(IReaparrDbContext context, PlexLibrary library)
    {
        var root = await context.PlexPhotoFolders.SingleAsync(
            x => x.PlexLibraryId == library.Id && x.ParentId == null,
            CancellationToken
        );
        var media = await context
            .PlexPhotoMediaData.AsTracking()
            .Where(x => x.PlexLibraryId == library.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var child = new PlexPhotoFolder
        {
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            ParentId = root.Id,
            RelativePath = "Trips",
            Title = "Trips",
        };
        context.PlexPhotoFolders.Add(child);
        await context.SaveChangesAsync(CancellationToken);
        var grandchild = new PlexPhotoFolder
        {
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            ParentId = child.Id,
            RelativePath = "Trips/Day 1",
            Title = "Day 1",
        };
        context.PlexPhotoFolders.Add(grandchild);
        await context.SaveChangesAsync(CancellationToken);
        media[0].PlexPhotoFolderId = child.Id;
        media[1].PlexPhotoFolderId = grandchild.Id;
        await context.SaveChangesAsync(CancellationToken);
        return (
            media,
            new DownloadMediaDTO
            {
                Type = PlexMediaType.PhotoImage,
                SelectionKind = PhotoItemKind.Folder,
                MediaIds = [child.Id],
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Qualities = [],
            }
        );
    }

    private async Task<DownloadMediaDTO> CreateEmptyFolderSelectionAsync(IReaparrDbContext context, PlexLibrary library)
    {
        var root = await context.PlexPhotoFolders.SingleAsync(
            x => x.PlexLibraryId == library.Id && x.ParentId == null,
            CancellationToken
        );
        var empty = new PlexPhotoFolder
        {
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            ParentId = root.Id,
            RelativePath = "Empty",
            Title = "Empty",
        };
        context.PlexPhotoFolders.Add(empty);
        await context.SaveChangesAsync(CancellationToken);
        return new DownloadMediaDTO
        {
            Type = PlexMediaType.PhotoImage,
            SelectionKind = PhotoItemKind.Folder,
            MediaIds = [empty.Id],
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            Qualities = [],
        };
    }

    private static DownloadMediaDTO CreateAssetSelection(PlexLibrary library, PlexPhotoMediaData file) =>
        new()
        {
            Type = PlexMediaType.PhotoImage,
            SelectionKind = PhotoItemKind.Asset,
            MediaIds = [file.Id],
            PlexServerId = library.PlexServerId,
            PlexLibraryId = library.Id,
            Qualities = [],
        };

    private async Task AssertDestinationRootsAsync(
        IReaparrDbContextFactory factory,
        int libraryId,
        string destinationA,
        string destinationB
    )
    {
        using var finalContext = await factory.CreateAsync();
        var folders = await finalContext
            .DownloadTaskPhotoFolders.Where(x => x.PlexLibraryId == libraryId)
            .ToListAsync(CancellationToken);
        folders.Select(x => x.DestinationRootPath).Order().ShouldBe(new[] { destinationA, destinationB }.Order());
    }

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
