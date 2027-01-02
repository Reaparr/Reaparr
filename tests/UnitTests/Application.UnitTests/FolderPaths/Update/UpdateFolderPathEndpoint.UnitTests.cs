namespace Reaparr.Application.UnitTests;

public class UpdateFolderPathEndpointUnitTests
    : BaseEndpointUnitTest<UpdateFolderPathEndpoint, UpdateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    [Test]
    [Arguments(2, true)]
    [Arguments(11, true)]
    [Arguments(11, false)]
    public async Task ShouldUpdateNameAndPath_WhenFolderRoleIsUnchanged(int folderId, bool directoryExists)
    {
        // Arrange
        await SetupDatabase(44201);
        var db = IDbContext;
        if (folderId == 11)
        {
            db.FolderPaths.Add(NewFolder(11, FolderType.MovieFolder, PlexMediaType.Movie));
            await db.SaveChangesAsync(CancellationToken);
        }
        var before = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        var request = Request(folderId, before.FolderType, before.MediaType);
        request.FolderPathDTO.IsValid = !directoryExists;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].Id == folderId
                        && command.FolderPaths[0].DisplayName == "Changed name"
                        && command.FolderPaths[0].DirectoryPath == "/tmp/folder-role-new"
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
                        folder.AvailableFreeSpace = 123;
                        folder.TotalSize = 456;
                    }
                    return Result.Ok<List<FolderPathStorageObservation>>([
                        new(
                            folder,
                            directoryExists,
                            directoryExists ? 123 : null,
                            directoryExists ? 456 : null,
                            directoryExists ? FolderPathHealth.Writable : FolderPathHealth.Missing
                        ),
                    ]);
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderPathChanged(
                    It.Is<FolderPath>(folder =>
                        folder.Id == folderId
                        && folder.FolderType == before.FolderType
                        && folder.MediaType == before.MediaType
                        && folder.DisplayName == "Changed name"
                        && folder.DirectoryPath == "/tmp/folder-role-new"
                    ),
                    TelemetryAction.Update
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        var resolvedDefault = await db.GetDefaultDestinationFolderPath(PlexMediaType.Movie);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (folderId, "Changed name", "/tmp/folder-role-new", before.FolderType, before.MediaType)
        );
        (value.IsValid, value.IsDefault).ShouldBe((directoryExists, folderId == 2));
        value.Health.ShouldBe(directoryExists ? FolderPathHealth.Writable : FolderPathHealth.Missing);
        value.HealthReason.ShouldBe(
            directoryExists ? "Directory exists and is writable." : "The configured directory does not exist."
        );
        (value.AvailableFreeSpace, value.TotalSize).ShouldBe(directoryExists ? (123L, 456L) : (0L, 0L));
        (after.AvailableFreeSpace, after.TotalSize).ShouldBe((0L, 0L));
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (folderId, "Changed name", "/tmp/folder-role-new", before.FolderType, before.MediaType)
        );
        resolvedDefault.Id.ShouldBe(2);
        if (folderId == 2)
            resolvedDefault.DirectoryPath.ShouldBe("/tmp/folder-role-new");
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnNotFoundWithoutMutation_WhenFolderDoesNotExist()
    {
        // Arrange
        await SetupDatabase(44202);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);

        // Act
        var outcome = await TestEndpointHandleAsync(Request(999, FolderType.MovieFolder, PlexMediaType.Movie));
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((false, 1));
        result.Value.ShouldBeNull();
        (await db.FolderPaths.CountAsync(x => x.Id == 999, CancellationToken)).ShouldBe(0);
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<EnrichFolderPathDirectoryStatsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }

    [Test]
    [Arguments(1, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(2, FolderType.TvShowFolder, PlexMediaType.TvShow)]
    [Arguments(3, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(4, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(5, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(6, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(7, FolderType.MovieFolder, PlexMediaType.Movie)]
    [Arguments(1, FolderType.DownloadFolder, PlexMediaType.Movie)]
    public async Task ShouldRejectRoleChangeWithoutPartialWrites_WhenFolderIsCanonicalDefault(
        int folderId,
        FolderType requestedFolderType,
        PlexMediaType requestedMediaType
    )
    {
        // Arrange
        await SetupDatabase(44203);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        var control = await db.FolderPaths.SingleAsync(x => x.Id == 10, CancellationToken);
        var request = Request(folderId, requestedFolderType, requestedMediaType);

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        var afterControl = await db.FolderPaths.SingleAsync(x => x.Id == 10, CancellationToken);
        var resolved = await db.GetDefaultDestinationFolderPath(before.MediaType);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((false, 1));
        result.Value.ShouldBeNull();
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        (resolved.Id, resolved.DirectoryPath, resolved.FolderType, resolved.MediaType).ShouldBe(
            (before.Id, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        (
            afterControl.Id,
            afterControl.DisplayName,
            afterControl.DirectoryPath,
            afterControl.FolderType,
            afterControl.MediaType
        ).ShouldBe((control.Id, control.DisplayName, control.DirectoryPath, control.FolderType, control.MediaType));
    }

    [Test]
    [Arguments(IntegrationType.Sonarr, FolderType.MovieFolder, PlexMediaType.Movie, false)]
    [Arguments(IntegrationType.Radarr, FolderType.MovieFolder, PlexMediaType.Movie, false)]
    [Arguments(IntegrationType.Sonarr, FolderType.DownloadFolder, PlexMediaType.None, true)]
    [Arguments(IntegrationType.Radarr, FolderType.DownloadFolder, PlexMediaType.None, true)]
    [Arguments(IntegrationType.Sonarr, FolderType.DownloadFolder, PlexMediaType.Movie, true)]
    [Arguments(IntegrationType.Radarr, FolderType.DownloadFolder, PlexMediaType.Movie, true)]
    public async Task ShouldPreserveIntegrationDownloadRole_WhenAssignedFolderIsEdited(
        IntegrationType integrationType,
        FolderType requestedFolderType,
        PlexMediaType requestedMediaType,
        bool accepted
    )
    {
        // Arrange
        var (db, identity) = await SetupAssignedDownloadFolderAsync(integrationType);
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        var beforeResolved = await db.GetDownloadFolder(identity);
        beforeResolved.Id.ShouldBe(11);
        var request = Request(11, requestedFolderType, requestedMediaType);
        if (accepted)
            SetupDirectoryStats(11);

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        var resolved = await db.GetDownloadFolder(identity);
        var assignedId =
            integrationType == IntegrationType.Sonarr
                ? await db.SonarrIntegrations.Select(x => x.DownloadFolderId).SingleAsync(CancellationToken)
                : await db.RadarrIntegrations.Select(x => x.DownloadFolderId).SingleAsync(CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(accepted ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((accepted, accepted ? 0 : 1));
        var expected = accepted
            ? (11, "Changed name", "/tmp/folder-role-new", requestedFolderType, requestedMediaType)
            : (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType);
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(expected);
        (resolved.Id, resolved.DisplayName, resolved.DirectoryPath, resolved.FolderType, resolved.MediaType).ShouldBe(
            expected
        );
        assignedId.ShouldBe(11);
        if (accepted)
        {
            var value = result.Value.ShouldNotBeNull();
            (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(expected);
            Mock.Mock<ICommandExecutor>().Verify();
        }
        else
            result.Value.ShouldBeNull();
    }

    [Test]
    [Arguments(FolderType.TvShowFolder, PlexMediaType.TvShow, false, true, PlexServerDeletionState.Active)]
    [Arguments(FolderType.MovieFolder, PlexMediaType.Movie, true, true, PlexServerDeletionState.Active)]
    [Arguments(FolderType.TvShowFolder, PlexMediaType.TvShow, false, false, PlexServerDeletionState.Active)]
    [Arguments(FolderType.MovieFolder, PlexMediaType.Movie, true, false, PlexServerDeletionState.Active)]
    [Arguments(FolderType.TvShowFolder, PlexMediaType.TvShow, false, true, PlexServerDeletionState.Pending)]
    [Arguments(FolderType.DownloadFolder, PlexMediaType.None, false, false, PlexServerDeletionState.Failed)]
    public async Task ShouldPreserveLibraryDestinationRole_WhenAssignedFolderIsEdited(
        FolderType requestedFolderType,
        PlexMediaType requestedMediaType,
        bool accepted,
        bool libraryEnabled,
        PlexServerDeletionState serverState
    )
    {
        // Arrange
        await SetupDatabase(44205, options => options.PlexMovieLibraryCount = 1);
        var db = IDbContext;
        db.FolderPaths.Add(NewFolder(11, FolderType.MovieFolder, PlexMediaType.Movie));
        await db.SaveChangesAsync(CancellationToken);
        var libraryId = await db
            .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);
        await db
            .PlexLibraries.Where(x => x.Id == libraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.DefaultDestinationId, 11), CancellationToken);
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        (await db.GetDestinationFolder(libraryId)).ShouldNotBeNull().Id.ShouldBe(11);
        await db
            .PlexLibraries.Where(x => x.Id == libraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, libraryEnabled), CancellationToken);
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        await db
            .PlexServers.Where(x => x.Id == serverId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.DeletionState, serverState), CancellationToken);
        (await db.PlexLibraries.AnyAsync(x => x.Id == libraryId, CancellationToken)).ShouldBe(
            libraryEnabled && serverState == PlexServerDeletionState.Active
        );
        if (accepted)
            SetupDirectoryStats(11);

        // Act
        var outcome = await TestEndpointHandleAsync(Request(11, requestedFolderType, requestedMediaType));
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        var assignment = await db
            .PlexLibraries.IgnoreQueryFilters()
            .Where(x => x.Id == libraryId)
            .Select(x => new { x.DefaultDestinationId, x.IsEnabled })
            .SingleAsync(CancellationToken);
        await db
            .PlexServers.IgnoreQueryFilters()
            .Where(x => x.Id == serverId)
            .ExecuteUpdateAsync(
                x => x.SetProperty(s => s.DeletionState, PlexServerDeletionState.Active),
                CancellationToken
            );
        await db
            .PlexLibraries.IgnoreIsEnabledFilter()
            .Where(x => x.Id == libraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, true), CancellationToken);
        var resolved = (await db.GetDestinationFolder(libraryId)).ShouldNotBeNull();

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(accepted ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((accepted, accepted ? 0 : 1));
        var expected = accepted
            ? (11, "Changed name", "/tmp/folder-role-new", FolderType.MovieFolder, PlexMediaType.Movie)
            : (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType);
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(expected);
        (resolved.Id, resolved.DisplayName, resolved.DirectoryPath, resolved.FolderType, resolved.MediaType).ShouldBe(
            expected
        );
        (assignment.DefaultDestinationId, assignment.IsEnabled).ShouldBe((11, libraryEnabled));
        if (accepted)
        {
            var value = result.Value.ShouldNotBeNull();
            (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(expected);
            Mock.Mock<ICommandExecutor>().Verify();
        }
        else
        {
            result.Value.ShouldBeNull();
            result
                .Errors.ShouldHaveSingleItem()
                .Message.ShouldBe("The folder role is required by a default or assigned owner.");
            Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
            Mock.Mock<ITelemetry>()
                .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), It.IsAny<TelemetryAction>()), Times.Never);
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldMergeIndependentEdits_WhenAnotherWriterChangesTheOtherFieldDuringEnrichment(bool rename)
    {
        // Arrange
        await SetupDatabase(44213);
        using var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        const string name = "Renamed movies";
        const string directory = "/tmp/moved-movies";
        var request = Request(
            before.Id,
            before.FolderType,
            before.MediaType,
            rename ? name : before.DisplayName,
            rename ? before.DirectoryPath : directory
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<EnrichFolderPathDirectoryStatsCommand>(), CancellationToken))
            .Returns(
                async (EnrichFolderPathDirectoryStatsCommand command, CancellationToken token) =>
                {
                    using var writer = IDbContext;
                    var target = writer.FolderPaths.Where(x => x.Id == before.Id);
                    var changed = rename
                        ? await target.ExecuteUpdateAsync(s => s.SetProperty(x => x.DirectoryPath, directory), token)
                        : await target.ExecuteUpdateAsync(s => s.SetProperty(x => x.DisplayName, name), token);
                    changed.ShouldBe(1);
                    return Result.Ok<List<FolderPathStorageObservation>>([
                        new(command.FolderPaths.Single(), true, 10, 20, FolderPathHealth.Writable),
                    ]);
                }
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.Value.ShouldNotBeNull().Id).ShouldBe((true, 0, before.Id));
        var saved = await db.FolderPaths.SingleAsync(x => x.Id == before.Id, CancellationToken);
        (saved.DisplayName, saved.DirectoryPath, saved.FolderType, saved.MediaType).ShouldBe(
            (name, directory, before.FolderType, before.MediaType)
        );
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments("library")]
    [Arguments("sonarr")]
    [Arguments("radarr")]
    [Arguments("repurposed")]
    [Arguments("deleted")]
    public async Task ShouldNotOverwriteCompetingChanges_WhenFolderChangesDuringEnrichment(string change)
    {
        // Arrange
        await SetupDatabase(44212, options =>
        {
            options.PlexMovieLibraryCount = 1;
            options.SonarrIntegrationCount = 1;
            options.RadarrIntegrationCount = 1;
        });
        var db = IDbContext;
        var original = change is "sonarr" or "radarr"
            ? NewFolder(11, FolderType.DownloadFolder, PlexMediaType.None)
            : NewFolder(11, FolderType.MovieFolder, PlexMediaType.Movie);
        db.FolderPaths.Add(original);
        await db.SaveChangesAsync(CancellationToken);
        var library = await db.PlexLibraries.SingleAsync(x => x.Type == PlexMediaType.Movie, CancellationToken);
        var sonarr = await db.SonarrIntegrations.SingleAsync(CancellationToken);
        var radarr = await db.RadarrIntegrations.SingleAsync(CancellationToken);
        library.DefaultDestinationId.ShouldBeNull();
        (await db.GetDestinationFolder(library.Id)).ShouldNotBeNull().Id.ShouldBe(2);
        (sonarr.DownloadFolderId, radarr.DownloadFolderId).ShouldBe((1, 1));
        var request =
            change == "repurposed"
                ? Request(11, FolderType.MovieFolder, PlexMediaType.Movie)
                : Request(11, FolderType.TvShowFolder, PlexMediaType.TvShow);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(c =>
                        c.FolderPaths.Count == 1 && c.FolderPaths[0].Id == 11
                    ),
                    CancellationToken
                )
            )
            .Returns(
                async (EnrichFolderPathDirectoryStatsCommand command, CancellationToken token) =>
                {
                    var writer = IDbContext;
                    var target = writer.FolderPaths.Where(x => x.Id == 11);
                    var affected = change switch
                    {
                        "library" => await writer
                            .PlexLibraries.Where(x => x.Id == library.Id)
                            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DefaultDestinationId, 11), token),
                        "sonarr" => await writer
                            .SonarrIntegrations.Where(x => x.Id == sonarr.Id)
                            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DownloadFolderId, 11), token),
                        "radarr" => await writer
                            .RadarrIntegrations.Where(x => x.Id == radarr.Id)
                            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DownloadFolderId, 11), token),
                        "repurposed" => await target.ExecuteUpdateAsync(
                            s =>
                                s.SetProperty(x => x.FolderType, FolderType.MusicFolder)
                                    .SetProperty(x => x.MediaType, PlexMediaType.MusicArtist),
                            token
                        ),
                        "deleted" => await target.ExecuteDeleteAsync(token),
                        _ => throw new ArgumentOutOfRangeException(nameof(change)),
                    };
                    affected.ShouldBe(1);
                    return Result.Ok<List<FolderPathStorageObservation>>([
                        new(command.FolderPaths.Single(), true, 10, 20, FolderPathHealth.Writable),
                    ]);
                }
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(
            change == "deleted" ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest
        );
        var result = outcome.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Value.ShouldBeNull();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(change == "deleted" ? "11" : "folder role");
        var persisted = IDbContext;
        var after = await persisted.FolderPaths.SingleOrDefaultAsync(x => x.Id == 11, CancellationToken);
        if (change == "deleted")
            after.ShouldBeNull();
        else
        {
            after.ShouldNotBeNull();
            (after.DisplayName, after.DirectoryPath).ShouldBe((original.DisplayName, original.DirectoryPath));
            (after.FolderType, after.MediaType).ShouldBe(
                change == "repurposed"
                    ? (FolderType.MusicFolder, PlexMediaType.MusicArtist)
                    : (original.FolderType, original.MediaType)
            );
        }
        var destinationId = await persisted
            .PlexLibraries.Where(x => x.Id == library.Id)
            .Select(x => x.DefaultDestinationId)
            .SingleAsync(CancellationToken);
        var sonarrFolderId = await persisted
            .SonarrIntegrations.Where(x => x.Id == sonarr.Id)
            .Select(x => x.DownloadFolderId)
            .SingleAsync(CancellationToken);
        var radarrFolderId = await persisted
            .RadarrIntegrations.Where(x => x.Id == radarr.Id)
            .Select(x => x.DownloadFolderId)
            .SingleAsync(CancellationToken);
        destinationId.ShouldBe(change == "library" ? 11 : library.DefaultDestinationId);
        sonarrFolderId.ShouldBe(change == "sonarr" ? 11 : 1);
        radarrFolderId.ShouldBe(change == "radarr" ? 11 : 1);
        (await persisted.GetDestinationFolder(library.Id)).ShouldNotBeNull().Id.ShouldBe(change == "library" ? 11 : 2);
        (await persisted.GetDownloadFolder(new IntegrationIdentity(IntegrationType.Sonarr, sonarr.Id))).Id.ShouldBe(
            change == "sonarr" ? 11 : 1
        );
        (await persisted.GetDownloadFolder(new IntegrationIdentity(IntegrationType.Radarr, radarr.Id))).Id.ShouldBe(
            change == "radarr" ? 11 : 1
        );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), It.IsAny<TelemetryAction>()), Times.Never);
    }

    [Test]
    public async Task ShouldAllowRoleChangeWithoutChangingOtherFolders_WhenCustomFolderIsUnassigned()
    {
        // Arrange
        await SetupDatabase(44206);
        var db = IDbContext;
        db.FolderPaths.AddRange(
            NewFolder(11, FolderType.DownloadFolder, PlexMediaType.None),
            NewFolder(12, FolderType.DownloadFolder, PlexMediaType.None)
        );
        await db.SaveChangesAsync(CancellationToken);
        var control = await db.FolderPaths.SingleAsync(x => x.Id == 12, CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].Id == 11
                        && command.FolderPaths[0].FolderType == FolderType.MovieFolder
                        && command.FolderPaths[0].MediaType == PlexMediaType.Movie
                        && command.FolderPaths[0].DisplayName == "Changed name"
                        && command.FolderPaths[0].DirectoryPath == "/tmp/folder-role-new"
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

        // Act
        var outcome = await TestEndpointHandleAsync(Request(11, FolderType.MovieFolder, PlexMediaType.Movie));
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        var afterControl = await db.FolderPaths.SingleAsync(x => x.Id == 12, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (11, "Changed name", "/tmp/folder-role-new", FolderType.MovieFolder, PlexMediaType.Movie)
        );
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (11, "Changed name", "/tmp/folder-role-new", FolderType.MovieFolder, PlexMediaType.Movie)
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
    public async Task ShouldNotReportTelemetry_WhenFolderUpdateIsUnchanged()
    {
        // Arrange
        await SetupDatabase(44207);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        var request = new UpdateFolderPathEndpointRequest
        {
            FolderPathDTO = new FolderPathDTO
            {
                Id = before.Id,
                FolderType = before.FolderType,
                MediaType = before.MediaType,
                DisplayName = before.DisplayName,
                Directory = before.DirectoryPath,
                IsValid = before.IsValid,
                IsDefault = true,
            },
        };
        SetupDirectoryStats(before.Id);

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (before.Id, before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        var after = await db.FolderPaths.SingleAsync(x => x.Id == before.Id, CancellationToken);
        (after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.DisplayName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        Mock.Mock<ITelemetry>()
            .Verify(x => x.FolderPathChanged(It.IsAny<FolderPath>(), TelemetryAction.Update), Times.Never);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldUpdatePathOnly_WhenNameAndRoleAreUnchanged()
    {
        // Arrange
        await SetupDatabase(44208);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        var control = await db.FolderPaths.SingleAsync(x => x.Id == 3, CancellationToken);
        const string newDirectory = "/tmp/folder-path-only-new";
        var request = Request(before.Id, before.FolderType, before.MediaType, before.DisplayName, newDirectory);
        SetupDirectoryStats(before.Id);
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderPathChanged(
                    It.Is<FolderPath>(folder =>
                        folder.Id == before.Id
                        && folder.DisplayName == request.FolderPathDTO.DisplayName
                        && folder.DirectoryPath == request.FolderPathDTO.Directory
                        && folder.FolderType == before.FolderType
                        && folder.MediaType == before.MediaType
                    ),
                    TelemetryAction.Update
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        var afterControl = await db.FolderPaths.SingleAsync(x => x.Id == 3, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (before.Id, before.DisplayName, newDirectory, before.FolderType, before.MediaType)
        );
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.Id, before.DisplayName, newDirectory, before.FolderType, before.MediaType)
        );
        (
            afterControl.Id,
            afterControl.DisplayName,
            afterControl.DirectoryPath,
            afterControl.FolderType,
            afterControl.MediaType
        ).ShouldBe((control.Id, control.DisplayName, control.DirectoryPath, control.FolderType, control.MediaType));
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldUpdateNameOnly_WhenPathAndRoleAreUnchanged()
    {
        // Arrange
        await SetupDatabase(44209);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        const string newName = "Renamed path";
        var request = Request(before.Id, before.FolderType, before.MediaType, newName, before.DirectoryPath);
        SetupDirectoryStats(before.Id);
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderPathChanged(
                    It.Is<FolderPath>(folder =>
                        folder.Id == before.Id
                        && folder.DisplayName == request.FolderPathDTO.DisplayName
                        && folder.DirectoryPath == request.FolderPathDTO.Directory
                        && folder.FolderType == before.FolderType
                        && folder.MediaType == before.MediaType
                    ),
                    TelemetryAction.Update
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (before.Id, newName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (before.Id, newName, before.DirectoryPath, before.FolderType, before.MediaType)
        );
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldUpdateRoleOnly_WhenCustomFolderIsUnassigned()
    {
        // Arrange
        await SetupDatabase(44210);
        var db = IDbContext;
        db.FolderPaths.AddRange(
            NewFolder(11, FolderType.DownloadFolder, PlexMediaType.None),
            NewFolder(12, FolderType.DownloadFolder, PlexMediaType.None)
        );
        await db.SaveChangesAsync(CancellationToken);
        var before = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        var control = await db.FolderPaths.SingleAsync(x => x.Id == 12, CancellationToken);
        var request = Request(
            11,
            FolderType.MovieFolder,
            PlexMediaType.Movie,
            before.DisplayName,
            before.DirectoryPath
        );
        SetupDirectoryStats(11);
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.FolderPathChanged(
                    It.Is<FolderPath>(folder =>
                        folder.Id == 11
                        && folder.FolderType == FolderType.MovieFolder
                        && folder.MediaType == PlexMediaType.Movie
                        && folder.DisplayName == before.DisplayName
                        && folder.DirectoryPath == before.DirectoryPath
                    ),
                    TelemetryAction.Update
                )
            )
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);
        var after = await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken);
        var afterControl = await db.FolderPaths.SingleAsync(x => x.Id == 12, CancellationToken);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.DisplayName, value.Directory, value.FolderType, value.MediaType).ShouldBe(
            (11, before.DisplayName, before.DirectoryPath, FolderType.MovieFolder, PlexMediaType.Movie)
        );
        (after.Id, after.DisplayName, after.DirectoryPath, after.FolderType, after.MediaType).ShouldBe(
            (11, before.DisplayName, before.DirectoryPath, FolderType.MovieFolder, PlexMediaType.Movie)
        );
        (
            afterControl.Id,
            afterControl.DisplayName,
            afterControl.DirectoryPath,
            afterControl.FolderType,
            afterControl.MediaType
        ).ShouldBe((control.Id, control.DisplayName, control.DirectoryPath, control.FolderType, control.MediaType));
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(2)]
    [Arguments(11)]
    public async Task ShouldNotPersistOrReportTelemetry_WhenDirectoryStatsFail(int id)
    {
        // Arrange
        await SetupDatabase(44211);
        var db = IDbContext;
        db.FolderPaths.AddRange(
            NewFolder(11, FolderType.DownloadFolder, PlexMediaType.None),
            NewFolder(12, FolderType.DownloadFolder, PlexMediaType.None)
        );
        await db.SaveChangesAsync(CancellationToken);
        var before = await ReadConfiguration();
        var request = Request(id, FolderType.MovieFolder, PlexMediaType.Movie);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1
                        && command.FolderPaths[0].Id == id
                        && command.FolderPaths[0].FolderType == FolderType.MovieFolder
                        && command.FolderPaths[0].MediaType == PlexMediaType.Movie
                        && command.FolderPaths[0].DirectoryPath == "/tmp/folder-role-new"
                        && command.FolderPaths[0].DisplayName == "Changed name"
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Fail<List<FolderPathStorageObservation>>("Directory stats failed"))
            .Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count).ShouldBe((false, 1));
        result.Errors.Single().Message.ShouldBe("Directory stats failed");
        result.Value.ShouldBeNull();
        (await ReadConfiguration()).ShouldBe(before);
        (await db.GetDefaultDestinationFolderPath(PlexMediaType.Movie)).Id.ShouldBe(2);
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();

        async Task<(int, string, string, FolderType, PlexMediaType)[]> ReadConfiguration()
        {
            using var read = IDbContext;
            var folders = await read.FolderPaths.OrderBy(x => x.Id).ToListAsync(CancellationToken);
            return folders.Select(x => (x.Id, x.DisplayName, x.DirectoryPath, x.FolderType, x.MediaType)).ToArray();
        }
    }

    private void SetupDirectoryStats(int folderId)
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<EnrichFolderPathDirectoryStatsCommand>(command =>
                        command.FolderPaths.Count == 1 && command.FolderPaths[0].Id == folderId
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
    }

    private static FolderPath NewFolder(int id, FolderType folderType, PlexMediaType mediaType) =>
        new()
        {
            Id = id,
            DisplayName = "Original name",
            DirectoryPath = "/tmp/folder-role-old",
            FolderType = folderType,
            MediaType = mediaType,
        };

    private static UpdateFolderPathEndpointRequest Request(
        int id,
        FolderType folderType,
        PlexMediaType mediaType,
        string displayName = "Changed name",
        string directory = "/tmp/folder-role-new"
    ) =>
        new()
        {
            FolderPathDTO = new FolderPathDTO
            {
                Id = id,
                DisplayName = displayName,
                Directory = directory,
                FolderType = folderType,
                MediaType = mediaType,
                IsDefault = false,
                IsValid = true,
            },
        };

    private async Task<(IReaparrDbContext Db, IntegrationIdentity Identity)> SetupAssignedDownloadFolderAsync(
        IntegrationType integrationType
    )
    {
        await SetupDatabase(44204, options =>
        {
            options.SonarrIntegrationCount = integrationType == IntegrationType.Sonarr ? 1 : 0;
            options.RadarrIntegrationCount = integrationType == IntegrationType.Radarr ? 1 : 0;
        });
        var db = IDbContext;
        db.FolderPaths.Add(NewFolder(11, FolderType.DownloadFolder, PlexMediaType.None));
        await db.SaveChangesAsync(CancellationToken);
        Guid integrationId;
        if (integrationType == IntegrationType.Sonarr)
        {
            integrationId = await db.SonarrIntegrations.Select(x => x.Id).SingleAsync(CancellationToken);
            await db.SonarrIntegrations.ExecuteUpdateAsync(
                x => x.SetProperty(y => y.DownloadFolderId, 11),
                CancellationToken
            );
        }
        else
        {
            integrationId = await db.RadarrIntegrations.Select(x => x.Id).SingleAsync(CancellationToken);
            await db.RadarrIntegrations.ExecuteUpdateAsync(
                x => x.SetProperty(y => y.DownloadFolderId, 11),
                CancellationToken
            );
        }
        return (db, new IntegrationIdentity(integrationType, integrationId));
    }
}
