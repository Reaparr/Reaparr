using System.Net;
using System.Text;
using System.Text.Json;
using OpenPlexApi.Client;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public sealed class GetPlexServerCapabilitiesCommandHandlerUnitTests
    : BaseUnitTest<GetPlexServerCapabilitiesCommandHandler>
{
    [Test]
    [Arguments(true, "dvr, pass,sync", true)]
    [Arguments(false, "collections,remote-watch-pass", false)]
    [Arguments(false, "pass", null)]
    [Arguments(true, "remote-watch-pass", null)]
    [Arguments(true, null, null)]
    [Arguments(false, " , ", null)]
    [Arguments(null, "pass", null)]
    [Arguments(null, null, null)]
    public async Task ShouldPersistCapabilitiesAndReturnUtcTimestamp_WhenOnlineRefreshSucceeds(
        bool? myPlexSubscription,
        string? ownerFeatures,
        bool? expectedPass
    )
    {
        // Arrange
        await SetupDatabase(48101, config => config.PlexServerCount = 1);
        var subscriptionField = myPlexSubscription is null
            ? ""
            : $"\"myPlexSubscription\":{JsonSerializer.Serialize(myPlexSubscription)},";
        var featuresField = ownerFeatures is null
            ? ""
            : $"\"ownerFeatures\":{JsonSerializer.Serialize(ownerFeatures)},";

        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(
            (request, _) =>
            {
                request.RequestUri!.GetLeftPart(UriPartial.Path).ShouldBe("https://server.example/");
                request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("server-token");
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            $$$"""
                            {"MediaContainer":{"size":0,"transcoderVideo":true,"transcoderAudio":false,
                            {{{subscriptionField}}}{{{featuresField}}}
                            "transcoderSubtitles":true,"offlineTranscode":1,"transcoderActiveVideoSessions":0,
                            "transcoderVideoResolutions":"720p,1080p","transcoderVideoBitrates":"2000,4000",
                            "allowSharing":false,"readOnlyLibraries":true}}
                            """,
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );
        var client = factory.CreateClient(
            "server-token",
            new PlexApiClientOptions { ConnectionUrl = "https://server.example" }
        );
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClientAsync(1, 10, 1, null, CancellationToken))
            .ReturnsAsync(Result.Ok(client))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new GetPlexServerCapabilitiesCommand(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        result.Value.Video.ShouldBe(true);
        result.Value.Audio.ShouldBe(false);
        result.Value.Subtitles.ShouldBe(true);
        result.Value.Offline.ShouldBe(true);
        result.Value.ActiveVideoTranscodes.ShouldBe(0);
        result.Value.Resolutions.ShouldBe("720p,1080p");
        result.Value.Bitrates.ShouldBe("2000,4000");
        result.Value.AllowMediaDeletion.ShouldBeNull();
        result.Value.AllowSharing.ShouldBe(false);
        result.Value.AllowSync.ShouldBeNull();
        result.Value.ReadOnlyLibraries.ShouldBe(true);
        result.Value.OwnerHasPlexPass.ShouldBe(expectedPass);

        result.Value.UpdatedAt.ShouldNotBeNull();
        result.Value.UpdatedAt.Value.Offset.ShouldBe(TimeSpan.Zero);

        var persisted = await IDbContext
            .PlexServers.Where(x => x.Id == 1)
            .Select(x => new { x.CapabilitiesJson, x.CapabilitiesUpdatedAt })
            .SingleAsync(CancellationToken);
        // The live session count must be persisted as null so a cached read never serves a stale count.
        JsonSerializer
            .Deserialize<PlexServerCapabilitiesDTO>(persisted.CapabilitiesJson!)
            .ShouldBe(
                new PlexServerCapabilitiesDTO(
                    true,
                    false,
                    true,
                    true,
                    null,
                    "720p,1080p",
                    "2000,4000",
                    null,
                    false,
                    null,
                    true,
                    OwnerHasPlexPass: expectedPass
                )
            );
        persisted.CapabilitiesUpdatedAt.ShouldBe(result.Value.UpdatedAt);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldReturnCachedCapabilitiesWithoutContactingPlex_WhenCachedOnlyRequested()
    {
        // Arrange
        await SetupDatabase(48102, config => config.PlexServerCount = 1);
        var storedAt = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        await IDbContext.PlexServers.ExecuteUpdateAsync(
            x =>
                x.SetProperty(
                        s => s.CapabilitiesJson,
                        JsonSerializer.Serialize(
                            new PlexServerCapabilitiesDTO(
                                true,
                                true,
                                false,
                                false,
                                null,
                                "1080p",
                                "8000",
                                true,
                                true,
                                false,
                                false
                            )
                        )
                    )
                    .SetProperty(s => s.CapabilitiesUpdatedAt, storedAt),
            CancellationToken
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetPlexServerCapabilitiesCommand(1, CachedOnly: true),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(
            new PlexServerCapabilitiesDTO(
                true,
                true,
                false,
                false,
                null,
                "1080p",
                "8000",
                true,
                true,
                false,
                false,
                storedAt
            )
        );

        Mock.Mock<IPlexApiClientFactory>()
            .Verify(
                x =>
                    x.CreateClientAsync(
                        It.IsAny<int>(),
                        It.IsAny<int>(),
                        It.IsAny<int>(),
                        It.IsAny<Action<HttpRequestRetryProgress>?>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenCachedOnlyAndNoCachedData()
    {
        // Arrange
        await SetupDatabase(48103, config => config.PlexServerCount = 1);

        // Act
        var result = await Sut.ExecuteAsync(
            new GetPlexServerCapabilitiesCommand(1, CachedOnly: true),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();

        Mock.Mock<IPlexApiClientFactory>()
            .Verify(
                x =>
                    x.CreateClientAsync(
                        It.IsAny<int>(),
                        It.IsAny<int>(),
                        It.IsAny<int>(),
                        It.IsAny<Action<HttpRequestRetryProgress>?>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnEntityNotFound_WhenServerDoesNotExist(bool cachedOnly)
    {
        // Arrange
        await SetupDatabase(48104, config => config.PlexServerCount = 1);

        // Act
        var result = await Sut.ExecuteAsync(new GetPlexServerCapabilitiesCommand(999, cachedOnly), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnCachedCapabilities_WhenServerDisabledAndCachedOnlyRequested()
    {
        // Arrange
        await SetupDatabase(48105, config => config.PlexServerCount = 1);
        var storedAt = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        await IDbContext.PlexServers.ExecuteUpdateAsync(
            x =>
                x.SetProperty(s => s.IsEnabled, false)
                    .SetProperty(
                        s => s.CapabilitiesJson,
                        JsonSerializer.Serialize(
                            new PlexServerCapabilitiesDTO(
                                true,
                                null,
                                null,
                                null,
                                null,
                                null,
                                null,
                                null,
                                null,
                                null,
                                null
                            )
                        )
                    )
                    .SetProperty(s => s.CapabilitiesUpdatedAt, storedAt),
            CancellationToken
        );

        // Act
        var result = await Sut.ExecuteAsync(
            new GetPlexServerCapabilitiesCommand(1, CachedOnly: true),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(
            new PlexServerCapabilitiesDTO(true, null, null, null, null, null, null, null, null, null, null, storedAt)
        );
    }

    [Test]
    public async Task ShouldNotPersistCapabilities_WhenClientCreationFails()
    {
        // Arrange
        await SetupDatabase(48106, config => config.PlexServerCount = 1);
        Result<IPlexClient> clientFailure = ResultExtensions.Create404NotFoundResult("offline");
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClientAsync(1, 10, 1, null, CancellationToken))
            .ReturnsAsync(clientFailure)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new GetPlexServerCapabilitiesCommand(1), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();

        var persisted = await IDbContext
            .PlexServers.Where(x => x.Id == 1)
            .Select(x => new { x.CapabilitiesJson, x.CapabilitiesUpdatedAt })
            .SingleAsync(CancellationToken);
        persisted.CapabilitiesJson.ShouldBeNull();
        persisted.CapabilitiesUpdatedAt.ShouldBeNull();

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    [Arguments(false, HttpStatusCode.InternalServerError)]
    [Arguments(true, HttpStatusCode.GatewayTimeout)]
    public async Task ShouldNotPersistCapabilities_WhenServerInfoFails(bool timedOut, HttpStatusCode expectedStatus)
    {
        // Arrange
        await SetupDatabase(48107, config => config.PlexServerCount = 1);
        var storedAt = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var snapshot = new PlexServerCapabilitiesDTO(
            true,
            true,
            false,
            false,
            null,
            "720p",
            "2000",
            false,
            true,
            true,
            false,
            OwnerHasPlexPass: true
        );
        await IDbContext.PlexServers.ExecuteUpdateAsync(
            x =>
                x.SetProperty(s => s.CapabilitiesJson, JsonSerializer.Serialize(snapshot))
                    .SetProperty(s => s.CapabilitiesUpdatedAt, storedAt),
            CancellationToken
        );
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = timedOut
            ? fixture.CreateFactory((_, _) => throw new Polly.Timeout.TimeoutRejectedException("attempt timeout"))
            : fixture.CreateFactory(HttpStatusCode.InternalServerError, """{"MediaContainer":null}""");
        var client = factory.CreateClient(
            "server-token",
            new PlexApiClientOptions { ConnectionUrl = "https://server.example" }
        );
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClientAsync(1, 10, 1, null, CancellationToken))
            .ReturnsAsync(Result.Ok(client))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new GetPlexServerCapabilitiesCommand(1), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ToResultDTO().StatusCode.ShouldBe((int)expectedStatus);
        if (timedOut)
        {
            result.Errors.Count.ShouldBe(1);
            result.Has408RequestTimeout().ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
        }

        var cached = await Sut.ExecuteAsync(
            new GetPlexServerCapabilitiesCommand(1, CachedOnly: true),
            CancellationToken
        );
        cached.Value.ShouldBe(snapshot with { UpdatedAt = storedAt });

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }
}
