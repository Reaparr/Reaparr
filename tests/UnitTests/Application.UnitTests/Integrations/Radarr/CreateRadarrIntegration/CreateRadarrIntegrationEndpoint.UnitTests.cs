namespace Reaparr.Application.UnitTests;

public class CreateRadarrIntegrationEndpointUnitTests
    : BaseEndpointUnitTest<
        CreateRadarrIntegrationEndpoint,
        CreateRadarrIntegrationRequest,
        ResultDTO<RadarrIntegrationDTO>
    >
{
    [Test]
    public async Task ShouldCreateNormalizedIntegration_WhenRequestIsUnique()
    {
        // Arrange
        await SetupDatabase(55301);
        var request = new CreateRadarrIntegrationRequest
        {
            Name = " Radarr Main ",
            Url = " https://radarr.example.com/ ",
            ApiKey = " radarr-key ",
            Category = " reaparr-movies ",
            DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response!;
        var integration = await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status201Created);
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var created = result.Value.ShouldNotBeNull();
        created.Id.ShouldBe(integration.Id);
        (created.Name, created.Url, created.ApiKey, created.Category, created.DownloadFolderId).ShouldBe(
            ("Radarr Main", "https://radarr.example.com", "radarr-key", "reaparr-movies", 1)
        );
        integration.RadarrApiKey.ShouldBe("radarr-key");
        integration.DisplayName.ShouldBe("Radarr Main");
        integration.BaseUrl.ShouldBe("https://radarr.example.com");
        integration.Category.ShouldBe("reaparr-movies");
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
                        It.Is<RadarrIntegration>(i => i.Id == integration.Id),
                        TelemetryAction.Create,
                        false
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(2)]
    [Arguments(999)]
    public async Task ShouldNotCreateIntegration_WhenDownloadFolderIsADestinationOrMissing(int folderId)
    {
        // Arrange
        await SetupDatabase(55311);
        var db = IDbContext;
        (
            await db.FolderPaths.Where(x => x.Id == folderId).Select(x => x.FolderType).ToListAsync(CancellationToken)
        ).ShouldBe(folderId == 2 ? [FolderType.MovieFolder] : []);
        var request = new CreateRadarrIntegrationRequest
        {
            Name = "Radarr",
            Url = "https://radarr.example.com",
            ApiKey = "radarr-key",
            Category = "movies",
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
        (await IDbContext.RadarrIntegrations.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.IntegrationChanged(It.IsAny<RadarrIntegration>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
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
        await SetupDatabase(55302);
        var dbContext = IDbContext;
        dbContext.RadarrIntegrations.Add(
            new RadarrIntegration
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000055302"),
                DisplayName = "Existing Radarr",
                BaseUrl = "https://existing-radarr.example.com",
                RadarrApiKey = "existing-key",
                QBittorrentApiKey = IntegrationApiKeyGenerator.GenerateQBittorrentApiKey(),
                TorznabApiKey = IntegrationApiKeyGenerator.GenerateTorznabApiKey(),
                Category = "reaparr-movies",
                DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
                ProvisioningState = IntegrationProvisioningState.Unconfigured,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var request = new CreateRadarrIntegrationRequest
        {
            Name = conflict == "name" ? " Existing Radarr " : "New Radarr",
            Url = conflict == "url" ? " https://existing-radarr.example.com/ " : "https://new-radarr.example.com",
            ApiKey = "new-key",
            Category = conflict == "category" ? " reaparr-movies " : "new-category",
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
            .Message.ShouldBe("A Radarr integration with the same name, URL, or category already exists.");
        var retained = await IDbContext.RadarrIntegrations.SingleAsync(CancellationToken);
        (retained.Id, retained.DisplayName, retained.BaseUrl, retained.Category, retained.RadarrApiKey).ShouldBe(
            (
                Guid.Parse("00000000-0000-0000-0000-000000055302"),
                "Existing Radarr",
                "https://existing-radarr.example.com",
                "reaparr-movies",
                "existing-key"
            )
        );
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.IntegrationChanged(It.IsAny<RadarrIntegration>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
    }
}
