using System.Net;
using Moq.Protected;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetTranscodeUrlCommandHandlerUnitTests : BaseUnitTest<GetTranscodeUrlCommandHandler>
{
    private const string Manifest = """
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
    [Arguments(Manifest, HttpStatusCode.OK, true)]
    [Arguments("<MPD>", HttpStatusCode.OK, false)]
    [Arguments("<!DOCTYPE MPD [<!ENTITY x 'abc'>]><MPD>&x;</MPD>", HttpStatusCode.OK, false)]
    [Arguments(Manifest, HttpStatusCode.Forbidden, false)]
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
        var command = new GetTranscodeUrlCommand
        {
            DownloadTaskKey = file.ToKey(),
            MetaDataPath = "/library/metadata/56828",
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetDashTranscodeDecisionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result.Ok(
                    new GetDashTranscodeDecisionResult
                    {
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
