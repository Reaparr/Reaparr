using System.Net;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.PlexApi.UnitTests;

public class GetAllMediaEpisodesCommandHandlerUnitTests : BaseCommandUnitTest<GetAllMediaEpisodesCommand>
{
    [Test]
    public async Task ShouldRejectMissingLibraryBeforeRetrievingEpisodes()
    {
        // Arrange
        var command = new GetAllMediaEpisodesCommand(null!);

        // Act
        var result = await TestHandlerExecuteAsync<List<PlexTvShowEpisode>>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<IPlexApiClientFactory>().VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("overlap")]
    [Arguments("confirmed-tail")]
    [Arguments("missing-total")]
    [Arguments("overstated-total")]
    [Arguments("unique-count-only")]
    [Arguments("empty")]
    [Arguments("cancelled")]
    [Arguments("unavailable")]
    [Arguments("truncated")]
    public async Task ShouldPublishOnlyCompletedEpisodeInventories_WhenReadingCappedPages(string scenario)
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628105), PlexMediaType.TvShow).Generate();
        library.Id = 73;
        var rows = new[]
        {
            Episode(5, "First", "Example.1920x1080.mkv"),
            Episode(2, "Second", "Example.S01E02.mkv"),
            Episode(2, "Duplicate", "Other.mkv"),
            Episode(7, "Third", "Example.S01E07.mkv"),
        };
        using var logs = TestCorrelator.CreateContext();
        var tail = scenario is "confirmed-tail" or "missing-total" or "overstated-total" or "unique-count-only";
        var total =
            scenario == "empty" ? 0
            : tail ? 6
            : rows.Length;
        var requests = new List<(int Start, int Size)>();
        var received = new List<int>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                request.RequestUri!.AbsolutePath.ShouldBe($"/library/sections/{library.Key}/all");
                var query = request.ParseQueryToDictionary();
                query["type"].ShouldBe("4");
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Add((start, size));
                query["includeOptionalElements"].ShouldBe("Stream");
                query["includeGuids"].ShouldBe("1");
                query.ContainsKey("sort").ShouldBeFalse();
                query.ContainsKey("includeMeta").ShouldBeFalse();
                if (start == 2 && scenario == "cancelled")
                    return Task.FromCanceled<HttpResponseMessage>(new CancellationToken(true));
                if (start == 2 && scenario == "unavailable")
                    return Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request }
                    );

                var page =
                    scenario == "empty" || (start == 2 && scenario == "truncated")
                        ? []
                        : rows.Skip(start).Take(Math.Min(size, 2)).ToArray();
                if (start == 4 && scenario == "missing-total")
                    return Task.FromResult(
                        new { MediaContainer = new { offset = start, size = 0 } }.ToJsonHttpResponse(
                            request,
                            HttpStatusCode.OK
                        )
                    );
                var response = new
                {
                    MediaContainer = new
                    {
                        totalSize = (start, scenario) switch
                        {
                            (4, "confirmed-tail") => 4,
                            (4, "unique-count-only") => 3,
                            _ => total,
                        },
                        offset = start,
                        size = page.Length,
                        Metadata = page,
                    },
                };
                return Task.FromResult(response.ToJsonHttpResponse(request, HttpStatusCode.OK));
            }
        );
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    library.PlexServerId,
                    It.Is<PlexApiClientOptions>(o => o.PlexLibraryId == library.Id),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (int _, PlexApiClientOptions options, CancellationToken _) =>
                    Result.Ok(
                        factory.CreateClient(
                            "test-token",
                            options with
                            {
                                ConnectionUrl = "http://plex.test",
                                ClientId = "test-client",
                            }
                        )
                    )
            )
            .Verifiable(Times.Once());
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Episode && p.Total == total)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(tail || scenario == "overlap" ? 2 : 1));

        // Act
        var result = await TestHandlerExecuteAsync<List<PlexTvShowEpisode>>(new GetAllMediaEpisodesCommand(library));

        // Assert
        if (scenario is "overlap" or "confirmed-tail")
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result
                .Value.Select(x =>
                    (x.PlexApiRatingKey, x.FullTitle, x.EpisodeNumber, x.ExpectedSeasonNumber, x.ParentKey)
                )
                .ShouldBe([
                    (5, "Series/Season 1/First", 5, 1, 21),
                    (2, "Series/Season 1/Second", 2, 1, 21),
                    (7, "Series/Season 1/Third", 7, 1, 21),
                ]);
            result
                .Value.Select(x => (x.Guid, x.ParentGuid))
                .ShouldBe([
                    ("episode://5", "season://21"),
                    ("episode://2", "season://21"),
                    ("episode://7", "season://21"),
                ]);
            var parts = result.Value.Select(x => x.MediaDataList.ShouldHaveSingleItem()).ToList();
            parts
                .Select(x => (x.PlexApiPartId, x.OriginalFilename, x.NeedsGeneratedName))
                .ShouldBe([
                    (105L, "Example.1920x1080.mkv", true),
                    (102L, "Example.S01E02.mkv", false),
                    (107L, "Example.S01E07.mkv", false),
                ]);
            parts
                .SelectMany(x => x.Streams)
                .Select(x => (x.PlexApiStreamId, x.StreamType))
                .ShouldBe([
                    (205, StreamType.Audio),
                    (305, StreamType.Subtitle),
                    (202, StreamType.Audio),
                    (302, StreamType.Subtitle),
                    (207, StreamType.Audio),
                    (307, StreamType.Subtitle),
                ]);
            received.ShouldBe([2, 3]);
        }
        else if (scenario == "empty")
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.ShouldBeEmpty();
            received.ShouldBe([0]);
        }
        else
        {
            result.IsFailed.ShouldBeTrue(result.ToString());
            result.IsCancelled.ShouldBe(scenario == "cancelled");
            result.Has503ServiceUnavailableError().ShouldBe(scenario == "unavailable");
            result.Errors.Count.ShouldBe(scenario == "unavailable" ? 2 : 1);
            received.ShouldBe(tail ? new[] { 2, 3 } : [2]);
        }

        var diagnostics = TestCorrelator
            .GetLogEventsFromContextId(logs.Id)
            .Where(e => e.Level == LogEventLevel.Error && e.Properties.ContainsKey("RequestedOffset"));
        if (scenario is "missing-total" or "overstated-total" or "unique-count-only" or "truncated")
        {
            var diagnostic = diagnostics.Single();
            diagnostic.GetStringProperty("MediaType").ShouldBe("Episode");
            diagnostic.GetIntProperty("PlexLibraryId").ShouldBe(library.Id);
            diagnostic.GetIntProperty("RequestedOffset").ShouldBe(tail ? 4 : 2);
            diagnostic.GetIntProperty("RequestedPageSize").ShouldBe(2);
            diagnostic.GetIntProperty("ReturnedOffset").ShouldBe(tail ? 4 : 2);
            diagnostic.GetIntProperty("ReturnedSize").ShouldBe(0);
            diagnostic.GetIntProperty("PreviousTotalSize").ShouldBe(total);
            diagnostic.GetIntProperty("ReceivedRows").ShouldBe(tail ? 4 : 2);
            diagnostic.GetIntProperty("UniqueItems").ShouldBe(tail ? 3 : 2);
            int? reported = scenario switch
            {
                "missing-total" => null,
                "unique-count-only" => 3,
                _ => total,
            };
            diagnostic.Properties["ReportedTotalSize"].ShouldBeOfType<ScalarValue>().Value.ShouldBe(reported);
        }
        else
            diagnostics.ShouldBeEmpty();

        (int, int)[] windows = scenario switch
        {
            "empty" => [(0, 1000)],
            _ when tail => [(0, 1000), (2, 4), (4, 2)],
            _ => [(0, 1000), (2, 2)],
        };
        requests.ShouldBe(windows);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        progress.Verify();
        progress.VerifyNoOtherCalls();
    }

    private static object Episode(int id, string title, string file) =>
        new
        {
            ratingKey = id.ToString(),
            key = $"/library/metadata/{id}",
            type = "episode",
            title,
            index = id,
            guid = $"episode://{id}",
            grandparentTitle = "Series",
            parentTitle = "Season 1",
            parentIndex = 1,
            parentGuid = "season://21",
            parentRatingKey = "21",
            Media = new[]
            {
                new
                {
                    id,
                    videoResolution = "1080",
                    Part = new[]
                    {
                        new
                        {
                            id = 100 + id,
                            key = $"/library/parts/{100 + id}",
                            file,
                            size = 1024,
                            Stream = new[]
                            {
                                new
                                {
                                    id = 200 + id,
                                    streamType = 2,
                                    codec = "aac",
                                },
                                new
                                {
                                    id = 300 + id,
                                    streamType = 3,
                                    codec = "srt",
                                },
                            },
                        },
                    },
                },
            },
        };
}
