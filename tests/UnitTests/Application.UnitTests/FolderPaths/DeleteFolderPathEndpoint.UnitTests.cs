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
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRefuseDeletionWithoutChangingLibraryAssignment_WhenDestinationIsAssigned(bool enabled)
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

        // Act
        var outcome = await TestEndpointHandleAsync(new DeleteFolderPathEndpointRequest(11));

        // Assert
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var response = outcome.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.ShouldHaveSingleItem().Message.ShouldContain("Plex library");
        var retained = await db
            .PlexLibraries.IgnoreIsEnabledFilter()
            .SingleAsync(x => x.Id == libraryId, CancellationToken);
        (retained.DefaultDestinationId, retained.IsEnabled).ShouldBe((11, enabled));
        (await db.FolderPaths.SingleAsync(x => x.Id == 11, CancellationToken)).DirectoryPath.ShouldBe("/movies/custom");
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
