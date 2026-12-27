namespace Reaparr.Application.UnitTests;

public class CreateSonarrIntegrationEndpointUnitTests
    : BaseEndpointUnitTest<
        CreateSonarrIntegrationEndpoint,
        CreateSonarrIntegrationRequest,
        ResultDTO<SonarrIntegrationDTO>
    >
{
    [Test]
    public async Task ShouldCreateNormalizedIntegration_WhenRequestIsUnique()
    {
        // Arrange
        await SetupDatabase(62601);
        var request = new CreateSonarrIntegrationRequest
        {
            Name = " Sonarr Main ",
            Url = " https://sonarr.example.com/ ",
            ApiKey = " sonarr-key ",
            Category = " reaparr-tv ",
            DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response!;
        var integration = await IDbContext.SonarrIntegrations.SingleAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status201Created);
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var created = result.Value.ShouldNotBeNull();
        created.Id.ShouldBe(integration.Id);
        (created.Name, created.Url, created.ApiKey, created.Category, created.DownloadFolderId).ShouldBe(
            ("Sonarr Main", "https://sonarr.example.com", "sonarr-key", "reaparr-tv", 1)
        );
        integration.SonarrApiKey.ShouldBe("sonarr-key");
        integration.DisplayName.ShouldBe("Sonarr Main");
        integration.BaseUrl.ShouldBe("https://sonarr.example.com");
        integration.Category.ShouldBe("reaparr-tv");
        integration.DownloadFolderId.ShouldBe(FolderTypeDefaults.DefaultDownloadFolderId);
        integration.ProvisioningState.ShouldBe(IntegrationProvisioningState.Unconfigured);
        integration.QBittorrentApiKey.ShouldStartWith("qbt_");
        integration.QBittorrentApiKey.Length.ShouldBe(32);
        integration.TorznabApiKey.Length.ShouldBe(32);
        integration.TorznabApiKey.ShouldNotBe(integration.QBittorrentApiKey);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.IntegrationChanged(
                        It.Is<SonarrIntegration>(i => i.Id == integration.Id),
                        TelemetryAction.Create,
                        false
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(3)]
    [Arguments(999)]
    public async Task ShouldNotCreateIntegration_WhenDownloadFolderIsADestinationOrMissing(int folderId)
    {
        // Arrange
        await SetupDatabase(62611);
        var db = IDbContext;
        (
            await db.FolderPaths.Where(x => x.Id == folderId).Select(x => x.FolderType).ToListAsync(CancellationToken)
        ).ShouldBe(folderId == 3 ? [FolderType.TvShowFolder] : []);
        var request = new CreateSonarrIntegrationRequest
        {
            Name = "Sonarr",
            Url = "https://sonarr.example.com",
            ApiKey = "sonarr-key",
            Category = "tv",
            DownloadFolderId = folderId,
        };

        // Act
        var outcome = await TestEndpointHandleAsync(request);

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var result = outcome.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Value.ShouldBeNull();
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("The selected download folder is invalid.");
        (await IDbContext.SonarrIntegrations.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.IntegrationChanged(It.IsAny<SonarrIntegration>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments("name")]
    [Arguments("url")]
    [Arguments("category")]
    public async Task ShouldReturnBadRequest_WhenIntegrationConflicts(string conflict)
    {
        // Arrange
        await SetupDatabase(62602);
        var dbContext = IDbContext;
        dbContext.SonarrIntegrations.Add(
            new SonarrIntegration
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000062602"),
                DisplayName = "Existing Sonarr",
                BaseUrl = "https://existing-sonarr.example.com",
                SonarrApiKey = "existing-key",
                QBittorrentApiKey = IntegrationApiKeyGenerator.GenerateQBittorrentApiKey(),
                TorznabApiKey = IntegrationApiKeyGenerator.GenerateTorznabApiKey(),
                Category = "reaparr-tv",
                DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
                ProvisioningState = IntegrationProvisioningState.Unconfigured,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var request = new CreateSonarrIntegrationRequest
        {
            Name = conflict == "name" ? " Existing Sonarr " : "New Sonarr",
            Url = conflict == "url" ? " https://existing-sonarr.example.com/ " : "https://new-sonarr.example.com",
            ApiKey = "new-key",
            Category = conflict == "category" ? " reaparr-tv " : "new-category",
            DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response!;

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        result.IsSuccess.ShouldBeFalse();
        result.Value.ShouldBeNull();
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldBe("A Sonarr integration with the same name, URL, or category already exists.");
        var retained = await IDbContext.SonarrIntegrations.SingleAsync(CancellationToken);
        (retained.Id, retained.DisplayName, retained.BaseUrl, retained.Category, retained.SonarrApiKey).ShouldBe(
            (
                Guid.Parse("00000000-0000-0000-0000-000000062602"),
                "Existing Sonarr",
                "https://existing-sonarr.example.com",
                "reaparr-tv",
                "existing-key"
            )
        );
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.IntegrationChanged(It.IsAny<SonarrIntegration>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }
}
