using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class CreateFolderPathEndpointUnitTests
    : BaseEndpointUnitTest<CreateFolderPathEndpoint, CreateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReportPersistedFolder_WhenFolderPathIsCreated(bool directoryExists)
    {
        // Arrange
        await SetupDatabase(44208);
        var db = IDbContext;
        var existingIds = await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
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
                        folder.Id > 10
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
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (EnrichFolderPathDirectoryStatsCommand command, CancellationToken _) =>
                {
                    var folder = command.FolderPaths.Single();
                    if (directoryExists)
                    {
                        folder.AvailableFreeSpace = 321;
                        folder.TotalSize = 654;
                    }
                    return Result.Ok<List<FolderPathStorageObservation>>([
                        new(
                            folder,
                            directoryExists,
                            directoryExists ? 321 : null,
                            directoryExists ? 654 : null,
                            directoryExists ? FolderPathHealth.Writable : FolderPathHealth.Missing
                        ),
                    ]);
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
                IsValid = !directoryExists,
                Health = FolderPathHealth.Unavailable,
                HealthReason = "Untrusted client observation",
                IsDefault = true,
                AvailableFreeSpace = 999,
                TotalSize = 1000,
            },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request, extraServices: services =>
            services.AddSingleton<IReaparrDbContext>(writer)
        );

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = outcome.Response.ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count, response.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        var created = await db.FolderPaths.SingleAsync(x => x.DisplayName == "Created folder", CancellationToken);
        (await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(
            existingIds.Append(created.Id)
        );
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
                directoryExists
            )
        );
        value.Health.ShouldBe(directoryExists ? FolderPathHealth.Writable : FolderPathHealth.Missing);
        value.HealthReason.ShouldBe(
            directoryExists ? "Directory exists and is writable." : "The configured directory does not exist."
        );
        (value.AvailableFreeSpace, value.TotalSize).ShouldBe(directoryExists ? (321L, 654L) : (0L, 0L));
        (created.AvailableFreeSpace, created.TotalSize).ShouldBe((0L, 0L));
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
        var db = IDbContext;
        var before = await db.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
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
                    CancellationToken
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
        var after = await db.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var response = outcome.Response.ShouldNotBeNull();
        (response.IsSuccess, response.StatusCode).ShouldBe((false, StatusCodes.Status500InternalServerError));
        response.Errors.ShouldHaveSingleItem().Message.ShouldBe("Capacity lookup failed");
        response.Value.ShouldBeNull();
        after
            .Select(x => (x.Id, x.DisplayName, x.DirectoryPath, x.FolderType, x.MediaType))
            .ShouldBe(before.Select(x => (x.Id, x.DisplayName, x.DirectoryPath, x.FolderType, x.MediaType)));
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), It.IsAny<TelemetryAction>()), Times.Never);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
