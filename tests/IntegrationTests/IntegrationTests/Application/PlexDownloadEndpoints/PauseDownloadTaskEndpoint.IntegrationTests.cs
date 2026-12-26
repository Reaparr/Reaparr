namespace Reaparr.IntegrationTests;

public class PauseDownloadTaskEndpointIntegrationTests : BaseIntegrationTests
{
    private const int MOCK_DOWNLOAD_TOTAL_BYTES = 1024 * 1024;
    private const int MOCK_DOWNLOAD_RECEIVED_BYTES = MOCK_DOWNLOAD_TOTAL_BYTES / 2;

    [Test]
    public async Task ShouldPauseADownloadTask_WhenDownloadTaskIsInProgressAndIsPaused()
    {
        // Arrange
        var seed = new Seed(21345);
        var expectedPartialFileBytes = new byte[MOCK_DOWNLOAD_RECEIVED_BYTES];
        expectedPartialFileBytes[0] = 17;
        expectedPartialFileBytes[^1] = 83;
        using var container = await CreateContainer(seed, config =>
        {
            config.DownloadSpeedLimitInKib = 500;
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

        // Pause the download
        var pauseTestResult = await client.PUTAsync<
            PauseDownloadTaskEndpoint,
            PauseDownloadTaskEndpointRequest,
            BaseResultDTO
        >(new PauseDownloadTaskEndpointRequest { DownloadTaskGuid = childDownloadTask.Id });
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
                return task is { DownloadStatus: DownloadStatus.Paused, DownloadSpeed: 0, TimeRemaining: 0 };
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
        downloadTaskDb.DownloadStatus.ShouldBe(DownloadStatus.Paused);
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
    }
}
