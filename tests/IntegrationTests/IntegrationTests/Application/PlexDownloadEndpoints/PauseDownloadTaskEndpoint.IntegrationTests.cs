namespace Reaparr.IntegrationTests;

public class PauseDownloadTaskEndpointIntegrationTests : BaseIntegrationTests
{
    private const int MOCK_DOWNLOAD_TOTAL_BYTES = 1024 * 1024;
    private const int MOCK_DOWNLOAD_RECEIVED_BYTES = MOCK_DOWNLOAD_TOTAL_BYTES / 2;

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPauseADownloadTask_WhenDownloadTaskIsInProgressAndIsPaused(bool pauseServer)
    {
        // Arrange
        var seed = new Seed(21345);
        var expectedPartialFileBytes = new byte[MOCK_DOWNLOAD_RECEIVED_BYTES];
        expectedPartialFileBytes[0] = 17;
        expectedPartialFileBytes[^1] = 83;
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 1;
                x.MovieDownloadTasksCount = 1;
                x.DownloadFileSizeInMb = 1;
            };

            config.HttpClientOptions = (x, _) =>
            {
                x.SetupIdentityRequest(seed);
            };

            config.MockDownloadServiceFactory = MockDownloadService.PausableFactory;

            config.FileSystemOptions = (system, dbContext) =>
            {
                var downloadTask = dbContext.DownloadTaskMovieFile.First();
                downloadTask.DownloadFilePath.ShouldNotBeNullOrEmpty();

                var directoryPath = system.Path.GetDirectoryName(downloadTask.DownloadFilePath);
                directoryPath.ShouldNotBeNullOrEmpty();
                system.Directory.CreateDirectory(directoryPath);

                system.File.WriteAllBytes(downloadTask.DownloadFilePath, expectedPartialFileBytes);
            };
        });

        var downloadTasks = await container.DbContext.GetAllDownloadTasksByServerAsync(
            cancellationToken: CancellationToken
        );
        downloadTasks.Count.ShouldBe(1);
        var childDownloadTask = downloadTasks.Single().Children.Single();

        // Act
        var client = container.GetApiClient();
        await client.SignIn();

        var startTestResult = await client.PUTAsync<
            StartDownloadTaskEndpoint,
            StartDownloadTaskEndpointRequest,
            BaseResultDTO
        >(new StartDownloadTaskEndpointRequest { DownloadTaskGuid = childDownloadTask.Id });
        startTestResult.Response.IsSuccessStatusCode.ShouldBeTrue(
            await startTestResult.Response.Content.ReadAsStringAsync(CancellationToken)
        );
        startTestResult.Result.IsSuccess.ShouldBeTrue();
        startTestResult.Result.Errors.ShouldBeEmpty();

        // Wait until the in-progress download has persisted its sampled progress and resume snapshot.
        await WaitForDatabaseConditionAsync(
            async cancellationToken =>
            {
                using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
                var task = await dbContext
                    .DownloadTaskMovieFile.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == childDownloadTask.Id, cancellationToken);
                return task
                    is {
                        DownloadStatus: DownloadStatus.Downloading,
                        DataReceived: MOCK_DOWNLOAD_RECEIVED_BYTES,
                        DirectDownloadSnapshot: not null,
                    };
            },
            CancellationToken,
            maxRetries: 100,
            delayMs: 100
        );

        var serverId = childDownloadTask.PlexServerId;
        var expectedStatus = pauseServer ? DownloadStatus.AutoPaused : DownloadStatus.Paused;
        var pauseTestResult = pauseServer
            ? await client.PUTAsync<
                PausePlexServerDownloadsEndpoint,
                PausePlexServerDownloadsEndpointRequest,
                BaseResultDTO
            >(new PausePlexServerDownloadsEndpointRequest(serverId))
            : await client.PUTAsync<PauseDownloadTaskEndpoint, PauseDownloadTaskEndpointRequest, BaseResultDTO>(
                new PauseDownloadTaskEndpointRequest { DownloadTaskGuid = childDownloadTask.Id }
            );
        pauseTestResult.Response.IsSuccessStatusCode.ShouldBeTrue(
            await pauseTestResult.Response.Content.ReadAsStringAsync(CancellationToken)
        );
        pauseTestResult.Result.IsSuccess.ShouldBeTrue();
        pauseTestResult.Result.Errors.ShouldBeEmpty();

        // Wait for the database to reflect the paused status
        await WaitForDatabaseConditionAsync(
            async cancellationToken =>
            {
                using var dbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
                var task = await dbContext
                    .DownloadTaskMovieFile.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == childDownloadTask.Id, cancellationToken);
                return task is { DownloadSpeed: 0, TimeRemaining: 0 } && task.DownloadStatus == expectedStatus;
            },
            CancellationToken,
            maxRetries: 100,
            delayMs: 100
        );

        // Assert - use a fresh context to ensure committed data from the database
        using var assertionDbContext = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var downloadTaskDb = await assertionDbContext
            .DownloadTaskMovieFile.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == childDownloadTask.Id, CancellationToken);
        downloadTaskDb.ShouldNotBeNull();
        downloadTaskDb.DownloadStatus.ShouldBe(expectedStatus);
        (await assertionDbContext.IsDownloadsPausedByUser(serverId)).ShouldBe(pauseServer);
        (
            await assertionDbContext.DownloadTaskMovie.AsNoTracking().SingleAsync(CancellationToken)
        ).DownloadStatus.ShouldBe(expectedStatus);
        downloadTaskDb.DataReceived.ShouldBe(MOCK_DOWNLOAD_RECEIVED_BYTES);
        downloadTaskDb.DataTotal.ShouldBe(MOCK_DOWNLOAD_TOTAL_BYTES);
        downloadTaskDb.Percentage.ShouldBe(50m);
        downloadTaskDb.DownloadSpeed.ShouldBe(0L);
        downloadTaskDb.FileTransferSpeed.ShouldBe(0L);
        downloadTaskDb.TimeRemaining.ShouldBe(0);

        var snapshot = downloadTaskDb.DirectDownloadSnapshot.ShouldNotBeNull();
        snapshot.Urls.ShouldBe(["http://mock/mock-download.mp4"]);
        snapshot.TotalFileSize.ShouldBe(MOCK_DOWNLOAD_TOTAL_BYTES);
        snapshot.FileName.ShouldBe("mock-download.mp4");
        snapshot.Chunks.ShouldBeEmpty();

        var fileSystem = container.Resolve<IFileSystem>();
        fileSystem.File.Exists(downloadTaskDb.DownloadFilePath).ShouldBeTrue();
        (await fileSystem.File.ReadAllBytesAsync(downloadTaskDb.DownloadFilePath, CancellationToken)).ShouldBe(
            expectedPartialFileBytes
        );

        if (!pauseServer)
            return;

        var resume = await client.PUTAsync<
            ResumePlexServerDownloadsEndpoint,
            ResumePlexServerDownloadsEndpointRequest,
            BaseResultDTO
        >(new ResumePlexServerDownloadsEndpointRequest(serverId));
        resume.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        resume.Result.IsSuccess.ShouldBeTrue();
        resume.Result.Errors.ShouldBeEmpty();
        await WaitForDatabaseConditionAsync(
            async token =>
            {
                using var db = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
                return await db.DownloadTaskMovieFile.AnyAsync(
                    x =>
                        x.Id == childDownloadTask.Id
                        && x.DownloadStatus == DownloadStatus.Downloading
                        && x.DownloadSpeed > 0,
                    token
                );
            },
            CancellationToken,
            maxRetries: 100,
            delayMs: 100
        );
        (await assertionDbContext.IsDownloadsPausedByUser(serverId)).ShouldBeFalse();
        var pausedAgain = await client.PUTAsync<
            PauseDownloadTaskEndpoint,
            PauseDownloadTaskEndpointRequest,
            BaseResultDTO
        >(new PauseDownloadTaskEndpointRequest { DownloadTaskGuid = childDownloadTask.Id });
        pausedAgain.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        pausedAgain.Result.IsSuccess.ShouldBeTrue();
        pausedAgain.Result.Errors.ShouldBeEmpty();
        var saved = await assertionDbContext.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.Id, saved.DownloadStatus, saved.DataReceived).ShouldBe(
            (childDownloadTask.Id, DownloadStatus.Paused, (long)MOCK_DOWNLOAD_RECEIVED_BYTES)
        );
        (await fileSystem.File.ReadAllBytesAsync(saved.DownloadFilePath, CancellationToken)).ShouldBe(
            expectedPartialFileBytes
        );
    }
}
