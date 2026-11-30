using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class GetAllFolderPathsEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<GetAllFolderPathsEndpoint, List<FolderPathDTO>>
{
    [Test]
    public async Task ShouldPublishOnlyConclusiveSavedFolderObservations()
    {
        // Arrange
        await SetupDatabase(68723);
        var folders = await IDbContext.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var ids = folders.Select(x => x.Id).ToArray();
        var low = folders[0];
        var missing = folders[1];
        var unsupportedCapacity = folders[2];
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
            .ReturnsAsync(Result.Ok(folders))
            .Verifiable(Times.Once());
        low.ObservedDirectoryExists = true;
        low.CapacityObserved = true;
        low.AvailableFreeSpace = 10;
        low.TotalSize = 100;
        missing.ObservedDirectoryExists = false;
        unsupportedCapacity.ObservedDirectoryExists = true;
        var events = Mock.Mock<INotificationIntegration>();
        events
            .Setup(x => x.TrackStorageDestinationFoundAsync(low.Id, 10, 100, 10))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        events.Setup(x => x.TrackStorageSpaceLowAsync(low.Id, 10, 100, 10)).ReturnsAsync(true).Verifiable(Times.Once());
        events
            .Setup(x => x.TrackStorageDestinationMissingAsync(missing.Id))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        events
            .Setup(x => x.TrackStorageDestinationFoundAsync(unsupportedCapacity.Id, null, null, null))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(services => services.AddSingleton(events.Object));

        // Assert
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<List<FolderPathDTO>>>(
            result.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        response.ShouldNotBeNull().Value.ShouldNotBeNull().Select(x => x.Id).Order().ShouldBe(ids);
        events.Verify();
        events.VerifyNoOtherCalls();
        executor.Verify();
    }
}
