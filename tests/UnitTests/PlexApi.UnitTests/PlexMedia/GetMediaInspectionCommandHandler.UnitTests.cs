using System.Net;
using System.Text;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetMediaInspectionCommandHandlerUnitTests : BaseCommandUnitTest<GetMediaInspectionCommand>
{
    [Test]
    public async Task ShouldKeepTracksWithTheirVersionAndPart_WhenInspectingOnePlayableItem()
    {
        // Arrange
        var requests = SetupPlex(
            """
            {"MediaContainer":{"Metadata":[{"ratingKey":"124","Media":[{"id":10,"proxyType":42}]},
              {"ratingKey":"123","librarySectionID":42,"Media":[
              {"id":10,"width":3840,"height":2160,"bitrate":23000,"optimizedForStreaming":1,"Part":[
                {"id":22,"file":"/private/movie.mkv","accessible":false,"exists":true,"Stream":[
                  {"streamType":1,"codec":"hevc","bitDepth":10,"level":153,"chromaSubsampling":"4:2:0","scanType":"progressive",
                    "DOVIPresent":true,"DOVIProfile":8,"colorPrimaries":"bt2020","colorTrc":"smpte2084"},
                  {"streamType":2,"languageTag":"und","languageCode":"eng","codec":"eac3","format":"E-AC-3","title":"Main","displayTitle":"English (AAC)","default":true,"selected":false},
                  {"streamType":2,"languageTag":"en","title":"Commentary","selected":true},
                  {"streamType":3,"languageCode":"nld","codec":"srt","displayTitle":"Dutch (SRT Forced)","forced":true}]},
                {"id":11,"exists":false,"Stream":[{"streamType":2,"codec":"aac","samplingRate":48000}]}]},
              {"id":20,"proxyType":42,"Part":[{"id":33,"accessible":true,"Stream":[
                {"streamType":2,"languageCode":"und","language":"Dutch"},
                {"streamType":3,"languageCode":"und","languageTag":"fr","key":"/library/streams/77","codec":"srt"},
                {"streamType":3,"languageCode":"und","index":0,"codec":"srt"},
                {"streamType":3,"embeddedInVideo":"1"},{"streamType":3,"embeddedInVideo":"false"}]},{"id":44}]}]}]}}
            """
        );

        // Act
        var result = await TestHandlerExecuteAsync<MediaInspection>(
            new GetMediaInspectionCommand(7, 9, "42", [123], true)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Title.ShouldBeNull();
        result.Value.FilesByRatingKey.Keys.ShouldBe([123]);
        var files = result.Value.FilesByRatingKey[123];
        files
            .Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.PartIndex))
            .ShouldBe([(10L, 22L, 0), (10L, 11L, 1), (20L, 33L, 0), (20L, 44L, 1)]);
        files[0].BitrateKbps.ShouldBe(23000);
        files.Select(x => x.IsOptimizedVersion).ShouldBe([false, false, true, true]);
        files.Select(x => x.IsAccessible).ShouldBe([false, null, true, null]);
        files.Select(x => x.IsAvailable).ShouldBe([true, false, null, null]);
        var streams = files[0].Streams;
        streams
            .Select(x => x.StreamType)
            .ShouldBe([StreamType.Video, StreamType.Audio, StreamType.Audio, StreamType.Subtitle]);
        streams[0].HdrFormat.ShouldBe("Dolby Vision");
        streams[0].Level.ShouldBe(153);
        streams[0].ChromaSubsampling.ShouldBe("4:2:0");
        streams[0].ScanType.ShouldBe("progressive");
        streams[0].DolbyVisionProfile.ShouldBe(8);
        streams[0].ColorPrimaries.ShouldBe("bt2020");
        streams[0].ColorTransfer.ShouldBe("smpte2084");
        streams[1].Codec.ShouldBe("eac3");
        streams[1].Format.ShouldBe("E-AC-3");
        streams[1].Language.ShouldBe("English");
        streams[1].Title.ShouldBe("Main");
        streams[1].IsDefault.ShouldBe(true);
        streams[1].IsSelected.ShouldBe(false);
        streams[2].Language.ShouldBe("English");
        streams[2].Title.ShouldBe("Commentary");
        streams[2].IsSelected.ShouldBe(true);
        streams[2].IsDefault.ShouldBeNull();
        streams[3].Language.ShouldBe("Dutch");
        streams[3].LanguageCode.ShouldBe("nld");
        streams[3].Title.ShouldBeNull();
        streams[3].Forced.ShouldBe(true);
        streams[3].IsExternal.ShouldBeNull();
        files[1].Streams.Single().Language.ShouldBeNull();
        files[1].Streams.Single().SampleRateHz.ShouldBe(48000);
        files[2].Streams[0].Language.ShouldBe("Dutch");
        files[2].Streams.Select(x => x.IsExternal).ShouldBe([null, true, false, false, true]);
        files[2].Streams[1].LanguageCode.ShouldBe("fr");
        files[2].Streams[2].LanguageCode.ShouldBeNull();
        files[3].Streams.ShouldBeEmpty();
        requests.ShouldBe([(HttpMethod.Get, "/library/metadata/123", "1")]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldMatchOutOfOrderEpisodesByKey_WhenPlexOmitsOrReturnsUnrelatedItems()
    {
        // Arrange
        var requests = SetupPlex(
            """
            {"MediaContainer":{"Metadata":[
              {"ratingKey":"125","librarySectionID":42,"Media":[{"id":30,"proxyType":42,"Part":[{"id":31}]}]},
              {"ratingKey":"124","librarySectionID":43,"Media":[{"id":20,"Part":[{"id":21}]}]},
              {"ratingKey":"999","librarySectionID":42,"Media":[{"id":90,"Part":[{"id":91}]}]},
              {"ratingKey":"123","Media":[{"id":10,"Part":[{"id":11},{"id":12}]}]}]}}
            """
        );

        // Act
        var result = await TestHandlerExecuteAsync<MediaInspection>(
            new GetMediaInspectionCommand(7, 9, "42", [123, 124, 125, 126], true)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.FilesByRatingKey.Keys.Order().ShouldBe([123, 125]);
        result.Value.FilesByRatingKey[123].Select(x => x.PlexApiPartId).ShouldBe([11L, 12L]);
        var optimized = result.Value.FilesByRatingKey[125].ShouldHaveSingleItem();
        optimized.PlexApiPartId.ShouldBe(31L);
        optimized.IsOptimizedVersion.ShouldBe(true);
        requests.ShouldBe([(HttpMethod.Get, "/library/metadata/123,124,125,126", "1")]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldOnlyAttributeExplicitProviderScores_WhenLoadingTitleCredits()
    {
        // Arrange
        var requests = SetupPlex(
            """
            {"MediaContainer":{"Metadata":[{"ratingKey":"123","rating":9.8,"audienceRating":8.5,
              "audienceRatingImage":"imdb://image.rating","Director":[{"tag":"Director"}],
              "Role":[{"tag":"Actor"},{"tag":" Actor ","thumb":"https://metadata-static.plex.tv/people/portrait.jpg"},
                {"tag":"No portrait"},{"tag":"Private","thumb":"https://metadata-static.plex.tv/photo?X-Plex-Token=secret"},
                {"tag":"Untrusted","thumb":"https://metadata-static.plex.tv.example.org/image.jpg"},
                {"tag":"Relative","thumb":"/library/metadata/123/thumb/456"}],"Media":[{"id":10,"Part":[{"id":22}]}]}]}}
            """
        );

        // Act
        var result = await TestHandlerExecuteAsync<MediaInspection>(
            new GetMediaInspectionCommand(7, 9, "42", [123], false)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var title = result.Value.Title.ShouldNotBeNull();
        title.ImdbRating.ShouldBe(8.5m);
        title.TmdbRating.ShouldBeNull();
        title.Directors.ShouldNotBeNull().ShouldBe(["Director"]);
        title.Cast.ShouldNotBeNull().ShouldBe(["Actor", "No portrait", "Private", "Untrusted", "Relative"]);
        var portrait = title.CastPortraits.ShouldNotBeNull().Single();
        portrait.Key.ShouldBe("Actor");
        portrait.Value.ShouldBe("https://metadata-static.plex.tv/people/portrait.jpg");
        result.Value.FilesByRatingKey.ShouldBeEmpty();
        requests.ShouldBe([(HttpMethod.Get, "/library/metadata/123", "0")]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    [Arguments("124", 42)]
    [Arguments("123", 43)]
    public async Task ShouldRejectMetadataFromAnotherItemOrSection_WhenPlexReturnsTheWrongScope(string key, int section)
    {
        // Arrange
        var requests = SetupPlex(
            $$$"""
            {"MediaContainer":{"Metadata":[{"ratingKey":"{{{key}}}","librarySectionID":{{{section}}}}]}}
            """
        );

        // Act
        var result = await TestHandlerExecuteAsync<MediaInspection>(
            new GetMediaInspectionCommand(7, 9, "42", [123], true)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        requests.ShouldBe([(HttpMethod.Get, "/library/metadata/123", "1")]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    private List<(HttpMethod, string, string?)> SetupPlex(string json)
    {
        var requests = new List<(HttpMethod, string, string?)>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                var uri = request.RequestUri!;
                requests.Add(
                    (
                        request.Method,
                        Uri.UnescapeDataString(uri.AbsolutePath),
                        System.Web.HttpUtility.ParseQueryString(uri.Query)["checkFiles"]
                    )
                );
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json"),
                    }
                );
            }
        );
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    7,
                    It.Is<PlexApiClientOptions>(o => o.PlexLibraryId == 9 && o.RetryCount == 0),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    factory.CreateClient(
                        "FAKE_AUTH_TOKEN",
                        new PlexApiClientOptions { ConnectionUrl = "http://plex.test", ClientId = "test-client-id" }
                    )
                )
            )
            .Verifiable(Times.Once());
        return requests;
    }
}
