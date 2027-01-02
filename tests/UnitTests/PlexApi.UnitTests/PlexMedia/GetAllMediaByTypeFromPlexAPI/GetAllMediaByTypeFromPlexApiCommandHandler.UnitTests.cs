using System.Collections.Concurrent;
using System.Net;
using LukeHagar.PlexAPI.SDK.Models.Components;
using LukeHagar.PlexAPI.SDK.Models.Requests;
using Moq.Protected;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using Metadata = LukeHagar.PlexAPI.SDK.Models.Components.Metadata;
using SkipChildren = LukeHagar.PlexAPI.SDK.Models.Components.SkipChildren;
using SkipParent = LukeHagar.PlexAPI.SDK.Models.Components.SkipParent;

namespace Reaparr.PlexApi.UnitTests;

public class GetAllMediaByTypeFromPlexApiCommandHandlerUnitTests
    : BaseCommandUnitTest<GetAllMediaByTypeFromPlexApiCommand>
{
    private void SetupFactory(
        PlexLibrary library,
        HttpMessageHandler transport,
        CancellationToken? token = null,
        int timeout = 30
    )
    {
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    library.PlexServerId,
                    It.Is<PlexApiClientOptions>(options =>
                        options.PlexLibraryId == library.Id && options.Timeout == timeout && options.RetryCount == 3
                    ),
                    token ?? CancellationToken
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
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    [Arguments(1)]
    public async Task ShouldRejectInvalidPagingBeforeContactingPlex_WhenBatchIsNonPositiveOrLibraryMissing(
        int batchSize
    )
    {
        // Arrange
        var command = new GetAllMediaByTypeFromPlexApiCommand(
            batchSize > 0 ? null! : CreateMovieLibrary(),
            PlexMediaType.Movie,
            batchSize
        );

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<IPlexApiClientFactory>().VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveFailureOrCancellation_WhenClientCreationFails(bool cancelled)
    {
        // Arrange
        var library = CreateMovieLibrary();
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("client") : Result.Fail("Server offline");
        var factory = Mock.Mock<IPlexApiClientFactory>();
        factory
            .Setup(x => x.CreateClientAsync(library.PlexServerId, It.IsAny<PlexApiClientOptions>(), CancellationToken))
            .ReturnsAsync(failure.ToResult<OpenPlexApi.Client.IPlexClient>())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().Message.ShouldBe(failure.Errors.Single().Message);
        factory.Verify();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0L)]
    [Arguments(-1L)]
    [Arguments(null)]
    public async Task ShouldAcceptOnlyExplicitZeroAsEmpty_WhenReadingFirstPage(long? total)
    {
        // Arrange
        await SetupDatabase(9203, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var sectionId = long.Parse(library.Key);
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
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
                    request.RequestUri!.AbsolutePath.ShouldBe($"/library/sections/{sectionId}/all");
                    var query = request.ParseQueryToDictionary();
                    query["X-Plex-Container-Start"].ShouldBe("0");
                    query["X-Plex-Container-Size"].ShouldBe("1000");
                    query["type"].ShouldBe("1");
                    query.ContainsKey("sort").ShouldBeFalse();
                    query["includeOptionalElements"].ShouldBe("Stream");
                    request.Headers.GetValues("X-Plex-Pms-Api-Version").Single().ShouldBe("1.0");
                    return CreateResponse(total, 0)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Once());
        SetupFactory(library, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p =>
                        p.MediaType == PlexMediaType.OtherVideos && p.Received == 0 && p.Total == 0
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(total == 0 ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.OtherVideos)
        );

        // Assert
        if (total == 0)
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.ShouldBeEmpty();
        }
        else
        {
            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
            result.Errors.Count.ShouldBe(1);
            Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
        }
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments("complete")]
    [Arguments("overlapping")]
    [Arguments("same-page-duplicate")]
    public async Task ShouldReturnUniqueAvailableItems_WhenPagingCompletesWithDuplicateRows(string scenario)
    {
        // Arrange
        var library = CreateMovieLibrary();
        using var logs = TestCorrelator.CreateContext();
        var items = Enumerable.Range(1, 6).Select(id => CreateItem(id, "movie")).ToArray();
        var requests = new List<IDictionary<string, string>>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == $"/library/sections/{library.Key}/all"
                ),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    var query = request.ParseQueryToDictionary();
                    requests.Add(query);
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    var page = items.Skip(start).Take(size).ToArray();
                    if (start == 2 && scenario == "overlapping")
                    {
                        page[0] = CreateItem(2, "movie");
                        page[0].Title = "Duplicate";
                    }
                    if (start == 2 && scenario == "same-page-duplicate")
                        page[1] = page[0];
                    return CreateResponse(items.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library, transport.Object);
        var progress = new List<(int Received, int Total)>();
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie))
            )
            .Callback<int, LibraryProgressItem>((_, item) => progress.Add((item.Received, item.Total)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(3));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        int[] expected = scenario switch
        {
            "overlapping" => [1, 2, 4, 5, 6],
            "same-page-duplicate" => [1, 2, 3, 5, 6],
            _ => [1, 2, 3, 4, 5, 6],
        };
        result.Value.Select(x => (x.RatingKey, x.Title)).ShouldBe(expected.Select(id => (id, $"Track {id}")));
        requests
            .Select(q => (q["X-Plex-Container-Start"], q["X-Plex-Container-Size"]))
            .ShouldBe([("0", "2"), ("2", "2"), ("4", "2")]);
        (int, int)[] expectedProgress = scenario switch
        {
            "complete" => [(2, 6), (4, 6), (6, 6)],
            "overlapping" or "same-page-duplicate" => [(2, 6), (3, 6), (5, 6)],
            _ => [],
        };
        progress.ShouldBe(expectedProgress);
        var warnings = TestCorrelator
            .GetLogEventsFromContextId(logs.Id)
            .Where(e => e.Level == LogEventLevel.Warning && e.GetIntProperty("PlexLibraryId") == library.Id)
            .ToList();
        if (scenario == "complete")
            warnings.ShouldBeEmpty();
        else
        {
            var warning = warnings.Single();
            warning.GetIntProperty("MediaCount").ShouldBe(expected.Length);
            warning.GetIntProperty("TotalSize").ShouldBe(6);
        }
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("truncated")]
    [Arguments("invalid-key")]
    [Arguments("wrong-offset")]
    [Arguments("missing-offset")]
    [Arguments("repeated")]
    [Arguments("contradictory-total")]
    [Arguments("rate-limit")]
    [Arguments("transport-failure")]
    [Arguments("one-unique-item")]
    public async Task ShouldPropagateFailureInsteadOfPublishingPartialInventory_WhenLaterPageIsUnusable(string scenario)
    {
        // Arrange
        var library = CreateMovieLibrary();
        using var logs = TestCorrelator.CreateContext();
        var items = Enumerable.Range(1, 6).Select(id => CreateItem(id, "movie")).ToArray();
        var requests = new List<IDictionary<string, string>>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == $"/library/sections/{library.Key}/all"
                ),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    var query = request.ParseQueryToDictionary();
                    requests.Add(query);
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    var page = items.Skip(start).Take(size).ToArray();
                    if (size > 0 && start == 0 && scenario == "one-unique-item")
                        page[1] = page[0];
                    var failureStatus = scenario switch
                    {
                        "transport-failure" when start == 4 => HttpStatusCode.ServiceUnavailable,
                        "one-unique-item" when start == 2 => HttpStatusCode.ServiceUnavailable,
                        "rate-limit" when start == 2 => HttpStatusCode.TooManyRequests,
                        _ => (HttpStatusCode?)null,
                    };
                    if (failureStatus is { } status)
                        return new HttpResponseMessage(status) { RequestMessage = request };
                    if (start == 2 && scenario == "truncated")
                        page = [];
                    if (start == 2 && scenario == "invalid-key")
                        page[1] = CreateItem(0, "movie");
                    if (start == 2 && scenario == "repeated")
                        page = items.Take(2).ToArray();
                    var offset = start == 2 && scenario == "wrong-offset" ? 1 : start;
                    long? total = start == 2 && scenario == "contradictory-total" ? 0L : items.Length;
                    var response = CreateResponse(total, offset, page);
                    if (start == 2 && scenario == "missing-offset")
                        response.MediaContainerWithMetadata!.MediaContainer!.Offset = null;
                    return response.MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(scenario == "transport-failure" ? 3 : 2));
        SetupFactory(library, transport.Object);
        var progress = new List<(int Received, int Total)>();
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie))
            )
            .Callback<int, LibraryProgressItem>((_, item) => progress.Add((item.Received, item.Total)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(scenario == "transport-failure" ? 2 : 1));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsFailed.ShouldBeTrue(result.ToString());
        result.IsCancelled.ShouldBeFalse();
        if (scenario == "rate-limit")
            result.Has429TooManyRequestsError().ShouldBeTrue();
        else if (scenario is "transport-failure" or "one-unique-item")
            result.Has503ServiceUnavailableError().ShouldBeTrue();
        else
            result.Errors.ShouldHaveSingleItem();
        result.Errors.Count.ShouldBe(scenario is "transport-failure" or "one-unique-item" or "rate-limit" ? 2 : 1);
        (string, string)[] windows =
            scenario == "transport-failure" ? [("0", "2"), ("2", "2"), ("4", "2")] : [("0", "2"), ("2", "2")];
        requests.Select(q => (q["X-Plex-Container-Start"], q["X-Plex-Container-Size"])).ShouldBe(windows);
        (int, int)[] expectedProgress = scenario switch
        {
            "transport-failure" => [(2, 6), (4, 6)],
            "one-unique-item" => [(1, 6)],
            _ => [(2, 6)],
        };
        progress.ShouldBe(expectedProgress);
        TestCorrelator
            .GetLogEventsFromContextId(logs.Id)
            .Where(e => e.Level == LogEventLevel.Warning && e.GetIntProperty("PlexLibraryId") == library.Id)
            .ShouldBeEmpty();
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldProjectUniqueEpisodesBeforeRequestingTheNextPage_WhenPlexCapsAndOverlapsPages()
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628201), PlexMediaType.TvShow).Generate();
        var inventory = new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode);
        var projected = new List<int>();
        var requests = new List<(int Start, int Size, int Projected)>();
        var rows = new[] { 5, 2, 2, 7, 3 };
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Add((start, size, projected.Count));
                var page = rows.Skip(start).Take(Math.Min(size, 2)).Select(key => CreateItem(key, "episode")).ToArray();
                return Task.FromResult(
                    CreateResponse(rows.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK)
                );
            }
        );
        SetupFactory(library, transport.Object, timeout: 120);
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Episode && p.Total == 5)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(3));
        var paging = new LibraryPaging(inventory, Log, progress.Object);

        // Act
        var result = await paging.ReadAsync(
            Mock.Mock<IPlexApiClientFactory>().Object,
            item =>
            {
                projected.Add(item.RatingKey);
                return item.ToPlexTvShowEpisode();
            },
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        requests.ShouldBe([(0, 1000, 0), (2, 3, 2), (4, 1, 3)]);
        projected.ShouldBe([5, 2, 7, 3]);
        result.Value.Select(x => x.PlexApiRatingKey).ShouldBe(projected);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        progress.Verify();
        progress.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldGrowToSixRequestsAndPublishInOrder_WhenEpisodePagesFinishOutOfOrder()
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628202), PlexMediaType.TvShow).Generate();
        const int total = 57;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var starts = new ConcurrentQueue<int>();
        var received = new List<int>();
        var gates = Enumerable
            .Range(0, 29)
            .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();
        var entered = gates
            .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            async (request, ct) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                starts.Enqueue(start);
                (starts.Count - received.Count).ShouldBeLessThanOrEqualTo(6);
                entered[start / 2].TrySetResult();
                await gates[start / 2].Task.WaitAsync(ct);
                var rows = Enumerable
                    .Range(start + 1, size)
                    .Select(id => CreateItem(id == 5 ? 4 : id, "episode"))
                    .ToArray();
                return CreateResponse(total, start, rows)
                    .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
            }
        );
        SetupFactory(library, transport.Object, cancellation.Token, timeout: 120);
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
            .Verifiable(Times.Exactly(29));
        var handler = Mock.Create<GetAllMediaByTypeFromPlexApiCommandHandler>();

        // Act
        var read = handler.ExecuteAsync(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 2),
            cancellation.Token
        );
        try
        {
            foreach (
                var (first, last) in new[]
                {
                    (0, 0),
                    (1, 2),
                    (3, 5),
                    (6, 9),
                    (10, 14),
                    (15, 20),
                    (21, 26),
                    (27, 27),
                    (28, 28),
                }
            )
            {
                await entered[last].Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
                starts.ShouldBe(Enumerable.Range(0, last + 1).Select(i => i * 2));
                for (var index = last; index >= first; index--)
                    gates[index].SetResult();
            }
            var result = await read.WaitAsync(CancellationToken);

            // Assert
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.Select(x => x.RatingKey).ShouldBe(Enumerable.Range(1, total).Where(id => id != 5));
            received.ShouldBe([
                2,
                4,
                5,
                7,
                9,
                11,
                13,
                15,
                17,
                19,
                21,
                23,
                25,
                27,
                29,
                31,
                33,
                35,
                37,
                39,
                41,
                43,
                45,
                47,
                49,
                51,
                53,
                55,
                56,
            ]);
            Mock.Mock<IPlexApiClientFactory>().Verify();
            progress.Verify();
        }
        finally
        {
            await cancellation.CancelAsync();
            await read;
        }
    }

    [Test]
    public async Task ShouldRetrieveNewEpisodes_WhenBufferedPageReportsAnOlderTotal()
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628205), PlexMediaType.TvShow).Generate();
        var buffered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            async (request, ct) =>
            {
                var start = int.Parse(request.ParseQueryToDictionary()["X-Plex-Container-Start"]);
                if (start == 2)
                    await buffered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

                var total = start is 0 or 4 ? 6 : 8;
                var response = CreateResponse(
                    total,
                    start,
                    CreateItem(start + 1, "episode"),
                    CreateItem(start + 2, "episode")
                )
                    .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                if (start == 4)
                    buffered.SetResult();
                return response;
            }
        );
        SetupFactory(library, transport.Object, timeout: 120);
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        var updates = new List<(int Received, int Total)>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Episode))
            )
            .Callback<int, LibraryProgressItem>((_, item) => updates.Add((item.Received, item.Total)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(4));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 2)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.RatingKey).ShouldBe(Enumerable.Range(1, 8));
        updates.ShouldBe([(2, 6), (4, 8), (6, 8), (8, 8)]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        progress.Verify();
    }

    [Test]
    [Arguments(4)]
    [Arguments(5)]
    public async Task ShouldDiscardBufferedEpisodesOnlyWhenFreshEmptyPageConfirmsDeletion(int finalTotal)
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628206), PlexMediaType.TvShow).Generate();
        var buffered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = new ConcurrentQueue<int>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            async (request, ct) =>
            {
                var start = int.Parse(request.ParseQueryToDictionary()["X-Plex-Container-Start"]);
                starts.Enqueue(start);
                if (start == 2)
                    await buffered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

                var page = start switch
                {
                    0 => CreateResponse(8, 0, CreateItem(1, "episode"), CreateItem(2, "episode")),
                    2 => CreateResponse(4, 2, CreateItem(2, "episode"), CreateItem(4, "episode")),
                    4 => CreateResponse(8, 4, CreateItem(5, "episode"), CreateItem(6, "episode")),
                    6 => CreateResponse(finalTotal, 6),
                    _ => throw new InvalidOperationException($"Unexpected offset {start}"),
                };
                var response = page.MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                if (start == 4)
                    buffered.SetResult();
                return response;
            }
        );
        SetupFactory(library, transport.Object, timeout: 120);
        var updates = new List<(int Received, int Total)>();
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Episode))
            )
            .Callback<int, LibraryProgressItem>((_, item) => updates.Add((item.Received, item.Total)))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 2)
        );

        // Assert
        starts.ToArray().ShouldBe([0, 2, 4, 6]);
        if (finalTotal == 4)
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.ShouldBeEmpty();
            result.Value.Select(x => x.RatingKey).ShouldBe([1, 2, 4]);
            updates.Last().ShouldBe((3, 4));
        }
        else
        {
            result.IsFailed.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(1);
        }
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldDrainOutstandingEpisodeRequests_WhenCallerCancelsOrLaterPageFails(bool cancel)
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628203), PlexMediaType.TvShow).Generate();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new ConcurrentQueue<int>();
        var starts = new ConcurrentQueue<int>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            async (request, ct) =>
            {
                var start = int.Parse(request.ParseQueryToDictionary()["X-Plex-Container-Start"]);
                starts.Enqueue(start);
                if (start == 0)
                    return CreateResponse(10, 0, CreateItem(1, "episode"), CreateItem(2, "episode"))
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                if (start == 4)
                {
                    started.SetResult();
                    if (!cancel)
                        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
                }
                try
                {
                    return await blocked.Task.WaitAsync(ct);
                }
                finally
                {
                    if (ct.IsCancellationRequested)
                        stopped.Enqueue(start);
                }
            }
        );
        SetupFactory(library, transport.Object, cancellation.Token, timeout: 120);
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.Received == 2 && p.Total == 10))
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var handler = Mock.Create<GetAllMediaByTypeFromPlexApiCommandHandler>();

        // Act
        var read = handler.ExecuteAsync(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 2),
            cancellation.Token
        );
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            if (cancel)
                await cancellation.CancelAsync();
            var result = await read.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

            // Assert
            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBe(cancel);
            result.Has503ServiceUnavailableError().ShouldBe(!cancel);
            result.Errors.Count.ShouldBe(cancel ? 1 : 2);
            starts.ToArray().ShouldBe([0, 2, 4]);
            stopped.Order().ShouldBe(cancel ? new[] { 2, 4 } : [2]);
            Mock.Mock<IPlexApiClientFactory>().Verify();
            progress.Verify();
            progress.VerifyNoOtherCalls();
        }
        finally
        {
            await cancellation.CancelAsync();
            await read;
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldFillOnlyMissingEpisodeRows_WhenPrefetchedPageIsCappedOrRetried(bool timeout)
    {
        // Arrange
        var library = FakeData.GetPlexLibrary(new Seed(628204), PlexMediaType.TvShow).Generate();
        using var fixture = new PlexApiHttpClientFixture(Log);
        var requests = new ConcurrentQueue<(int Start, int Size)>();
        var laterPage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<int>();
        var factory = fixture.CreateFactory(
            async (request, ct) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Enqueue((start, size));
                if (start == 16)
                    laterPage.TrySetResult();
                if (start == 32)
                    received.Last().ShouldBe(32);
                if (start == 8 && size == 8)
                {
                    await laterPage.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    if (timeout)
                        return new HttpResponseMessage(HttpStatusCode.RequestTimeout) { RequestMessage = request };
                    size = 2;
                }
                var rows = Enumerable.Range(start + 1, size).Select(id => CreateItem(id, "episode")).ToArray();
                return CreateResponse(40, start, rows)
                    .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
            }
        );
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    library.PlexServerId,
                    It.Is<PlexApiClientOptions>(o =>
                        o.PlexLibraryId == library.Id && o.Timeout == 120 && o.RetryCount == 3
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (int _, PlexApiClientOptions options, CancellationToken _) =>
                    Result.Ok(factory.CreateClient("test-token", options with { ConnectionUrl = "http://plex.test" }))
            )
            .Verifiable(Times.Once());
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Episode && p.Total == 40)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(timeout ? 7 : 6));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 8)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.RatingKey).ShouldBe(Enumerable.Range(1, 40));
        if (timeout)
        {
            requests.ToArray().ShouldBe([(0, 8), (8, 8), (16, 8), (8, 2), (10, 4), (14, 2), (24, 8), (32, 8)]);
            received.ShouldBe([8, 10, 14, 16, 24, 32, 40]);
        }
        else
        {
            requests.ToArray().ShouldBe([(0, 8), (8, 8), (16, 8), (10, 6), (24, 8), (32, 8)]);
            received.ShouldBe([8, 10, 16, 24, 32, 40]);
        }
        Mock.Mock<IPlexApiClientFactory>().Verify();
        progress.Verify();
    }

    [Test]
    public async Task ShouldAcceptServerCappedPages_WhenTotalStaysUnchanged()
    {
        // Arrange
        await SetupDatabase(9208, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = Enumerable.Range(1, 10).Select(id => CreateItem(id, "movie")).ToArray();
        const int serverCap = 3;
        var requests = new List<(int Start, int Size)>();
        var received = new List<int>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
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
                    var query = request.ParseQueryToDictionary();
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    requests.Add((start, size));
                    var page = items.Skip(start).Take(Math.Min(size, serverCap)).ToArray();
                    return CreateResponse(items.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(4));
        SetupFactory(library, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie && p.Total == 10)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(4));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 6)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.RatingKey).ShouldBe(Enumerable.Range(1, 10));
        requests.ShouldBe([(0, 6), (3, 6), (6, 4), (9, 1)]);
        received.ShouldBe([3, 6, 9, 10]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments("empty")]
    [Arguments("wrong-offset")]
    [Arguments("timeout")]
    [Arguments("zero-with-rows")]
    [Arguments("zero-with-positive-size")]
    [Arguments("page-cancelled")]
    public async Task ShouldNotPublishAnEmptyInventory_WhenRetrievalStopsBeforeAnyUsableItems(string scenario)
    {
        // Arrange
        var library = CreateMovieLibrary();
        using var logs = TestCorrelator.CreateContext();
        var requests = new List<(int Start, int Size)>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Add((start, size));
                if (scenario == "timeout")
                    return Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.RequestTimeout) { RequestMessage = request }
                    );
                if (scenario == "page-cancelled")
                    return Task.FromCanceled<HttpResponseMessage>(new CancellationToken(true));
                var response = scenario switch
                {
                    "wrong-offset" => CreateResponse(8, 1, CreateItem(1, "movie")),
                    "zero-with-rows" => CreateResponse(0, 0, CreateItem(1, "movie")),
                    "zero-with-positive-size" => CreateResponse(0, 0, 1),
                    _ => CreateResponse(8, 0),
                };
                return Task.FromResult(
                    response.MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK)
                );
            }
        );
        SetupFactory(library, transport.Object);

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 4)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(scenario == "page-cancelled");
        var timedOut = scenario == "timeout";
        result.Errors.Count.ShouldBe(timedOut ? 2 : 1);
        result.Has408RequestTimeout().ShouldBe(timedOut);
        var warnings = TestCorrelator
            .GetLogEventsFromContextId(logs.Id)
            .Where(e => e.Level == LogEventLevel.Warning && e.GetIntProperty("PlexLibraryId") == library.Id);
        if (timedOut)
        {
            var warning = warnings.Single();
            warning.GetStringProperty("MediaType").ShouldBe("Movie");
            warning.GetIntProperty("Offset").ShouldBe(0);
            warning.GetIntProperty("PageSize").ShouldBe(4);
        }
        else
            warnings.ShouldBeEmpty();
        requests.ShouldBe([(0, 4)]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("progress")]
    [Arguments("request")]
    [Arguments("response")]
    public async Task ShouldNeverConvertCancellationToPartialSuccess_WhenItemsWereAlreadyReceived(string cancelAt)
    {
        // Arrange
        var library = CreateMovieLibrary();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var cancelAsync = cancellation.CancelAsync;
        var requests = new List<(int Start, int Size)>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            async (request, _) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Add((start, size));
                if (start == 2 && cancelAt == "request")
                    throw new OperationCanceledException(new CancellationToken(true));
                if (start == 2 && cancelAt == "response")
                    await cancelAsync();
                var items = Enumerable.Range(start + 1, size).Select(id => CreateItem(id, "movie")).ToArray();
                return CreateResponse(4, start, items)
                    .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
            }
        );
        SetupFactory(library, transport.Object, cancellation.Token);
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p =>
                        p.MediaType == PlexMediaType.Movie && p.Received == 2 && p.Total == 4
                    )
                )
            )
            .Returns(() => cancelAt == "progress" ? cancelAsync() : Task.CompletedTask)
            .Verifiable(Times.Once());
        var handler = Mock.Create<GetAllMediaByTypeFromPlexApiCommandHandler>();

        // Act
        var result = await handler.ExecuteAsync(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2),
            cancellation.Token
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (int, int)[] expected = cancelAt == "progress" ? [(0, 2)] : [(0, 2), (2, 2)];
        requests.ShouldBe(expected);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        progress.Verify();
        progress.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(4, 4)]
    [Arguments(2, 3)]
    [Arguments(4, 1)]
    public async Task ShouldAdvanceByActualRows_WhenPageSizeIsInconsistent(int batchSize, int reportedSize)
    {
        // Arrange
        var library = CreateMovieLibrary();
        var requests = new List<(int Start, int Size)>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Add((start, size));
                var response = (start, size) switch
                {
                    (0, _) => CreateResponse(
                        4,
                        0,
                        reportedSize,
                        CreateItem(1, "movie"),
                        CreateItem(2, "movie"),
                        CreateItem(3, "movie")
                    ),
                    (3, 1) => CreateResponse(4, 3, CreateItem(4, "movie")),
                    _ => CreateResponse(4, start),
                };
                return Task.FromResult(
                    response.MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK)
                );
            }
        );
        SetupFactory(library, transport.Object);
        var received = new List<int>();
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie && p.Total == 4)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, batchSize)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.RatingKey).ShouldBe([1, 2, 3, 4]);
        requests.ShouldBe([(0, batchSize), (3, 1)]);
        received.ShouldBe([3, 4]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments(4L)]
    [Arguments(5L)]
    [Arguments(null)]
    public async Task ShouldKeepReceivedItemsAndAdjustRemainingWindow_WhenTotalChangesMidEnumeration(long? newTotal)
    {
        // Arrange
        var library = CreateMovieLibrary();
        var items = Enumerable.Range(1, 6).Select(id => CreateItem(id, "movie")).ToArray();
        var requests = new List<(int Start, int Size)>();
        var progress = new List<(int Received, int Total)>();
        var expectedTotal = newTotal switch
        {
            4 => 4,
            5 => 5,
            _ => 6,
        };
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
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
                    var query = request.ParseQueryToDictionary();
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    requests.Add((start, size));
                    var page = items.Skip(start).Take(size).ToArray();
                    var total = start >= 2 ? newTotal : items.Length;
                    return CreateResponse(total, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(expectedTotal == 4 ? 2 : 3));
        SetupFactory(library, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie))
            )
            .Callback<int, LibraryProgressItem>((_, item) => progress.Add((item.Received, item.Total)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(expectedTotal == 4 ? 2 : 3));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.RatingKey).ShouldBe(Enumerable.Range(1, expectedTotal));
        if (expectedTotal == 4)
        {
            requests.ShouldBe([(0, 2), (2, 2)]);
            progress.ShouldBe([(2, 6), (4, 4)]);
        }
        else
        {
            requests.ShouldBe([(0, 2), (2, 2), (4, expectedTotal - 4)]);
            progress.ShouldBe([(2, 6), (4, expectedTotal), (expectedTotal, expectedTotal)]);
        }
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments(0L)]
    [Arguments(3L)]
    [Arguments(-1L)]
    public async Task ShouldFail_WhenLaterPageReportsTotalBelowAlreadyRetrievedOffset(long inconsistentTotal)
    {
        // Arrange
        var library = CreateMovieLibrary();
        var items = Enumerable.Range(1, 6).Select(id => CreateItem(id, "movie")).ToArray();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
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
                    var query = request.ParseQueryToDictionary();
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    var page = items.Skip(start).Take(size).ToArray();
                    var total = start >= 2 ? inconsistentTotal : items.Length;
                    return CreateResponse(total, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(2));
        SetupFactory(library, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie))
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsFailed.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(1);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldSucceed_WhenLiveDeletionShrinksTotalToAlreadyReadBoundaryOnFinalPage()
    {
        // Arrange
        var library = CreateMovieLibrary();
        var items = Enumerable.Range(1, 4).Select(id => CreateItem(id, "movie")).ToArray();
        var requests = new List<(int Start, int Size)>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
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
                    var query = request.ParseQueryToDictionary();
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    requests.Add((start, size));
                    // Item 5 is deleted right before the final tail page at offset 4.
                    var total = start == 4 ? 4 : 5;
                    var page = start == 4 ? [] : items.Skip(start).Take(size).ToArray();
                    return CreateResponse(total, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie))
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        result.Value.Select(x => x.RatingKey).ShouldBe([1, 2, 3, 4]);
        requests.ShouldBe([(0, 2), (2, 2), (4, 1)]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldContinueToGrownTotal_WhenTotalGrowsMidEnumeration()
    {
        // Arrange
        var library = CreateMovieLibrary();
        var items = Enumerable.Range(1, 6).Select(id => CreateItem(id, "movie")).ToArray();
        var requests = new List<(int Start, int Size)>();
        var progress = new List<(int Received, int Total)>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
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
                    var query = request.ParseQueryToDictionary();
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    requests.Add((start, size));
                    var page = items.Skip(start).Take(size).ToArray();
                    var total = start == 0 ? 4L : items.Length;
                    return CreateResponse(total, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(library.Id, It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie))
            )
            .Callback<int, LibraryProgressItem>((_, item) => progress.Add((item.Received, item.Total)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(3));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.RatingKey).ShouldBe(Enumerable.Range(1, 6));
        requests.ShouldBe([(0, 2), (2, 2), (4, 2)]);
        progress.ShouldBe([(2, 4), (4, 6), (6, 6)]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments("first-page")]
    [Arguments("transient")]
    [Arguments("limited")]
    [Arguments("exhausted")]
    public async Task ShouldReduceTimedOutStreamPagesAtTheSameOffset_AndFailOrRecover(string scenario)
    {
        // Arrange
        await SetupDatabase(9207, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 0;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var requests = new List<(int Start, int Size)>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == $"/library/sections/{library.Key}/all"
                ),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    var query = request.ParseQueryToDictionary();
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    requests.Add((start, size));
                    query["includeOptionalElements"].ShouldBe("Stream");
                    var timeout = scenario switch
                    {
                        "first-page" => start == 0 && size == 250,
                        "transient" => start == 250 && size == 250,
                        "limited" => start >= 250 && size > 100,
                        _ => start == 250,
                    };
                    if (timeout)
                        return new HttpResponseMessage(HttpStatusCode.RequestTimeout) { RequestMessage = request };

                    var page = Enumerable.Range(start + 1, size).Select(id => CreateItem(id, "episode")).ToArray();
                    return CreateResponse(501, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(scenario == "limited" ? 8 : 5));
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    library.PlexServerId,
                    It.Is<PlexApiClientOptions>(options => options.Timeout == 120 && options.RetryCount == 3),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (int _, PlexApiClientOptions options, CancellationToken _) =>
                    Result.Ok(factory.CreateClient("test-token", options with { ConnectionUrl = "http://plex.test" }))
            )
            .Verifiable(Times.Once());
        var received = new List<int>();
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Episode && p.Total == 501)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(
                Times.Exactly(
                    scenario switch
                    {
                        "exhausted" => 1,
                        "limited" => 6,
                        _ => 4,
                    }
                )
            );

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 250)
        );

        // Assert
        if (scenario != "exhausted")
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.Select(item => item.RatingKey).ShouldBe(Enumerable.Range(1, 501));
            if (scenario == "first-page")
            {
                requests.ShouldBe([(0, 250), (0, 62), (62, 124), (186, 248), (434, 67)]);
                received.ShouldBe([62, 186, 434, 501]);
            }
            else if (scenario == "limited")
            {
                requests.ShouldBe([
                    (0, 250),
                    (250, 250),
                    (250, 62),
                    (312, 124),
                    (312, 31),
                    (343, 62),
                    (405, 62),
                    (467, 34),
                ]);
                received.ShouldBe([250, 312, 343, 405, 467, 501]);
            }
            else
            {
                requests.ShouldBe([(0, 250), (250, 250), (250, 62), (312, 124), (436, 65)]);
                received.ShouldBe([250, 312, 436, 501]);
            }
        }
        else
        {
            result.IsFailed.ShouldBeTrue(result.ToString());
            result.IsCancelled.ShouldBeFalse();
            result.Has408RequestTimeout().ShouldBeTrue();
            result.Errors.Count.ShouldBe(2);
            requests.ShouldBe([(0, 250), (250, 250), (250, 62), (250, 15), (250, 3)]);
            received.ShouldBe([250]);
        }
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.OtherVideos)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.Episode)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.Season)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.PhotoImage)]
    public async Task ShouldRetrieveMediaAcrossAllPages_WhenUsingRealSdk(PlexMediaType mediaType)
    {
        // Arrange
        await SetupDatabase(9204, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var itemType = mediaType == PlexMediaType.OtherVideos ? "movie" : mediaType.ToPlexApiString();
        var items = new[] { CreateItem(1, itemType), CreateItem(2, itemType), CreateItem(3, itemType) };
        var requests = new List<IDictionary<string, string>>();
        var apiVersions = new List<string?>();
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == $"/library/sections/{library.Key}/all"
                ),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("test-token");
                    request.Headers.GetValues("X-Plex-Client-Identifier").Single().ShouldBe("test-client");
                    request.Content.ShouldBeNull();
                    var query = request.ParseQueryToDictionary();
                    requests.Add(query);
                    apiVersions.Add(
                        request.Headers.TryGetValues("X-Plex-Pms-Api-Version", out var versions)
                            ? versions.Single()
                            : null
                    );
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    if (mediaType == PlexMediaType.MusicTrack && start == 0)
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            RequestMessage = request,
                            Content = new StringContent(
                                """{"MediaContainer":{"size":2,"totalSize":3,"offset":0,"Metadata":[{"ratingKey":"1","type":"track","title":"Track 1","index":1,"Media":[{"id":11,"Part":[{"id":12,"Stream":[{"id":13,"streamType":4,"codec":"lrc"},{"id":14,"streamType":2,"codec":"flac","bitDepth":24,"samplingRate":96000,"bitrateMode":"vbr"}]}]}]},{"ratingKey":"2","type":"track","title":"Track 2","index":2}]}}""",
                                System.Text.Encoding.UTF8,
                                "application/json"
                            ),
                        };
                    var available = query.ContainsKey("unwatched") ? [] : items;
                    var page = available.Skip(start).Take(size).ToArray();
                    return CreateResponse(available.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(2));
        SetupFactory(library, transport.Object, timeout: mediaType == PlexMediaType.Episode ? 120 : 30);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == mediaType && p.Received == 2 && p.Total == 3)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == mediaType && p.Received == 3 && p.Total == 3)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, mediaType, 2)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var expectedType = mediaType == PlexMediaType.OtherVideos ? PlexMediaType.Movie : mediaType;
        result
            .Value.Select(x => (x.RatingKey, x.Type, x.Title, x.Index))
            .ShouldBe([
                (1, expectedType, "Track 1", 1),
                (2, expectedType, "Track 2", 2),
                (3, expectedType, "Track 3", 3),
            ]);
        requests
            .Select(q => (q["X-Plex-Container-Start"], q["X-Plex-Container-Size"], q.ContainsKey("unwatched")))
            .ShouldBe([("0", "2", false), ("2", "1", false)]);
        var expectedWireType = mediaType switch
        {
            PlexMediaType.Movie or PlexMediaType.OtherVideos => 1,
            PlexMediaType.TvShow => 2,
            PlexMediaType.Season => 3,
            PlexMediaType.Episode => 4,
            PlexMediaType.MusicArtist => 8,
            PlexMediaType.MusicAlbum => 9,
            PlexMediaType.MusicTrack => 10,
            PlexMediaType.PhotoImage => 13,
            PlexMediaType.PhotoAlbum => 14,
            _ => throw new ArgumentOutOfRangeException(nameof(mediaType), mediaType, null),
        };
        requests.Select(q => q["type"]).ShouldBe(Enumerable.Repeat(expectedWireType.ToString(), 2));
        requests.Any(q => q.ContainsKey("sort")).ShouldBeFalse();
        var expectedElements = mediaType
            is PlexMediaType.Movie
                or PlexMediaType.Episode
                or PlexMediaType.MusicTrack
                or PlexMediaType.OtherVideos
            ? "Stream"
            : null;
        var expectedVersion = expectedElements is null ? null : "1.0";
        requests
            .Select(q => q.TryGetValue("includeOptionalElements", out var elements) ? elements : null)
            .ShouldBe([expectedElements, expectedElements]);
        apiVersions.ShouldBe([expectedVersion, expectedVersion]);
        if (mediaType == PlexMediaType.MusicTrack)
        {
            var streams = result.Value[0].Media.Single().Parts.Single().Stream;
            streams
                .Select(x => x.StreamType)
                .ShouldBe([Reaparr.Domain.StreamType.Lyrics, Reaparr.Domain.StreamType.Audio]);
            (streams[1].Codec, streams[1].BitDepth, streams[1].SamplingRate, streams[1].BitrateMode).ShouldBe(
                ("flac", 24, 96000, "vbr")
            );
        }
        var queryVersion = mediaType == PlexMediaType.MusicTrack ? "1.0" : null;
        requests
            .Select(q => q.TryGetValue("X-Plex-Pms-Api-Version", out var version) ? version : null)
            .ShouldBe([queryVersion, queryVersion]);
        requests.Any(q => q.ContainsKey("includeMeta")).ShouldBeFalse();
        requests.Select(q => q["includeGuids"]).ShouldBe(["1", "1"]);
        requests.Any(q => q.ContainsKey("includeElements")).ShouldBeFalse();
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRetryTheSameOffsetWithinOneBudget_WhenPagesTimeOut(bool exhaustRetries)
    {
        // Arrange
        await SetupDatabase(9207, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        using var logs = TestCorrelator.CreateContext();
        using var fixture = new PlexApiHttpClientFixture(Log);
        var total = exhaustRetries ? 63 : 41;
        var requests = new List<(int Start, int Size)>();
        var received = new List<int>();
        var factory = fixture.CreateFactory(
            (request, _) =>
            {
                var query = request.ParseQueryToDictionary();
                var start = int.Parse(query["X-Plex-Container-Start"]);
                var size = int.Parse(query["X-Plex-Container-Size"]);
                requests.Add((start, size));
                query["type"].ShouldBe("1");
                query.ContainsKey("sort").ShouldBeFalse();
                query["includeOptionalElements"].ShouldBe("Stream");
                if (start == 0 && size == 32 && requests.Count == 1)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                if (start == 32 && (exhaustRetries || size == 9))
                    throw new Polly.Timeout.TimeoutRejectedException(TimeSpan.FromSeconds(30));
                if (start == 32 && size == 2)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.GatewayTimeout));

                var items = Enumerable.Range(start + 1, size).Select(id => CreateItem(id, "movie")).ToArray();
                return Task.FromResult(
                    CreateResponse(total, start, items)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK)
                );
            }
        );
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    library.PlexServerId,
                    It.Is<PlexApiClientOptions>(options => options.Timeout == 30 && options.RetryCount == 3),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                (int _, PlexApiClientOptions options, CancellationToken _) =>
                    Result.Ok(factory.CreateClient("test-token", options with { ConnectionUrl = "http://plex.test" }))
            )
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(item => item.Total == total && item.MediaType == PlexMediaType.Movie)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(exhaustRetries ? 1 : 5));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 32)
        );

        // Assert
        if (exhaustRetries)
        {
            result.IsFailed.ShouldBeTrue(result.ToString());
            result.IsCancelled.ShouldBeFalse();
            result.Has408RequestTimeout().ShouldBeTrue();
            result.Errors.Count.ShouldBe(1);
            requests.ShouldBe([(0, 32), (0, 32), (32, 31), (32, 7), (32, 1), (32, 1)]);
            received.ShouldBe([32]);
        }
        else
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.Select(item => item.RatingKey).ShouldBe(Enumerable.Range(1, total));
            requests.ShouldBe([(0, 32), (0, 32), (32, 9), (32, 2), (32, 1), (33, 2), (35, 4), (39, 2)]);
            received.ShouldBe([32, 33, 35, 39, 41]);
        }
        TestCorrelator
            .GetLogEventsFromContextId(logs.Id)
            .Where(entry => entry.Level == LogEventLevel.Warning && entry.GetIntProperty("Offset") == 32)
            .Select(entry => entry.GetIntProperty("PageSize"))
            .ShouldBe(exhaustRetries ? new int?[] { 7, 1, 1 } : [2, 1]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    private static PlexLibrary CreateMovieLibrary() =>
        new()
        {
            Id = 4,
            PlexServerId = 9,
            Key = "17",
            Type = PlexMediaType.Movie,
            Title = "Source library",
            Uuid = "source-library",
            Language = "en",
            CreatedAt = null,
            UpdatedAt = null,
            ScannedAt = null,
            ContentChangedAt = 1,
        };

    private static Metadata CreateItem(int ratingKey, string type) =>
        new()
        {
            RatingKey = ratingKey.ToString(),
            Key = $"/library/metadata/{ratingKey}",
            Type = type,
            Title = $"Track {ratingKey}",
            Index = ratingKey,
            AddedAt = 1,
            SkipChildren = SkipChildren.CreateBoolean(false),
            SkipParent = SkipParent.CreateBoolean(false),
        };

    private static ListContentResponse CreateResponse(long? total, long offset, params Metadata[] items) =>
        CreateResponse(total, offset, items.Length, items);

    private static ListContentResponse CreateResponse(long? total, long offset, long size, params Metadata[] items) =>
        new()
        {
            StatusCode = 200,
            RawResponse = new HttpResponseMessage(HttpStatusCode.OK),
            MediaContainerWithMetadata = new MediaContainerWithMetadata
            {
                MediaContainer = new MediaContainerWithMetadataMediaContainer
                {
                    TotalSize = total,
                    Offset = offset,
                    Size = size,
                    Metadata = items.ToList(),
                },
            },
        };
}
