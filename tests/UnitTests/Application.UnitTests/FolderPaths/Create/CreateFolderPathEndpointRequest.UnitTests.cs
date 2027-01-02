namespace Reaparr.Application.UnitTests;

public class CreateFolderPathEndpointRequestUnitTests
    : BaseEndpointUnitTest<CreateFolderPathEndpoint, CreateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    [Test]
    public async Task ShouldRejectNullFolderPathDto_WhenCreatingFolderPath()
    {
        // Arrange
        var request = new CreateFolderPathEndpointRequest { FolderPathDto = null };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Response.ShouldBeNull();
        result
            .ValidationErrors.Select(x => x.PropertyName)
            .ShouldBe([nameof(CreateFolderPathEndpointRequest.FolderPathDto)]);
    }

    [Test]
    public async Task ShouldAllowDownloadFolderWithNoneMediaType_WhenCreatingFolderPath()
    {
        // Arrange
        await SetupDatabase(45801);
        var db = IDbContext;
        var existingIds = await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);

        var request = new CreateFolderPathEndpointRequest
        {
            FolderPathDto = new FolderPathDTO
            {
                Id = 0,
                DisplayName = "Download path",
                Directory = @"G:\Reaparr\WIN\Downloads\",
                FolderType = FolderType.DownloadFolder,
                MediaType = PlexMediaType.None,
                IsDefault = false,
                IsValid = true,
                AvailableFreeSpace = null,
                TotalSize = null,
            },
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].FolderType == FolderType.DownloadFolder
                        && command.FolderPaths[0].MediaType == PlexMediaType.None
                        && command.FolderPaths[0].DirectoryPath == request.FolderPathDto.Directory
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (EnrichFolderPathDirectoryStatsCommand command, CancellationToken _) =>
                    Result.Ok(
                        command
                            .FolderPaths.Select(folder => new FolderPathStorageObservation(
                                folder,
                                true,
                                null,
                                null,
                                FolderPathHealth.Writable
                            ))
                            .ToList()
                    )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count).ShouldBe((true, 0));
        var value = response.Value.ShouldNotBeNull();
        value.IsDefault.ShouldBeFalse();
        (value.FolderType, value.MediaType, value.DisplayName, value.Directory).ShouldBe(
            (FolderType.DownloadFolder, PlexMediaType.None, "Download path", request.FolderPathDto.Directory)
        );
        var folders = await db.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        folders.Select(x => x.Id).ShouldBe(existingIds.Append(value.Id));
        var created = folders.Single(x => x.Id == value.Id);
        (created.FolderType, created.MediaType, created.DisplayName, created.DirectoryPath).ShouldBe(
            (value.FolderType, value.MediaType, value.DisplayName, value.Directory)
        );
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldRejectEmptyDirectory_WhenCreatingFolderPath()
    {
        // Arrange
        var request = new CreateFolderPathEndpointRequest
        {
            FolderPathDto = new FolderPathDTO
            {
                Id = 0,
                DisplayName = "Movies",
                Directory = string.Empty,
                FolderType = FolderType.MovieFolder,
                MediaType = PlexMediaType.Movie,
                IsDefault = false,
                IsValid = true,
                AvailableFreeSpace = null,
                TotalSize = null,
            },
        };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Response.ShouldBeNull();
        result.ValidationErrors.Select(x => x.PropertyName).ShouldBe(["FolderPathDto.Directory"]);
    }

    [Test]
    [Arguments(-1, FolderType.MovieFolder, PlexMediaType.Movie, "FolderPathDto.Id")]
    [Arguments(10, FolderType.MovieFolder, PlexMediaType.Movie, "FolderPathDto.Id")]
    [Arguments(11, FolderType.MovieFolder, PlexMediaType.Movie, "FolderPathDto.Id")]
    [Arguments(0, FolderType.None, PlexMediaType.Movie, "FolderPathDto.FolderType")]
    [Arguments(0, FolderType.Unknown, PlexMediaType.Movie, "FolderPathDto.FolderType")]
    [Arguments(0, (FolderType)999, PlexMediaType.Movie, "FolderPathDto.FolderType")]
    [Arguments(0, FolderType.MovieFolder, PlexMediaType.None, "FolderPathDto.MediaType")]
    [Arguments(0, FolderType.MovieFolder, PlexMediaType.TvShow, "FolderPathDto.MediaType")]
    [Arguments(0, FolderType.TvShowFolder, PlexMediaType.Movie, "FolderPathDto.MediaType")]
    [Arguments(0, FolderType.MusicFolder, PlexMediaType.MusicAlbum, "FolderPathDto.MediaType")]
    [Arguments(0, FolderType.PhotosFolder, PlexMediaType.PhotoImage, "FolderPathDto.MediaType")]
    [Arguments(0, FolderType.DownloadFolder, PlexMediaType.Unknown, "FolderPathDto.MediaType")]
    [Arguments(0, FolderType.MovieFolder, (PlexMediaType)6, "FolderPathDto.MediaType")]
    public async Task ShouldRejectInvalidIdentityOrRoleBeforeCreatingFolder(
        int id,
        FolderType folderType,
        PlexMediaType mediaType,
        string errorProperty
    )
    {
        // Arrange
        await SetupDatabase(45802);
        var db = IDbContext;
        var before = await db.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var request = new CreateFolderPathEndpointRequest
        {
            FolderPathDto = new FolderPathDTO
            {
                Id = id,
                DisplayName = "Rejected folder",
                Directory = "/rejected",
                FolderType = folderType,
                MediaType = mediaType,
                IsDefault = false,
                IsValid = true,
            },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeFalse();
        outcome.Response.ShouldBeNull();
        outcome.ValidationErrors.Select(x => x.PropertyName).ShouldBe([errorProperty]);
        var after = await db.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after
            .Select(x => (x.Id, x.DisplayName, x.DirectoryPath, x.FolderType, x.MediaType))
            .ShouldBe(before.Select(x => (x.Id, x.DisplayName, x.DirectoryPath, x.FolderType, x.MediaType)));
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnrichFolderPathDirectoryStatsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), It.IsAny<TelemetryAction>()), Times.Never);
    }
}
