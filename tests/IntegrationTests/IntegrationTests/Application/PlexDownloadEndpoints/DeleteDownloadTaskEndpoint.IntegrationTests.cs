namespace Reaparr.IntegrationTests;

public class DeleteDownloadTaskEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldDeleteOnlySelectedDownloadAndKeepCompletedFile_WhenLibraryIsDisabled()
    {
        // Arrange
        using var container = await CreateContainer(45214, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieDownloadTasksCount = 2;
            };
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var dbContext = await factory.CreateAsync();
        var movies = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        movies.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);
        var target = movies[0].Children.Single();
        var control = movies[1].Children.Single();
        target.ParentId.ShouldBe(movies[0].Id);
        control.PlexLibraryId.ShouldBe(target.PlexLibraryId);
        (
            await dbContext.HasUnfinishedDownloadsAsync(target.PlexServerId, target.PlexLibraryId, CancellationToken)
        ).ShouldBeFalse();
        var disabled = await dbContext
            .PlexLibraries.Where(x => x.Id == target.PlexLibraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        disabled.ShouldBe(1);
        (await dbContext.GetDownloadTaskKeyAsync(target.Id, CancellationToken)).ShouldBe(target.ToKey());
        var fileSystem = container.Resolve<IFileSystem>();
        fileSystem.Directory.CreateDirectory(target.DestinationDirectory);
        byte[] content = [1, 2, 3];
        await fileSystem.File.WriteAllBytesAsync(target.DestinationFilePath, content, CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(new[] { target.Id }),
        };

        // Act
        using var response = await client.SendAsync(request, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        using var after = await factory.CreateAsync();
        (await after.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey().ShouldBe(movies[1].ToKey());
        var retained = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (retained.ToKey(), retained.ParentId, retained.DownloadStatus).ShouldBe(
            (control.ToKey(), movies[1].Id, DownloadStatus.Completed)
        );
        (await fileSystem.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(content);
    }
}
