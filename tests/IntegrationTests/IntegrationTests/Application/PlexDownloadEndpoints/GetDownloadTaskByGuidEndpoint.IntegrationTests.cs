namespace Reaparr.IntegrationTests;

public class GetDownloadTaskByGuidEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReturnFileDetailsButOnlyIncludeTheDirectUrlWithServerAccess(bool hasAccess)
    {
        // Arrange
        using var container = await CreateContainer(62335, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerConnectionPerServerCount = 1;
                options.PlexAccountCount = hasAccess ? 1 : 0;
                options.MovieDownloadTasksCount = 1;
            };
        });
        using var db = container.DbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Paused)).ShouldBe(1);
        var connection = await db
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .SingleAsync(CancellationToken);
        (connection.PlexServerId, connection.IsOnline).ShouldBe((file.PlexServerId, true));
        var access = await db.PlexAccountServers.SingleOrDefaultAsync(CancellationToken);
        (access is not null).ShouldBe(hasAccess);
        var expectedUrl = hasAccess
            ? $"{connection.Url}{file.FileLocationUrl}?X-Plex-Token={access!.AuthToken}"
            : string.Empty;
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        using var response = await client.GetAsync(
            $"{ApiRoutes.DownloadController}/detail/{file.Id}?type=MovieData",
            CancellationToken
        );

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Deserialize<DownloadTaskDTO>();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var detail = result.Value.ShouldNotBeNull();
        detail.Origin.ShouldBe(new DownloadTaskOriginDTO(null, null));
        (detail.Id, detail.ParentId, detail.DownloadTaskType, detail.Status).ShouldBe(
            (file.Id, file.ParentId, DownloadTaskType.MovieData, DownloadStatus.Paused)
        );
        (detail.FileName, detail.FileLocationUrl, detail.DownloadUrl).ShouldBe(
            (file.FileName, file.FileLocationUrl, expectedUrl)
        );
        detail.Children.ShouldBeEmpty();
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var stored = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (stored.Id, stored.FileLocationUrl, stored.DownloadStatus).ShouldBe(
            (file.Id, file.FileLocationUrl, DownloadStatus.Paused)
        );
        (await after.DownloadTaskMovieFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldResolveTheStoredIntegrationOnEachOpeningIncludingAfterRename()
    {
        using var container = await CreateContainer(62341, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.RadarrIntegrationCount = 2;
                options.SonarrIntegrationCount = 1;
                options.MovieDownloadTasksCount = 2;
                options.TvShowDownloadTasksCount = 1;
                options.TvShowSeasonDownloadTasksCount = 1;
                options.TvShowEpisodeDownloadTasksCount = 1;
            };
        });
        using var db = container.DbContext;
        var radarr = await db.RadarrIntegrations.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var sonarr = await db.SonarrIntegrations.SingleAsync(CancellationToken);
        var movies = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        for (var i = 0; i < 2; i++)
        {
            movies[i].RadarrIntegrationId = radarr[i].Id;
            movies[i].Children.Single().RadarrIntegrationId = radarr[i].Id;
        }
        var episode = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        episode.SonarrIntegrationId = sonarr.Id;
        await db.SaveChangesAsync(CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();

        async Task AssertOrigin(Guid id, IntegrationType type, string name)
        {
            using var response = await client.GetAsync(
                $"{ApiRoutes.DownloadController}/detail/{id}",
                CancellationToken
            );
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var result = await response.Deserialize<DownloadTaskDTO>();
            (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
            var detail = result.Value.ShouldNotBeNull();
            detail.Id.ShouldBe(id);
            detail.Origin.ShouldBe(new DownloadTaskOriginDTO(type, name));
        }

        await AssertOrigin(movies[0].Id, IntegrationType.Radarr, radarr[0].DisplayName);
        await AssertOrigin(movies[1].Id, IntegrationType.Radarr, radarr[1].DisplayName);
        await AssertOrigin(episode.Id, IntegrationType.Sonarr, sonarr.DisplayName);
        radarr[0].DisplayName = "Local Dev Radarr";
        await db.SaveChangesAsync(CancellationToken);
        await AssertOrigin(movies[0].Id, IntegrationType.Radarr, "Local Dev Radarr");
        await AssertOrigin(movies[0].Children.Single().Id, IntegrationType.Radarr, "Local Dev Radarr");
    }

    [Test]
    public async Task ShouldExposeDisabledPhotoSubtreeOnlyUntilServerDeletionIsPending()
    {
        using var container = await CreateContainer(62339, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexPhotoLibraryCount = 1;
                options.PhotoFolderDownloadTasksCount = 2;
                options.PhotoImageDownloadTasksCount = 1;
                options.PlexAccountCount = 1;
            };
        });
        using var db = container.DbContext;
        var server = await db.PlexServers.AsTracking().SingleAsync(CancellationToken);
        var library = await db.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        var roots = await db
            .DownloadTaskPhotoFolders.AsTracking()
            .Include(x => x.Files)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var root = roots[0];
        var child = FakeData.GetDownloadTaskPhotoFolder(new Seed(62340)).Generate();
        child.Parent = root;
        child.ParentId = root.Id;
        child.RelativePath = "nested";
        new[] { child }.SetRelationshipIds(server.Id, library.Id);
        db.DownloadTaskPhotoFolders.Add(child);
        var file = child.Files.Single();
        child.DownloadStatus = file.DownloadStatus = DownloadStatus.Paused;
        foreach (var folder in roots)
            folder.DownloadStatus = folder.Files.Single().DownloadStatus = DownloadStatus.Paused;
        server.IsEnabled = library.IsEnabled = false;
        await db.SaveChangesAsync(CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        var folderRoute = $"{ApiRoutes.DownloadController}/detail/{child.Id}";
        var fileRoute = $"{ApiRoutes.DownloadController}/detail/{file.Id}?type=PhotoAsset";

        using var folderResponse = await client.GetAsync(folderRoute, CancellationToken);
        folderResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await folderResponse.Deserialize<DownloadTaskDTO>();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var nested = result.Value.ShouldNotBeNull();
        (nested.Id, nested.ParentId, nested.DownloadTaskType, nested.Status).ShouldBe(
            (child.Id, root.Id, DownloadTaskType.PhotoFolder, DownloadStatus.Paused)
        );
        using var fileResponse = await client.GetAsync(fileRoute, CancellationToken);
        fileResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var asset = await fileResponse.Deserialize<DownloadTaskDTO>();
        (asset.IsSuccess, asset.Errors.Count).ShouldBe((true, 0));
        foreach (var leaf in new[] { nested.Children.Single(), asset.Value.ShouldNotBeNull() })
        {
            (leaf.Id, leaf.ParentId, leaf.DownloadTaskType, leaf.Status).ShouldBe(
                (file.Id, child.Id, DownloadTaskType.PhotoAsset, DownloadStatus.Paused)
            );
            leaf.Children.ShouldBeEmpty();
            leaf.DownloadUrl.ShouldBeEmpty();
        }

        server.DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        foreach (var (id, route) in new[] { (child.Id, folderRoute), (file.Id, fileRoute) })
        {
            using var response = await client.GetAsync(route, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var error = await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
            error.ShouldNotBeNull().Errors.Single().Message.ShouldContain(id.ToString());
            error.IsSuccess.ShouldBeFalse();
        }
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var folders = await after.DownloadTaskPhotoFolders.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        folders
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(roots.Append(child).OrderBy(x => x.Id).Select(x => (x.Id, x.ParentId, DownloadStatus.Paused)));
        var files = await after.DownloadTaskPhotoImageFiles.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        files
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(
                roots
                    .Append(child)
                    .SelectMany(x => x.Files)
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.ParentId, DownloadStatus.Paused))
            );
    }

    [Test]
    public async Task ShouldInferTheMovieAndShowTransferProgress_WhenOnePartIsPausedDuringMove()
    {
        // Arrange
        using var container = await CreateContainer(62334, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieDownloadTasksCount = 1;
                options.IncludeMultiPartMovies = true;
            };
        });
        using var db = container.DbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var parts = movie.Children.OrderBy(x => x.PlexApiRatingKey).ToArray();
        parts.Length.ShouldBe(2);
        movie.DownloadStatus = DownloadStatus.MovePaused;
        var completed = parts[0];
        completed.DownloadStatus = DownloadStatus.Completed;
        completed.DataTotal = completed.DataReceived = completed.FileDataTransferred = 100;
        var paused = parts[1];
        paused.DownloadStatus = DownloadStatus.MovePaused;
        paused.DataTotal = paused.DataReceived = 300;
        paused.FileDataTransferred = paused.CurrentFileTransferBytesOffset = 60;
        paused.FileTransferSpeed = 0;
        paused.Percentage = 100;
        paused.TimeRemaining = 17;
        await db.SaveChangesAsync(CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.DownloadController}/detail/{movie.Id}";

        // Act
        using var response = await client.GetAsync(route, CancellationToken);
        var result = await response.Deserialize<DownloadTaskDTO>();
        using var wrongType = await client.GetAsync($"{route}?type=MovieData", CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var root = result.Value.ShouldNotBeNull();
        (root.Id, root.ParentId, root.DownloadTaskType, root.PlexServerId, root.PlexLibraryId).ShouldBe(
            (movie.Id, Guid.Empty, DownloadTaskType.Movie, movie.PlexServerId, movie.PlexLibraryId)
        );
        (root.Status, root.DataReceived, root.DataTotal, root.Percentage, root.TimeRemaining).ShouldBe(
            (DownloadStatus.MovePaused, 400L, 400L, 40m, 0)
        );
        root.DownloadUrl.ShouldBeEmpty();
        root.Children.OrderBy(x => x.RatingKey)
            .Select(x => (x.Id, x.ParentId, x.DownloadTaskType, x.FileName, x.Status, x.Percentage, x.TimeRemaining))
            .ShouldBe([
                (
                    completed.Id,
                    movie.Id,
                    DownloadTaskType.MovieData,
                    completed.FileName,
                    DownloadStatus.Completed,
                    100m,
                    0
                ),
                (paused.Id, movie.Id, DownloadTaskType.MovieData, paused.FileName, DownloadStatus.MovePaused, 20m, 0),
            ]);
        root.Children.ShouldAllBe(x => x.Children.Count == 0 && x.DownloadUrl == string.Empty);
        wrongType.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var error = await wrongType.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
        error.ShouldNotBeNull();
        (error.IsSuccess, error.StatusCode).ShouldBe((false, 404));
        error.Errors.Single().Message.ShouldContain(movie.Id.ToString());
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var files = await after.DownloadTaskMovieFile.OrderBy(x => x.PlexApiRatingKey).ToListAsync(CancellationToken);
        files
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus, x.FileDataTransferred))
            .ShouldBe([
                (completed.Id, movie.Id, DownloadStatus.Completed, 100L),
                (paused.Id, movie.Id, DownloadStatus.MovePaused, 60L),
            ]);
        (files[1].CurrentFileTransferBytesOffset, files[1].Percentage, files[1].TimeRemaining).ShouldBe(
            (60L, 100m, 17)
        );
        (await after.DownloadTaskMovieFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldResolveDirectUrlOnlyForFileDetail_WhenParentHasDownloadableChildrenWithServerAccess()
    {
        // Arrange
        using var container = await CreateContainer(62336, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerConnectionPerServerCount = 1;
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.PlexAccountCount = 1;
                options.MovieDownloadTasksCount = 1;
                options.IncludeMultiPartMovies = true;
            };
        });
        using var db = container.DbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var parts = movie.Children.OrderBy(x => x.PlexApiRatingKey).ToArray();
        parts.Length.ShouldBe(2);
        movie.DownloadStatus = DownloadStatus.Paused;
        foreach (var part in parts)
            part.DownloadStatus = DownloadStatus.Paused;
        await db.SaveChangesAsync(CancellationToken);
        var connection = await db
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .SingleAsync(CancellationToken);
        (connection.PlexServerId, connection.IsOnline).ShouldBe((movie.PlexServerId, true));
        var access = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var target = parts[0];
        var expectedUrl = $"{connection.Url}{target.FileLocationUrl}?X-Plex-Token={access.AuthToken}";
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.DownloadController}/detail";

        // Act
        using var parentResponse = await client.GetAsync($"{route}/{movie.Id}", CancellationToken);
        using var fileResponse = await client.GetAsync($"{route}/{target.Id}", CancellationToken);

        // Assert
        parentResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var parentResult = await parentResponse.Deserialize<DownloadTaskDTO>();
        (parentResult.IsSuccess, parentResult.Errors.Count).ShouldBe((true, 0));
        var parent = parentResult.Value.ShouldNotBeNull();
        (parent.Id, parent.DownloadTaskType, parent.ParentId, parent.DownloadUrl).ShouldBe(
            (movie.Id, DownloadTaskType.Movie, Guid.Empty, string.Empty)
        );
        parent
            .Children.Select(x => (x.Id, x.ParentId, x.DownloadTaskType, x.DownloadUrl))
            .ShouldBe(parts.Select(x => (x.Id, movie.Id, DownloadTaskType.MovieData, string.Empty)), ignoreOrder: true);
        fileResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var fileResult = await fileResponse.Deserialize<DownloadTaskDTO>();
        (fileResult.IsSuccess, fileResult.Errors.Count).ShouldBe((true, 0));
        var file = fileResult.Value.ShouldNotBeNull();
        (file.Id, file.ParentId, file.DownloadTaskType, file.FileLocationUrl, file.DownloadUrl).ShouldBe(
            (target.Id, movie.Id, DownloadTaskType.MovieData, target.FileLocationUrl, expectedUrl)
        );
        file.Children.ShouldBeEmpty();
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var storedMovie = await after.DownloadTaskMovie.SingleAsync(CancellationToken);
        storedMovie.DownloadStatus.ShouldBe(DownloadStatus.Paused);
        var storedParts = await after
            .DownloadTaskMovieFile.OrderBy(x => x.PlexApiRatingKey)
            .ToListAsync(CancellationToken);
        storedParts
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus, x.FileLocationUrl))
            .ShouldBe(parts.Select(x => (x.Id, movie.Id, DownloadStatus.Paused, x.FileLocationUrl)));
        (await after.DownloadTaskMovieFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldRejectInvalidUnknownAndMismatchedDetailRequestsWithoutChangingPersistedState()
    {
        // Arrange
        using var container = await CreateContainer(62337, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerConnectionPerServerCount = 1;
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieDownloadTasksCount = 1;
                options.IncludeMultiPartMovies = true;
            };
        });
        using var db = container.DbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var file = movie.Children.OrderBy(x => x.PlexApiRatingKey).First();
        movie.DownloadStatus = DownloadStatus.MovePaused;
        file.DownloadStatus = DownloadStatus.Paused;
        await db.SaveChangesAsync(CancellationToken);
        var missing = Guid.Parse("9bc58bd3-4d79-4212-9636-f89dd9992187");
        (await db.GetDownloadTaskKeyAsync(missing, CancellationToken)).ShouldBeNull();
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.DownloadController}/detail";

        // Act & Assert
        foreach (var id in new[] { "invalid", Guid.Empty.ToString() })
        {
            using var response = await client.GetAsync($"{route}/{id}", CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var validation = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(CancellationToken);
            validation.GetProperty("isSuccess").GetBoolean().ShouldBeFalse();
            var error = validation.GetProperty("errors").EnumerateArray().Single();
            error.GetProperty("message").GetString().ShouldNotBeNull().ShouldContain($"{route}/{id}");
            var metadata = error.GetProperty("metadata");
            metadata.GetProperty(ResultExtensions.StatusCodeName).GetInt32().ShouldBe(400);
            var field = metadata.EnumerateObject().Single(x => x.Name != ResultExtensions.StatusCodeName);
            field.Name.ShouldBe(id == "invalid" ? "DownloadTaskGuid" : "downloadTaskGuid");
            field.Value.GetString().ShouldNotBeNullOrWhiteSpace();
        }

        foreach (
            var request in new[]
            {
                (Id: missing, Route: $"{route}/{missing}"),
                (file.Id, Route: $"{route}/{file.Id}?type=Movie"),
                (movie.Id, Route: $"{route}/{movie.Id}?type=MovieData"),
            }
        )
        {
            using var response = await client.GetAsync(request.Route, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var body = await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
            body.ShouldNotBeNull();
            (body.IsSuccess, body.StatusCode).ShouldBe((false, 404));
            body.Errors.Single().Message.ShouldContain(request.Id.ToString());
            body.Successes.ShouldBeEmpty();
        }

        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var storedMovie = await after.DownloadTaskMovie.SingleAsync(CancellationToken);
        (storedMovie.Id, storedMovie.DownloadStatus).ShouldBe((movie.Id, DownloadStatus.MovePaused));
        var storedFiles = await after
            .DownloadTaskMovieFile.OrderBy(x => x.PlexApiRatingKey)
            .ToListAsync(CancellationToken);
        storedFiles
            .Select(x => (x.Id, x.ParentId, x.DownloadStatus))
            .ShouldBe(
                movie
                    .Children.OrderBy(x => x.PlexApiRatingKey)
                    .Select(x => (x.Id, movie.Id, x.Id == file.Id ? DownloadStatus.Paused : x.DownloadStatus))
            );
        (await after.DownloadTaskMovieFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
    }
}
