namespace Reaparr.Application.UnitTests;

public class UpdateFolderPathEndpointRequestUnitTests
    : BaseEndpointUnitTest<UpdateFolderPathEndpoint, UpdateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    [Test]
    public async Task ShouldRejectNullFolderDtoWithoutMutation_WhenUpdatingFolderPath()
    {
        // Arrange
        await SetupDatabase(45810);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        var request = new UpdateFolderPathEndpointRequest { FolderPathDTO = null! };

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeFalse();
        outcome.Response.ShouldBeNull();
        outcome
            .ValidationResult.ShouldNotBeNull()
            .Errors.Select(x => x.PropertyName)
            .ShouldBe([nameof(UpdateFolderPathEndpointRequest.FolderPathDTO)]);
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
    }

    [Test]
    [Arguments(" \t", "/new", "FolderPathDTO.DisplayName")]
    [Arguments("New name", " \t", "FolderPathDTO.Directory")]
    public async Task ShouldRejectBlankFolderFieldsBeforeEnrichment(string name, string directory, string property)
    {
        // Arrange
        await SetupDatabase(45813);
        var before = await IDbContext.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        var request = new UpdateFolderPathEndpointRequest
        {
            FolderPathDTO = before.ToDTO(true) with { DisplayName = name, Directory = directory },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeFalse();
        outcome.Response.ShouldBeNull();
        outcome.ValidationErrors.ShouldHaveSingleItem().PropertyName.ShouldBe(property);
        var after = await IDbContext.FolderPaths.SingleAsync(x => x.Id == before.Id, CancellationToken);
        (after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), It.IsAny<TelemetryAction>()), Times.Never);
    }

    [Test]
    [Arguments(2, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(1, FolderType.DownloadFolder, PlexMediaType.None)]
    [Arguments(10, FolderType.MovieFolder, PlexMediaType.Movie)]
    public async Task ShouldPersistAllowedFolderEdits_WhenRequestIsValid(
        int folderId,
        FolderType folderType,
        PlexMediaType mediaType
    )
    {
        // Arrange
        await SetupDatabase(45811);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        var control = await db.FolderPaths.SingleAsync(x => x.Id == 7, CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].Id == folderId
                        && command.FolderPaths[0].FolderType == folderType
                        && command.FolderPaths[0].MediaType == mediaType
                        && command.FolderPaths[0].DisplayName == "Allowed edit"
                        && command.FolderPaths[0].DirectoryPath == "/tmp/allowed-folder-edit"
                    ),
                    It.IsAny<CancellationToken>()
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

        var request = new UpdateFolderPathEndpointRequest
        {
            FolderPathDTO = new FolderPathDTO
            {
                Id = before.Id,
                DisplayName = "Allowed edit",
                Directory = "/tmp/allowed-folder-edit",
                FolderType = folderType,
                MediaType = mediaType,
                IsDefault = false,
                IsValid = true,
                AvailableFreeSpace = null,
                TotalSize = null,
            },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        var afterControl = await db.FolderPaths.SingleAsync(x => x.Id == 7, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (folderId, "Allowed edit", "/tmp/allowed-folder-edit", folderType, mediaType)
        );
        value.IsDefault.ShouldBeTrue();
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (folderId, "Allowed edit", "/tmp/allowed-folder-edit", folderType, mediaType)
        );
        (
            afterControl.Id,
            afterControl.DisplayName,
            afterControl.DirectoryPath,
            afterControl.FolderType,
            afterControl.MediaType
        ).ShouldBe((control.Id, control.DisplayName, control.DirectoryPath, control.FolderType, control.MediaType));
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(FolderType.MovieFolder, PlexMediaType.None, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.MovieFolder, PlexMediaType.TvShow, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.TvShowFolder, PlexMediaType.Movie, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.MusicFolder, PlexMediaType.MusicAlbum, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.PhotosFolder, PlexMediaType.PhotoImage, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.OtherVideosFolder, PlexMediaType.Movie, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.GamesVideosFolder, PlexMediaType.Movie, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.MovieFolder, PlexMediaType.Unknown, "FolderPathDTO.MediaType")]
    [Arguments(FolderType.None, PlexMediaType.Movie, "FolderPathDTO.FolderType")]
    [Arguments(FolderType.Unknown, PlexMediaType.Movie, "FolderPathDTO.FolderType")]
    [Arguments((FolderType)999, PlexMediaType.Movie, "FolderPathDTO.FolderType")]
    [Arguments(FolderType.MovieFolder, (PlexMediaType)6, "FolderPathDTO.MediaType")]
    public async Task ShouldRejectInvalidRoleWithoutMutation_WhenUpdatingFolderPath(
        FolderType folderType,
        PlexMediaType mediaType,
        string errorProperty
    )
    {
        // Arrange
        await SetupDatabase(45812);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        var request = new UpdateFolderPathEndpointRequest
        {
            FolderPathDTO = new FolderPathDTO
            {
                Id = before.Id,
                DisplayName = "Rejected edit",
                Directory = "/tmp/rejected-folder-edit",
                FolderType = folderType,
                MediaType = mediaType,
                IsDefault = false,
                IsValid = true,
                AvailableFreeSpace = null,
                TotalSize = null,
            },
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeFalse();
        outcome.Response.ShouldBeNull();
        outcome.ValidationResult.ShouldNotBeNull().Errors.Select(x => x.PropertyName).ShouldBe([errorProperty]);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnrichFolderPathDirectoryStatsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), It.IsAny<TelemetryAction>()), Times.Never);
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
    }
}
