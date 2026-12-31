using System.Net;
using Moq.Protected;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetTranscodeUrlCommandHandlerUnitTests : BaseUnitTest<GetTranscodeUrlCommandHandler>
{
    private const string MANIFEST = """
        <MPD xmlns="urn:mpeg:dash:schema:mpd:2011"><Period>
          <AdaptationSet mimeType="video/mp4" codecs="avc1.640028">
            <Representation width="1920" height="1080" bandwidth="5000000" />
            <Representation width="3840" height="2160" bandwidth="18000000" codecs="hvc1.1.6.L153" />
            <Representation width="1280" height="720" bandwidth="2000000" />
          </AdaptationSet>
          <AdaptationSet contentType="audio" codecs="ac-3">
            <Representation bandwidth="640000" />
          </AdaptationSet>
        </Period></MPD>
        """;

    [Test]
    [Arguments(72L, 83L, true)]
    [Arguments(71L, 83L, false)]
    [Arguments(77L, 83L, false)]
    [Arguments(72L, 99L, false)]
    [Arguments(0L, 88L, false)]
    [Arguments(72L, 0L, false)]
    [Arguments(73L, 87L, false)]
    [Arguments(72L, 85L, false)]
    public async Task ShouldOnlyStartTheSelectedVersionAndPart_WhenPlexReordersMedia(
        long mediaId,
        long partId,
        bool available
    )
    {
        // Arrange
        await SetupDatabase(4196, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var command = new GetTranscodeUrlCommand
        {
            DownloadTaskKey = file.ToKey(),
            DecisionRequest = new TranscodeDecisionRequest(56828, mediaId, partId),
        };
        var requests = new List<Uri>();
        string? plexSessionId = null;
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                var uri = request.RequestUri!;
                requests.Add(uri);
                if (uri.AbsolutePath == "/video/:/transcode/universal/decision")
                {
                    plexSessionId = request.Headers.GetValues("X-Plex-Session-Identifier").Single();
                    return Task.FromResult(
                        FakePlexApiData.GetMakeDecisionMediaContainer().ToJsonHttpResponse(request, HttpStatusCode.OK)
                    );
                }
                var body =
                    uri.AbsolutePath == "/library/metadata/56828"
                        ? """
                            {"MediaContainer":{"Metadata":[{"ratingKey":"56828","Media":[
                              {"id":71,"Part":[{"id":89}]},
                              {"id":72,"Part":[{"id":85},{"id":85},{"id":83},{"id":0}]},
                              {"id":73,"Part":[{"id":87}]},
                              {"id":73,"Part":[{"id":87}]},
                              {"id":0,"Part":[{"id":88}]}
                            ]}]}}
                            """
                        : MANIFEST;
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                );
            }
        );
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>()))
            .Returns((string token, PlexApiClientOptions options) => factory.CreateClient(token, options))
            .Verifiable(Times.Once());
        var decision = Mock.Create<GetDashTranscodeDecisionCommandHandler>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GetDashTranscodeDecisionCommand>(c =>
                        c.PlexServerId == file.PlexServerId
                        && c.PlexLibraryId == file.PlexLibraryId
                        && c.DecisionRequest == command.DecisionRequest
                    ),
                    CancellationToken
                )
            )
            .Returns(
                (GetDashTranscodeDecisionCommand request, CancellationToken ct) => decision.ExecuteAsync(request, ct)
            )
            .Verifiable(Times.Once());
        var clients = Mock.Mock<IHttpClientFactory>();
        if (available)
            clients
                .Setup(x => x.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(transport.Object, disposeHandler: false))
                .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        if (!available)
        {
            result.IsFailed.ShouldBeTrue();
            result.Has404NotFoundError().ShouldBeTrue();
            result.Errors.ShouldHaveSingleItem().Message.ShouldContain($"56828/{mediaId}/{partId}");
            requests.Select(x => x.AbsolutePath).ShouldBe(["/library/metadata/56828"]);
            clients.VerifyNoOtherCalls();
            return;
        }

        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        requests
            .Select(x => x.AbsolutePath)
            .ShouldBe([
                "/library/metadata/56828",
                "/video/:/transcode/universal/decision",
                "/video/:/transcode/universal/start.mpd",
            ]);
        var query = System.Web.HttpUtility.ParseQueryString(requests[1].Query);
        query["path"].ShouldBe("/library/metadata/56828");
        query["mediaIndex"].ShouldBe("1");
        query["partIndex"].ShouldBe("2");
        query["transcodeSessionId"].ShouldNotBeNullOrWhiteSpace();
        plexSessionId.ShouldNotBeNullOrWhiteSpace();
        var manifest = System.Web.HttpUtility.ParseQueryString(requests[2].Query);
        foreach (var key in new[] { "path", "mediaIndex", "partIndex" })
            manifest[key].ShouldBe(query[key]);
        manifest["session"].ShouldBe(query["transcodeSessionId"]);
        manifest["X-Plex-Session-Identifier"].ShouldBe(plexSessionId);
        new Uri(result.Value.DownloadUrl).ShouldBe(requests[2]);
        result.Value.Manifest.ShouldNotBeNull().Video.ShouldNotBeNull().Height.ShouldBe(2160);
        clients.Verify();
        clients.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("shared")]
    [Arguments("main-only")]
    [Arguments("no-access")]
    [Arguments("revoked-during-decision")]
    [Arguments("revoked-during-metadata")]
    [Arguments("rotated-during-metadata")]
    public async Task ShouldKeepTheAuthorizedDecisionAccountForTheManifest(string access)
    {
        // Arrange
        await SetupDatabase(4197, config =>
        {
            config.PlexAccountCount = 2;
            config.MovieDownloadTasksCount = 1;
            config.PlexTvShowLibraryCount = 1;
        });
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var secondary = await db.PlexAccounts.OrderBy(x => x.Id).LastAsync(CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == secondary.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsMain, false), CancellationToken);
        await db.PlexAccountServers.ExecuteUpdateAsync(
            update => update.SetProperty(x => x.AuthToken, x => x.PlexAccountId == secondary.Id ? "secondary" : "main"),
            CancellationToken
        );
        var grants = db.PlexAccountLibraries.Where(x => x.PlexLibraryId == file.PlexLibraryId);
        var secondaryGrant = grants.Where(x => x.PlexAccountId == secondary.Id);
        if (access == "no-access")
            (await grants.ExecuteDeleteAsync(CancellationToken)).ShouldBe(2);
        else if (access == "main-only")
            (await secondaryGrant.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
        var requests = new List<HttpRequestMessage>();
        var manifests = new List<Uri>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            async (request, ct) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/video/:/transcode/universal/start.mpd")
                {
                    manifests.Add(request.RequestUri);
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(MANIFEST) };
                }
                requests.Add(request);
                if (path == "/library/metadata/56828")
                {
                    if (access == "revoked-during-metadata")
                        (await secondaryGrant.ExecuteDeleteAsync(ct)).ShouldBe(1);
                    if (access == "rotated-during-metadata")
                        (
                            await db
                                .PlexAccountServers.Where(x =>
                                    x.PlexAccountId == secondary.Id && x.PlexServerId == file.PlexServerId
                                )
                                .ExecuteUpdateAsync(update => update.SetProperty(x => x.AuthToken, "rotated"), ct)
                        ).ShouldBe(1);
                    return new
                    {
                        MediaContainer = new
                        {
                            Metadata = new[]
                            {
                                new
                                {
                                    ratingKey = "56828",
                                    Media = new[] { new { id = 71, Part = new[] { new { id = 83 } } } },
                                },
                            },
                        },
                    }.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
                if (access == "revoked-during-decision")
                    (await secondaryGrant.ExecuteDeleteAsync(ct)).ShouldBe(1);
                return FakePlexApiData.GetMakeDecisionMediaContainer().ToJsonHttpResponse(request, HttpStatusCode.OK);
            }
        );
        var decision = new GetDashTranscodeDecisionCommandHandler(
            Log,
            db,
            PlexApiHttpClientFixture.CreateDirectFactory(transport.Object),
            Mock.Mock<IEventPublisher>().Object
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetDashTranscodeDecisionCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (GetDashTranscodeDecisionCommand request, CancellationToken ct) => decision.ExecuteAsync(request, ct)
            );
        Mock.Mock<IHttpClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(transport.Object, disposeHandler: false));
        var command = new GetTranscodeUrlCommand
        {
            DownloadTaskKey = file.ToKey(),
            DecisionRequest = new TranscodeDecisionRequest(56828, 71, 83),
        };

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        var initial = access == "main-only" ? "main" : "secondary";
        var expected = access == "rotated-during-metadata" ? "rotated" : initial;
        if (access == "no-access")
            requests.ShouldBeEmpty();
        else if (access == "revoked-during-metadata")
        {
            var metadata = requests.ShouldHaveSingleItem();
            metadata.RequestUri!.AbsolutePath.ShouldBe("/library/metadata/56828");
            metadata.Headers.GetValues("X-Plex-Token").Single().ShouldBe(initial);
        }
        else
        {
            requests
                .Select(x => x.RequestUri!.AbsolutePath)
                .ShouldBe(["/library/metadata/56828", "/video/:/transcode/universal/decision"]);
            requests.Select(x => x.Headers.GetValues("X-Plex-Token").Single()).ShouldBe([initial, expected]);
        }
        if (access is "no-access" or "revoked-during-decision" or "revoked-during-metadata")
        {
            result.IsFailed.ShouldBeTrue();
            result.Errors.Count.ShouldBe(1);
            result.HasPlex401UnauthorizedError().ShouldBeTrue();
            manifests.ShouldBeEmpty();
            return;
        }
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var sent = requests.Last();
        var manifest = manifests.Single();
        new Uri(result.Value.DownloadUrl).ShouldBe(manifest);
        var query = System.Web.HttpUtility.ParseQueryString(manifest.Query);
        query["X-Plex-Token"].ShouldBe(expected);
        query["session"].ShouldNotBeNullOrEmpty();
        query["session"]
            .ShouldBe(System.Web.HttpUtility.ParseQueryString(sent.RequestUri!.Query)["transcodeSessionId"]);
    }

    [Test]
    [Arguments(MANIFEST, HttpStatusCode.OK, true)]
    [Arguments("<MPD>", HttpStatusCode.OK, false)]
    [Arguments("<!DOCTYPE MPD [<!ENTITY x 'abc'>]><MPD>&x;</MPD>", HttpStatusCode.OK, false)]
    [Arguments(MANIFEST, HttpStatusCode.Forbidden, false)]
    public async Task ShouldInspectTheDownloadSessionWithoutInferringTranscoding(
        string body,
        HttpStatusCode status,
        bool available
    )
    {
        // Arrange
        await SetupDatabase(4195, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var accountId = await IDbContext.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var command = new GetTranscodeUrlCommand
        {
            DownloadTaskKey = file.ToKey(),
            DecisionRequest = new TranscodeDecisionRequest(file),
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetDashTranscodeDecisionCommand>(c =>
                        c.PlexServerId == file.PlexServerId
                        && c.PlexLibraryId == file.PlexLibraryId
                        && c.DecisionRequest == command.DecisionRequest
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDashTranscodeDecisionResult
                    {
                        MediaIndex = 1,
                        PartIndex = 2,
                        PlexAccountId = accountId,
                        GeneralDecisionCode = "2013",
                        GeneralDecisionText = "Remote playback requires a pass",
                        TranscodeDecisionCode = "unknown",
                        TranscodeDecisionText = "unknown",
                        VideoDecision = "unknown",
                        AudioDecision = "unknown",
                        PartDecision = "unknown",
                        TranscodedQuality = VideoQuality.None,
                        SuggestedClientType = PlexDownloadClientType.Dash,
                    }
                )
            )
            .Verifiable(Times.Once());
        Uri? requested = null;
        var transport = new Mock<HttpMessageHandler>();
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    requested = request.RequestUri;
                    return new HttpResponseMessage(status) { Content = new StringContent(body) };
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<IHttpClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(transport.Object));

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        requested.ShouldBe(new Uri(result.Value.DownloadUrl));
        requested!.AbsolutePath.ShouldEndWith("/start.mpd");
        var query = System.Web.HttpUtility.ParseQueryString(requested.Query);
        query["path"].ShouldBe($"/library/metadata/{file.PlexApiRatingKey}");
        query["mediaIndex"].ShouldBe("1");
        query["partIndex"].ShouldBe("2");
        result.Value.VideoDecision.ShouldBe("unknown");
        result.Value.AudioDecision.ShouldBe("unknown");
        result.Value.TranscodedQuality.ShouldBe(available ? VideoQuality.UHD_4K : VideoQuality.None);
        if (available)
        {
            var manifest = result.Value.Manifest.ShouldNotBeNull();
            manifest.Video.ShouldBe(new DashRepresentation(3840, 2160, "hvc1.1.6.L153", 18000000));
            manifest.Audio.ShouldBe(new DashRepresentation(null, null, "ac-3", 640000));
        }
        else
            result.Value.Manifest.ShouldBeNull();
        transport.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
