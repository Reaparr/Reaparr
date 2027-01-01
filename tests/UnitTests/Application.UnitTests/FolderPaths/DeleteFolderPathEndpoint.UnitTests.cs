using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class DeleteFolderPathEndpointUnitTests
    : BaseEndpointUnitTest<DeleteFolderPathEndpoint, DeleteFolderPathEndpointRequest, BaseResultDTO>
{
    [Test]
    public async Task ShouldReportDeletedRecordWithoutDeletingFiles_WhenFolderPathIsDeleted()
    {
        // Arrange
        await SetupDatabase(44209);
        var db = IDbContext;
        var retainedIds = await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        db.FolderPaths.Add(
            new FolderPath
            {
                Id = 11,
                FolderType = FolderType.MovieFolder,
                MediaType = PlexMediaType.Movie,
                DisplayName = "Delete target",
                DirectoryPath = "/tmp/delete-target",
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var control = await db.FolderPaths.SingleAsync(x => x.Id == 2, CancellationToken);
        Mock.Mock<ITelemetry>().Setup(x => x.FolderPathDeleted(11, 1)).Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(11));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = outcome.Response.ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count).ShouldBe((true, 0));
        (await db.FolderPaths.AnyAsync(x => x.Id == 11, CancellationToken)).ShouldBeFalse();
        var retained = await db.FolderPaths.SingleAsync(x => x.Id == control.Id, CancellationToken);
        (retained.Id, retained.DisplayName, retained.DirectoryPath).ShouldBe(
            (control.Id, control.DisplayName, control.DirectoryPath)
        );
        (await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(
            retainedIds
        );
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, "pending")]
    [Arguments(PlexMediaType.OtherVideos, "pending")]
    [Arguments(PlexMediaType.Movie, "pinned")]
    [Arguments(PlexMediaType.Movie, "saved-pinned")]
    [Arguments(PlexMediaType.Movie, "saved-retained")]
    [Arguments(PlexMediaType.Movie, "completed")]
    [Arguments(PlexMediaType.Movie, "retained")]
    public async Task ShouldBlockDeletionOnlyWhileDownloadNeedsSelectedFolder(PlexMediaType type, string scenario)
    {
        var movie = type == PlexMediaType.Movie;
        await SetupDatabase(44217, config =>
        {
            config.PlexMovieLibraryCount = config.MovieDownloadTasksCount = movie ? 1 : 0;
            config.PlexOtherVideoLibraryCount =
                config.OtherVideoDownloadTasksCount =
                config.OtherVideoFileDownloadTasksCount =
                    movie ? 0 : 1;
        });
        var db = IDbContext;
        var folder = new FolderPath(
            movie ? FolderType.MovieFolder : FolderType.OtherVideosFolder,
            "Selected",
            "/media/selected"
        )
        {
            Id = 11,
            MediaType = type,
        };
        db.FolderPaths.Add(folder);
        await db.SaveChangesAsync(CancellationToken);
        DownloadTaskFileBase file = movie
            ? await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)
            : await db.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
        file.DestinationFolderPathId = folder.Id;
        var directoryMeta = file.DirectoryMeta with
        {
            DestinationRootPath = scenario is "pinned" or "saved-pinned" or "saved-retained"
                ? folder.DirectoryPath
                : string.Empty,
            DestinationSource = scenario is "saved-pinned" or "saved-retained"
                ? DownloadDestinationSource.SavedFolder
                : DownloadDestinationSource.Legacy,
            KeepCompletedInDownloadFolder = scenario is "retained" or "saved-retained",
        };
        db.Entry(file).CurrentValues.SetValues(new { DirectoryMeta = directoryMeta });
        file.DownloadStatus =
            scenario == "completed" ? DownloadStatus.Completed
            : scenario == "saved-pinned" ? DownloadStatus.Paused
            : DownloadStatus.Queued;
        db.Entry(file).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = file.ToKey();
        var pending = scenario is "pending" or "saved-pinned";
        var initial = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        initial.DestinationFolderPathId.ShouldBe(11);
        initial.DirectoryMeta.ShouldBe(directoryMeta);
        (await db.GetDestinationFolder(file.PlexLibraryId))
            .ShouldNotBeNull()
            .Id.ShouldBe(type.ToDefaultDestinationFolderId());
        if (!pending)
            Mock.Mock<ITelemetry>().Setup(x => x.FolderPathDeleted(11, 1)).Verifiable(Times.Once());

        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(11));

        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(pending ? StatusCodes.Status400BadRequest : StatusCodes.Status200OK);
        var response = outcome.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBe(!pending);
        if (pending)
            response.Errors.ShouldHaveSingleItem().Message.ShouldContain("pending download");
        else
            response.Errors.ShouldBeEmpty();
        using var read = IDbContext;
        (
            await read.FolderPaths.AnyAsync(
                x => x.Id == 11 && x.DirectoryPath == folder.DirectoryPath,
                CancellationToken
            )
        ).ShouldBe(pending);
        var saved = (await read.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        saved.DownloadStatus.ShouldBe(file.DownloadStatus);
        saved.DirectoryMeta.ShouldBe(directoryMeta);
        if (pending)
            saved.DestinationFolderPathId.ShouldBe(11);
        (await read.GetDestinationFolder(file.PlexLibraryId))
            .ShouldNotBeNull()
            .Id.ShouldBe(type.ToDefaultDestinationFolderId());
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRollbackDeletionWithoutReportingTelemetry_WhenDeleteFails()
    {
        // Arrange
        await SetupDatabase(44216, config => config.PlexMovieLibraryCount = 1);
        await using var db = (ReaparrDbContext)IDbContext;
        var target = new FolderPath(FolderType.MovieFolder, "Delete target", "/movies/shared")
        {
            Id = 11,
            MediaType = PlexMediaType.Movie,
        };
        var control = new FolderPath(FolderType.MovieFolder, "Assigned", "/movies/shared")
        {
            Id = 12,
            MediaType = PlexMediaType.Movie,
        };
        db.FolderPaths.AddRange(target, control);
        await db.SaveChangesAsync(CancellationToken);
        var libraryId = await db
            .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);
        await db
            .PlexLibraries.Where(x => x.Id == libraryId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DefaultDestinationId, control.Id), CancellationToken);
        var table = db.Model.FindEntityType(typeof(FolderPath))!.GetTableName()!;
        // FAIL keeps the deletion in the transaction until the endpoint rolls it back.
        var sql =
            $"CREATE TRIGGER RejectFolderDelete AFTER DELETE ON \"{table}\" WHEN OLD.Id = 11 BEGIN SELECT RAISE(FAIL, 'folder write failed'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        await AssertFoldersAsync();

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(target.Id));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var response = outcome.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.ShouldHaveSingleItem().Message.ShouldContain("folder write failed");
        await AssertFoldersAsync();
        Mock.Mock<ITelemetry>().Verify(x => x.FolderPathDeleted(It.IsAny<int>(), It.IsAny<int>()), Times.Never());

        async Task AssertFoldersAsync()
        {
            using var read = IDbContext;
            var rows = await read
                .FolderPaths.Where(x => x.Id == 11 || x.Id == 12)
                .OrderBy(x => x.Id)
                .ToListAsync(CancellationToken);
            rows.Select(x => (x.Id, x.DisplayName, x.DirectoryPath, x.FolderType, x.MediaType))
                .ShouldBe([
                    (11, "Delete target", "/movies/shared", FolderType.MovieFolder, PlexMediaType.Movie),
                    (12, "Assigned", "/movies/shared", FolderType.MovieFolder, PlexMediaType.Movie),
                ]);
            (
                await read.PlexLibraries.SingleAsync(x => x.Id == libraryId, CancellationToken)
            ).DefaultDestinationId.ShouldBe(12);
        }
    }

    [Test]
    [Arguments(true, PlexServerDeletionState.Active)]
    [Arguments(false, PlexServerDeletionState.Active)]
    [Arguments(true, PlexServerDeletionState.Pending)]
    [Arguments(false, PlexServerDeletionState.Failed)]
    public async Task ShouldRefuseDeletionWithoutChangingLibraryAssignment_WhenDestinationIsAssigned(
        bool enabled,
        PlexServerDeletionState serverState
    )
    {
        // Arrange
        await SetupDatabase(44211, o => o.PlexMovieLibraryCount = 1);
        using var db = IDbContext;
        db.FolderPaths.Add(
            new FolderPath
            {
                Id = 11,
                FolderType = FolderType.MovieFolder,
                MediaType = PlexMediaType.Movie,
                DisplayName = "Assigned movies",
                DirectoryPath = "/movies/custom",
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var libraryId = await db
            .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
            .Select(x => x.Id)
            .SingleAsync(CancellationToken);
        await db
            .PlexLibraries.Where(x => x.Id == libraryId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.DefaultDestinationId, 11).SetProperty(x => x.IsEnabled, enabled),
                CancellationToken
            );

        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        await db
            .PlexServers.Where(x => x.Id == serverId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletionState, serverState), CancellationToken);
        (await db.PlexLibraries.AnyAsync(x => x.Id == libraryId, CancellationToken)).ShouldBe(
            enabled && serverState == PlexServerDeletionState.Active
        );

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(11));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var response = outcome.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.ShouldHaveSingleItem().Message.ShouldContain("Plex library");
        var retained = await db
            .PlexLibraries.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == libraryId, CancellationToken);
        (retained.PlexServerId, retained.DefaultDestinationId, retained.IsEnabled).ShouldBe((serverId, 11, enabled));
        await db
            .PlexServers.IgnoreQueryFilters()
            .Where(x => x.Id == serverId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Active),
                CancellationToken
            );
        await db
            .PlexLibraries.IgnoreIsEnabledFilter()
            .Where(x => x.Id == libraryId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, true), CancellationToken);
        var folder = (await db.GetDestinationFolder(libraryId)).ShouldNotBeNull();
        (folder.Id, folder.DirectoryPath, folder.FolderType, folder.MediaType).ShouldBe(
            (11, "/movies/custom", FolderType.MovieFolder, PlexMediaType.Movie)
        );
        Mock.Mock<ITelemetry>().Verify(x => x.FolderPathDeleted(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Test]
    [Arguments(IntegrationType.Radarr)]
    [Arguments(IntegrationType.Sonarr)]
    public async Task ShouldRefuseDeletionWithoutChangingDownloadFolder_WhenIntegrationIsAssigned(IntegrationType owner)
    {
        // Arrange
        await SetupDatabase(44212, o =>
        {
            o.RadarrIntegrationCount = owner == IntegrationType.Radarr ? 1 : 0;
            o.SonarrIntegrationCount = owner == IntegrationType.Sonarr ? 1 : 0;
        });
        using var db = IDbContext;
        db.FolderPaths.Add(
            new FolderPath
            {
                Id = 11,
                FolderType = FolderType.DownloadFolder,
                MediaType = PlexMediaType.None,
                DisplayName = "Assigned downloads",
                DirectoryPath = "/downloads/custom",
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var id =
            owner == IntegrationType.Radarr
                ? await db.RadarrIntegrations.Select(x => x.Id).SingleAsync(CancellationToken)
                : await db.SonarrIntegrations.Select(x => x.Id).SingleAsync(CancellationToken);
        if (owner == IntegrationType.Radarr)
            await db.RadarrIntegrations.ExecuteUpdateAsync(
                s => s.SetProperty(x => x.DownloadFolderId, 11),
                CancellationToken
            );
        else
            await db.SonarrIntegrations.ExecuteUpdateAsync(
                s => s.SetProperty(x => x.DownloadFolderId, 11),
                CancellationToken
            );

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(11));

        // Assert
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var response = outcome.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.ShouldHaveSingleItem().Message.ShouldContain(owner.ToString());
        var folder = await db.GetDownloadFolder(new IntegrationIdentity(owner, id));
        (folder.Id, folder.DirectoryPath).ShouldBe((11, "/downloads/custom"));
        Mock.Mock<ITelemetry>().Verify(x => x.FolderPathDeleted(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Test]
    public async Task ShouldReportNoOp_WhenFolderPathDoesNotExist()
    {
        // Arrange
        await SetupDatabase(44210);
        var db = IDbContext;
        var before = await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        before.ShouldNotContain(999);
        Mock.Mock<ITelemetry>().Setup(x => x.FolderPathDeleted(999, 0)).Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(999));

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = outcome.Response.ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count).ShouldBe((true, 0));
        (await db.FolderPaths.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(before);
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(1)]
    [Arguments(9)]
    [Arguments(10)]
    public async Task ShouldRejectReservedFolderPathWithoutDeleting_WhenIdIsDefault(int folderId)
    {
        // Arrange
        await SetupDatabase(44213);
        var db = IDbContext;
        var before = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(folderId));

        // Assert
        outcome.HasValidator.ShouldBeTrue();
        outcome.IsValid.ShouldBeFalse();
        outcome.ValidationErrors.Single().PropertyName.ShouldBe(nameof(DeleteFolderPathEndpointRequest.Id));
        outcome.Response.ShouldBeNull();
        outcome.Endpoint.HttpContext.Response.Body.Length.ShouldBe(0);
        var retained = await db.FolderPaths.SingleAsync(x => x.Id == folderId, CancellationToken);
        (retained.Id, retained.DisplayName, retained.DirectoryPath).ShouldBe(
            (before.Id, before.DisplayName, before.DirectoryPath)
        );
        Mock.Mock<ITelemetry>().Verify(x => x.FolderPathDeleted(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Test]
    public async Task ShouldPreserveBothAssignments_WhenIntegrationsShareADownloadFolder()
    {
        // Arrange
        await SetupDatabase(44215, o =>
        {
            o.RadarrIntegrationCount = 1;
            o.SonarrIntegrationCount = 1;
        });
        using var db = IDbContext;
        db.FolderPaths.Add(
            new FolderPath
            {
                Id = 11,
                FolderType = FolderType.DownloadFolder,
                MediaType = PlexMediaType.None,
                DisplayName = "Both arrs",
                DirectoryPath = "/downloads/both",
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        await db.RadarrIntegrations.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.DownloadFolderId, 11),
            CancellationToken
        );
        await db.SonarrIntegrations.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.DownloadFolderId, 11),
            CancellationToken
        );

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(11));

        // Assert
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var response = outcome.Response.ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count).ShouldBe((false, 1));
        response.Errors.Single().Message.ShouldContain("integration");
        (await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken)).DirectoryPath.ShouldBe(
            "/downloads/both"
        );
        (await db.RadarrIntegrations.SingleAsync(CancellationToken)).DownloadFolderId.ShouldBe(11);
        (await db.SonarrIntegrations.SingleAsync(CancellationToken)).DownloadFolderId.ShouldBe(11);
        Mock.Mock<ITelemetry>().Verify(x => x.FolderPathDeleted(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }
}
