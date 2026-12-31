using System.Net;
using System.Text;

namespace Reaparr.Application.UnitTests;

public class GetMediaEnrichmentEndpointUnitTests
    : BaseEndpointUnitTest<
        GetMediaEnrichmentEndpoint,
        GetMediaEnrichmentEndpointRequest,
        ResultDTO<PlexMediaEnrichmentDTO>
    >
{
    [Test]
    [Arguments("[{\"tmdbId\":9,\"titleSlug\":\"wrong\"},{\"tmdbId\":42,\"titleSlug\":\"matched\"}]", "/movie/matched")]
    [Arguments("[]", "/add/new?term=tmdb%3A42")]
    [Arguments("[{\"tmdbId\":9,\"titleSlug\":\"wrong\"}]", null)]
    [Arguments("[{\"tmdbId\":42,\"titleSlug\":\"../wrong\"}]", null)]
    [Arguments("invalid json", null)]
    public async Task ShouldLinkManagedOrMissingMoviesOnlyAfterAValidLookup_WhenPlexIsUnavailable(
        string json,
        string? destination
    )
    {
        // Arrange
        await SetupDatabase(76501, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.RadarrIntegrationCount = 1;
        });
        var db = IDbContext;
        await db.PlexMovies.ExecuteUpdateAsync(s => s.SetProperty(x => x.Guid_TMDB, 42), CancellationToken);
        var movie = await db.PlexMovies.Include(x => x.PlexLibrary).SingleAsync(CancellationToken);
        const string url = "https://radarr.example.com/proxy";
        await db.RadarrIntegrations.ExecuteUpdateAsync(s => s.SetProperty(x => x.BaseUrl, url), CancellationToken);
        var instance = await db.RadarrIntegrations.SingleAsync(CancellationToken);
        var section = movie.PlexLibrary.ShouldNotBeNull().Key;
        using var handler = new ManagedTitleHandler(json);
        using var client = new HttpClient(handler);
        client.BaseAddress = new Uri(url + "/");
        Mock.Mock<IRadarrHttpClientFactory>()
            .Setup(x => x.Create(url, instance.RadarrApiKey))
            .Returns(Result.Ok(client))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetRadarrMediaEnrichmentCommand>(c =>
                        c.Name == instance.DisplayName
                        && c.BaseUrl == url
                        && c.ApiKey == instance.RadarrApiKey
                        && c.TmdbId == 42
                    ),
                    CancellationToken
                )
            )
            .Returns(
                async (GetRadarrMediaEnrichmentCommand command, CancellationToken token) =>
                    await new GetRadarrMediaEnrichmentCommandHandler(
                        Mock.Mock<IRadarrHttpClientFactory>().Object
                    ).ExecuteAsync(command, token)
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaInspectionCommand>(c =>
                        c.PlexServerId == movie.PlexServerId
                        && c.PlexLibraryId == movie.PlexLibraryId
                        && c.LibrarySectionKey == section
                        && !c.IncludeStreams
                        && c.RatingKeys.SequenceEqual(new[] { movie.PlexApiRatingKey })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Fail<MediaInspection>("Plex offline"))
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaEnrichmentEndpointRequest(movie.Id, PlexMediaType.Movie)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var details = result.Value.ShouldNotBeNull();
        details.ImdbRating.ShouldBeNull();
        details
            .Links.Select(x => (x.Label, x.Url))
            .ShouldBe(destination is null ? [] : new[] { ($"Radarr ({instance.DisplayName})", url + destination) });
        handler.Requests.ShouldBe([(HttpMethod.Get, "/proxy/api/v3/movie?tmdbId=42")]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IRadarrHttpClientFactory>().Verify();
        Mock.Mock<ISonarrHttpClientFactory>()
            .Verify(x => x.Create(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
    }

    [Test]
    [Arguments(88, true)]
    [Arguments(null, true)]
    [Arguments(89, true)]
    [Arguments(88, false)]
    public async Task ShouldOnlyMergeMatchedSeriesFacts_WhenSonarrIsConfigured(int? tvdbId, bool configured)
    {
        // Arrange
        await SetupDatabase(76502, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.SonarrIntegrationCount = 1;
        });
        var db = IDbContext;
        await db.PlexTvShows.ExecuteUpdateAsync(s => s.SetProperty(x => x.Guid_TVDB, 88), CancellationToken);
        var show = await db.PlexTvShows.Include(x => x.PlexLibrary).SingleAsync(CancellationToken);
        if (!configured)
            await db.SonarrIntegrations.ExecuteUpdateAsync(
                s => s.SetProperty(x => x.ProvisioningState, IntegrationProvisioningState.Unconfigured),
                CancellationToken
            );
        var instance = await db.SonarrIntegrations.SingleAsync(CancellationToken);
        var section = show.PlexLibrary.ShouldNotBeNull().Key;
        using var handler = new ManagedTitleHandler(
            tvdbId is null
                ? "[]"
                : $$"""
                [{"tvdbId":{{tvdbId}},"titleSlug":"series-title","network":"Network","status":"ended","runtime":52,"ended":true,"lastAired":"2024-02-03T12:00:00Z"}]
                """
        );
        using var client = new HttpClient(handler);
        client.BaseAddress = new Uri(instance.BaseUrl + "/");
        Mock.Mock<ISonarrHttpClientFactory>()
            .Setup(x => x.Create(instance.BaseUrl, instance.SonarrApiKey))
            .Returns(Result.Ok(client))
            .Verifiable(configured ? Times.Once() : Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetSonarrMediaEnrichmentCommand>(c =>
                        c.Name == instance.DisplayName
                        && c.BaseUrl == instance.BaseUrl
                        && c.ApiKey == instance.SonarrApiKey
                        && c.TvdbId == 88
                    ),
                    CancellationToken
                )
            )
            .Returns(
                async (GetSonarrMediaEnrichmentCommand command, CancellationToken token) =>
                    await new GetSonarrMediaEnrichmentCommandHandler(
                        Mock.Mock<ISonarrHttpClientFactory>().Object
                    ).ExecuteAsync(command, token)
            )
            .Verifiable(configured ? Times.Once() : Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaInspectionCommand>(c =>
                        c.PlexServerId == show.PlexServerId
                        && c.PlexLibraryId == show.PlexLibraryId
                        && c.LibrarySectionKey == section
                        && !c.IncludeStreams
                        && c.RatingKeys.SequenceEqual(new[] { show.PlexApiRatingKey })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new MediaInspection(
                        new PlexMediaEnrichmentDTO
                        {
                            Directors = null,
                            Writers = null,
                            Cast = ["Actor"],
                            CastPortraits = null,
                            Creators = null,
                            Members = null,
                            OriginalTitle = null,
                            EditionTitle = null,
                            ImdbRating = null,
                            TmdbRating = null,
                            Status = null,
                            Network = null,
                            EndYear = null,
                            EpisodeRuntimeMinutes = null,
                            Links = [],
                        },
                        []
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaEnrichmentEndpointRequest(show.Id, PlexMediaType.TvShow)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var details = result.Value.ShouldNotBeNull();
        details.Cast.ShouldNotBeNull().ShouldBe(["Actor"]);
        var matched = configured && tvdbId == 88;
        string[] expectedLinks =
            tvdbId is null ? [instance.BaseUrl + "/add/new?term=tvdb%3A88"]
            : matched ? [instance.BaseUrl + "/series/series-title"]
            : [];
        details.Links.Select(x => x.Url).ShouldBe(expectedLinks);
        details.Network.ShouldBe(matched ? "Network" : null);
        details.Status.ShouldBe(matched ? "ended" : null);
        details.EpisodeRuntimeMinutes.ShouldBe(matched ? 52 : null);
        details.EndYear.ShouldBe(matched ? 2024 : null);
        handler.Requests.ShouldBe(configured ? new[] { (HttpMethod.Get, "/api/v3/series?tvdbId=88") } : []);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ISonarrHttpClientFactory>().Verify();
        Mock.Mock<IRadarrHttpClientFactory>()
            .Verify(x => x.Create(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
    }

    [Test]
    public async Task ShouldRejectChildLookups_WhenRequestingTitleMetadata()
    {
        // Arrange
        var request = new GetMediaEnrichmentEndpointRequest(1, PlexMediaType.Episode);

        // Act
        var response = await TestEndpointHandleAsync(request);

        // Assert
        response.IsValid.ShouldBeFalse();
        response.ValidationResult.ShouldNotBeNull().Errors.Select(x => x.PropertyName).ShouldBe([nameof(request.Type)]);
        response.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetMediaInspectionCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    private sealed class ManagedTitleHandler : HttpMessageHandler
    {
        private readonly string _json;
        public List<(HttpMethod, string)> Requests { get; } = [];

        public ManagedTitleHandler(string json)
        {
            _json = json;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Requests.Add((request.Method, request.RequestUri!.PathAndQuery));
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(_json, Encoding.UTF8, "application/json"),
                }
            );
        }
    }
}
