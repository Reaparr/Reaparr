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
        var folderCommand = commands.Where(sql => sql.Contains("\"FolderPaths\"")).ShouldHaveSingleItem();
        folderCommand.ShouldContain("INSERT INTO");
        Mock.Mock<ITelemetry>().Verify();
    }
}
