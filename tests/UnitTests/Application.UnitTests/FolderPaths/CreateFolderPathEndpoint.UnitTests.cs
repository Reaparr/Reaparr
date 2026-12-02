using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class CreateFolderPathEndpointUnitTests
    : BaseEndpointUnitTest<CreateFolderPathEndpoint, CreateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    [Test]
    public async Task ShouldReportPersistedFolder_WhenFolderPathIsCreated()
    {
        // Arrange
        await SetupDatabase(44208);
        var db = IDbContext;
        var commands = new List<string>();
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(db.DatabaseName, SqliteOpenMode.Memory);
        options.LogTo(commands.Add, [RelationalEventId.CommandExecuted]);
        await using var writer = new ReaparrDbContext(
            options.Options,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            db.DatabaseName
        );
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderPathChanged(
                    It.Is<FolderPath>(folder =>
                        folder.Id > 0
                        && folder.FolderType == FolderType.MovieFolder
                        && folder.MediaType == PlexMediaType.Movie
                        && folder.DisplayName == "Created folder"
                        && folder.DirectoryPath == "/tmp/created-folder"
                    ),
                    TelemetryAction.Create
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].FolderType == FolderType.MovieFolder
                        && command.FolderPaths[0].MediaType == PlexMediaType.Movie
                        && command.FolderPaths[0].DisplayName == "Created folder"
                        && command.FolderPaths[0].DirectoryPath == "/tmp/created-folder"
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                (EnrichFolderPathDirectoryStatsCommand command, CancellationToken _) =>
                {
                    command.FolderPaths[0].AvailableFreeSpace = 321;
                    command.FolderPaths[0].TotalSize = 654;
                    return Result.Ok(
                        command
                            .FolderPaths.Select(folder => new FolderPathStorageObservation(
                                folder,
                                FolderPathDirectoryState.Exists,
                                folder.AvailableFreeSpace,
                                folder.TotalSize
                            ))
                            .ToList()
                    );
                }
            )
            .Verifiable(Times.Once());
        var request = new CreateFolderPathEndpointRequest
        {
            FolderPathDto = new FolderPathDTO
            {
                Id = 0,
                FolderType = FolderType.MovieFolder,
                MediaType = PlexMediaType.Movie,
                DisplayName = "Created folder",
                Directory = "/tmp/created-folder",
                IsValid = false,
                IsDefault = false,
            },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request, extraServices: services =>
            services.AddSingleton<IReaparrDbContext>(writer)
        );

        // Assert
        outcome.IsValid.ShouldBeTrue();
        var response = outcome.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var created = await db.FolderPaths.SingleAsync(x => x.DisplayName == "Created folder", CancellationToken);
        (created.FolderType, created.MediaType, created.DirectoryPath).ShouldBe(
            (FolderType.MovieFolder, PlexMediaType.Movie, "/tmp/created-folder")
        );
        var value = response.Value.ShouldNotBeNull();
        (
            value.Id,
            value.DisplayName,
            value.Directory,
            value.FolderType,
            value.MediaType,
            value.IsDefault,
            value.IsValid
        ).ShouldBe(
            (
                created.Id,
                created.DisplayName,
                created.DirectoryPath,
                created.FolderType,
                created.MediaType,
                false,
                created.IsValid
            )
        );
        (value.AvailableFreeSpace, value.TotalSize).ShouldBe((321L, 654L));
        var folderCommand = commands.Where(sql => sql.Contains("\"FolderPaths\"")).ShouldHaveSingleItem();
        folderCommand.ShouldContain("INSERT INTO");
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnCapacityFailure_WhenCreatedFolderCannotBeEnriched()
    {
        // Arrange
        await SetupDatabase(44213);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].FolderType == FolderType.MovieFolder
                        && command.FolderPaths[0].MediaType == PlexMediaType.Movie
                        && command.FolderPaths[0].DisplayName == "Created folder"
                        && command.FolderPaths[0].DirectoryPath == "/tmp/created-folder"
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<List<FolderPathStorageObservation>>("Capacity lookup failed"))
            .Verifiable(Times.Once());
        var request = new CreateFolderPathEndpointRequest
        {
            FolderPathDto = new FolderPathDTO
            {
                Id = 0,
                FolderType = FolderType.MovieFolder,
                MediaType = PlexMediaType.Movie,
                DisplayName = "Created folder",
                Directory = "/tmp/created-folder",
                IsValid = true,
                IsDefault = false,
            },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var persistedFolder = await IDbContext.FolderPaths.SingleAsync(
            x => x.DisplayName == "Created folder",
            CancellationToken
        );

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        persistedFolder.DirectoryPath.ShouldBe("/tmp/created-folder");
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), TelemetryAction.Create), Times.Once());
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
