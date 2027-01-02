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
        var missing = folders[1];
        var unreadable = folders[2];
        var full = folders[3];
        withCapacity.AvailableFreeSpace = 10;
        withCapacity.TotalSize = 100;
        full.AvailableFreeSpace = 0;
        full.TotalSize = 500;
        var expected = folders
            .Select(folder => new
            {
                folder.Id,
                folder.FolderType,
                folder.MediaType,
                folder.DisplayName,
                Directory = folder.DirectoryPath,
                IsValid = folder.Id != missing.Id,
                Health = folder.Id == missing.Id ? (FolderPathHealth?)FolderPathHealth.Missing
                : folder.Id == unreadable.Id ? FolderPathHealth.NotWritable
                : FolderPathHealth.Writable,
                HealthReason = folder.Id == missing.Id ? "The configured directory does not exist."
                : folder.Id == unreadable.Id
                    ? "The Reaparr process does not have write access to the configured directory."
                : "Directory exists and is writable.",
                IsDefault = folder.Id <= 10,
                AvailableFreeSpace = (long?)folder.AvailableFreeSpace,
                TotalSize = (long?)folder.TotalSize,
            })
            .ToArray();
        var observations = folders
            .Select(folder =>
                folder.Id == missing.Id
                    ? new FolderPathStorageObservation(folder, false, null, null, FolderPathHealth.Missing)
                : folder.Id == unreadable.Id
                    ? new FolderPathStorageObservation(folder, true, null, null, FolderPathHealth.NotWritable)
                : new FolderPathStorageObservation(
                    folder,
                    true,
                    folder.AvailableFreeSpace,
                    folder.TotalSize,
                    FolderPathHealth.Writable
                )
            )
            .ToList();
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
            .ReturnsAsync(Result.Ok(observations))
            .Verifiable(Times.Once());

        var notifications = Mock.Mock<INotificationIntegration>();
        foreach (var observation in observations)
            notifications
                .Setup(x =>
                    x.TrackStorageObservationAsync(
                        It.Is<FolderPathStorageObservation>(actual =>
                            actual.FolderPath.Id == observation.FolderPath.Id && actual == observation
                        )
                    )
                )
                .ReturnsAsync(observation.DirectoryExists)
                .Verifiable(Times.Once());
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
        (response.IsSuccess, response.Errors.Count, response.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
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
                folder.Health,
                HealthReason = folder.HealthReason.ShouldNotBeNull(),
                folder.IsDefault,
                folder.AvailableFreeSpace,
                folder.TotalSize,
            })
            .ShouldBe(expected);
        executor.Verify();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnFailureWithoutPublishingStorageObservations_WhenEnrichmentFails()
    {
        // Arrange
        await SetupDatabase(68724);
        var ids = await IDbContext.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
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
            .ReturnsAsync(Result.Fail<List<FolderPathStorageObservation>>("Storage lookup failed"))
            .Verifiable(Times.Once());
        var notifications = Mock.Mock<INotificationIntegration>();

        // Act
        var outcome = await TestEndpointHandleAsync(services => services.AddSingleton(notifications.Object));

        // Assert
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var body = outcome.Endpoint.HttpContext.Response.Body;
        body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<List<FolderPathDTO>>>(
                body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (response.IsSuccess, response.StatusCode).ShouldBe((false, StatusCodes.Status500InternalServerError));
        response.Errors.ShouldHaveSingleItem().Message.ShouldBe("Storage lookup failed");
        response.Value.ShouldBeNull();
        executor.Verify();
        notifications.Verify(
            x => x.TrackStorageObservationAsync(It.IsAny<FolderPathStorageObservation>()),
            Times.Never
        );
    }
}
