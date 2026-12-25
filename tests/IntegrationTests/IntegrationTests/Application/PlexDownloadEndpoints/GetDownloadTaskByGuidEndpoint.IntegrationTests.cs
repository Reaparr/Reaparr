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
}
