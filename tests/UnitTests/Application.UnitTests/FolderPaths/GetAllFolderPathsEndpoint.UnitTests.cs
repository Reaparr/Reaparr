using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class GetAllFolderPathsEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<GetAllFolderPathsEndpoint, List<FolderPathDTO>>
{
    [Test]
    public async Task ShouldReturnSavedFoldersWithEnrichedCapacity()
    {
        // Arrange
        await SetupDatabase(68723);
        var folders = await IDbContext.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var ids = folders.Select(x => x.Id).ToArray();
        var withCapacity = folders[0];
        var withoutCapacity = folders[1];
        withCapacity.AvailableFreeSpace = 10;
        withCapacity.TotalSize = 100;
        withoutCapacity.AvailableFreeSpace = 0;
        withoutCapacity.TotalSize = 0;
        var expected = folders
            .Select(folder => new
            {
                folder.Id,
                folder.FolderType,
                folder.MediaType,
                folder.DisplayName,
                Directory = folder.DirectoryPath,
                folder.IsValid,
                IsDefault = folder.Id <= 10,
                AvailableFreeSpace = (long?)folder.AvailableFreeSpace,
                TotalSize = (long?)folder.TotalSize,
            })
            .ToArray();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Select(folder => folder.Id).Order().SequenceEqual(ids)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    folders
                        .Select(folder => new FolderPathStorageObservation(
                            folder,
                            FolderPathDirectoryState.Exists,
                            folder.AvailableFreeSpace,
                            folder.TotalSize
                        ))
                        .ToList()
                )
            )
            .Verifiable(Times.Once());

        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackStorageObservationAsync(It.IsAny<FolderPathStorageObservation>()))
            .ReturnsAsync(true)
            .Verifiable(Times.Exactly(ids.Length));
        // Act
        var result = await TestEndpointHandleAsync(services =>
            services.AddSingleton(Mock.Mock<INotificationIntegration>().Object)
        );

        // Assert
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<List<FolderPathDTO>>>(
            result.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        response.ShouldNotBeNull();
        response
            .Value.ShouldNotBeNull()
            .OrderBy(x => x.Id)
            .Select(folder => new
            {
                folder.Id,
                folder.FolderType,
                folder.MediaType,
                folder.DisplayName,
                folder.Directory,
                folder.IsValid,
                folder.IsDefault,
                folder.AvailableFreeSpace,
                folder.TotalSize,
            })
            .ShouldBe(expected);
        executor.Verify();
        Mock.Mock<INotificationIntegration>().Verify();
    }
}
