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
    private void SetupFactory(int serverId, HttpMessageHandler transport)
    {
        var factory = PlexApiHttpClientFixture.CreateDirectFactory(transport);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClientAsync(
                    serverId,
                    It.Is<PlexApiClientOptions>(options => options.Timeout == 30 && options.RetryCount == 3),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                (int _, PlexApiClientOptions options, CancellationToken _) =>
                    Result.Ok(factory.CreateClient("test-token", options with { ConnectionUrl = "http://plex.test" }))
            )
            .Verifiable(Times.Once());
    }

    [Test]
    [Arguments(0L)]
    [Arguments(null)]
    public async Task ShouldAcceptOnlyExplicitZeroAsEmpty_WithoutFetchingPages(long? total)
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
                    query["X-Plex-Container-Size"].ShouldBe("0");
                    query["type"].ShouldBe("1");
                    query["sort"].ShouldBe("titleSort:asc");
                    query.ContainsKey("includeOptionalElements").ShouldBeFalse();
                    request.Headers.Contains("X-Plex-Pms-Api-Version").ShouldBeFalse();
                    return CreateResponse(total, 0)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Once());
        SetupFactory(library.PlexServerId, transport.Object);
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
            result.Value.ShouldBeEmpty();
        }
        else
        {
            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
        }
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments("complete")]
    [Arguments("truncated")]
    [Arguments("overlapping")]
    public async Task ShouldReturnOnlyCompleteInventory_WhenFetchingPagedMedia(string scenario)
    {
        // Arrange
        await SetupDatabase(9206, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = new[]
        {
            CreateItem(1, "movie"),
            CreateItem(2, "movie"),
            CreateItem(3, "movie"),
            CreateItem(4, "movie"),
        };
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
                    if (start == 2 && scenario == "truncated")
                        page = [];
                    if (start == 2 && scenario == "overlapping")
                        page[0] = items[1];
                    return CreateResponse(items.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library.PlexServerId, transport.Object);
        var progress = new LibraryProgress
        {
            PlexLibraryId = library.Id,
            PlexLibraryType = library.Type,
            Items =
            [
                new LibraryProgressItem
                {
                    MediaType = PlexMediaType.Movie,
                    Received = 0,
                    Total = 2,
                    TimeRemaining = TimeSpan.Zero,
                },
            ],
        };
        Mock.Mock<ILibrarySyncProgressStore>().Setup(x => x.Get(library.Id)).Returns(progress);

        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateItemAsync(library.Id, It.IsAny<LibraryProgressItem>()))
            .Callback<int, LibraryProgressItem>((_, item) => item.Total.ShouldBe(4))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        if (scenario != "complete")
        {
            result.IsFailed.ShouldBeTrue();
            result.Errors.Count.ShouldBe(1);
            if (scenario == "overlapping")
            {
                result.Errors[0].Message.ShouldContain(library.Name);
                result.Errors[0].Message.ShouldContain(library.Id.ToString());
            }
            result.IsCancelled.ShouldBeFalse();
        }
        else
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Value.Select(x => x.RatingKey).ShouldBe([1, 2, 3, 4]);
        }
        requests
            .Select(q => (q["X-Plex-Container-Start"], q["X-Plex-Container-Size"]))
            .ShouldBe([("0", "0"), ("0", "2"), ("2", "2")]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify(x => x.Get(library.Id), Times.Never());
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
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
            .Verifiable(Times.Exactly(5));
        SetupFactory(library.PlexServerId, transport.Object);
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
        requests.ShouldBe([(0, 0), (0, 6), (3, 6), (6, 4), (9, 1)]);
        received.ShouldBe([3, 6, 9, 10]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldFailClosed_WhenPageIsEmptyBeforeReportedEnd()
    {
        // Arrange
        await SetupDatabase(9209, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = Enumerable.Range(1, 8).Select(id => CreateItem(id, "movie")).ToArray();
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
                    var page = start == 4 ? Array.Empty<Metadata>() : items.Skip(start).Take(size).ToArray();
                    return CreateResponse(items.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library.PlexServerId, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie && p.Total == 8)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 4)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].Message.ShouldContain("incomplete library media page");
        requests.ShouldBe([(0, 0), (0, 4), (4, 4)]);
        received.ShouldBe([4]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldFailClosed_WhenReportedPageSizeDoesNotMatchItems()
    {
        // Arrange
        await SetupDatabase(9210, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = Enumerable.Range(1, 4).Select(id => CreateItem(id, "movie")).ToArray();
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
                    var page = start == 0 ? items.Take(3).ToArray() : Array.Empty<Metadata>();
                    return CreateResponse(items.Length, start, 4, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(2));
        SetupFactory(library.PlexServerId, transport.Object);

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 4)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].Message.ShouldContain("reported size does not match");
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldFailClosed_WhenPageExceedsRequestedWindow()
    {
        // Arrange
        await SetupDatabase(9211, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = Enumerable.Range(1, 4).Select(id => CreateItem(id, "movie")).ToArray();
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
                    var page = start == 0 ? items.Take(3).ToArray() : Array.Empty<Metadata>();
                    return CreateResponse(items.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(2));
        SetupFactory(library.PlexServerId, transport.Object);

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].Message.ShouldContain("more library media items than requested");
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldFailClosed_WhenTotalShrinksMidEnumeration()
    {
        // Arrange
        await SetupDatabase(9212, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = Enumerable.Range(1, 4).Select(id => CreateItem(id, "movie")).ToArray();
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
                    var page = items.Skip(start).Take(size).ToArray();
                    var total = start == 2 ? 3L : items.Length;
                    return CreateResponse(total, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library.PlexServerId, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie && p.Total == 4)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 2)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].Message.ShouldContain("shrank the library media total");
        requests.ShouldBe([(0, 0), (0, 2), (2, 2)]);
        received.ShouldBe([2]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldContinueToGrownTotal_WhenTotalGrowsMidEnumeration()
    {
        // Arrange
        await SetupDatabase(9213, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexTvShowLibraryCount = 0;
            config.MovieCount = 0;
        });
        var library = await IDbContext.PlexLibraries.SingleAsync(CancellationToken);
        var items = Enumerable.Range(1, 6).Select(id => CreateItem(id, "movie")).ToArray();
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
                    var page = items.Skip(start).Take(size).ToArray();
                    var total = start == 0 ? 4L : items.Length;
                    return CreateResponse(total, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(4));
        SetupFactory(library.PlexServerId, transport.Object);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p => p.MediaType == PlexMediaType.Movie && p.Total >= 4 && p.Total <= 6)
                )
            )
            .Callback<int, LibraryProgressItem>((_, item) => received.Add(item.Received))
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
        requests.ShouldBe([(0, 0), (0, 2), (2, 2), (4, 2)]);
        received.ShouldBe([2, 4, 6]);
        transport.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReduceTimedOutStreamPagesAtTheSameOffset_WithoutAcceptingPartialResults(bool recover)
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
                    if (size > 0)
                        query["includeOptionalElements"].ShouldBe("Stream");
                    if (start == 250 && (!recover || size > 100))
                        return new HttpResponseMessage(HttpStatusCode.RequestTimeout) { RequestMessage = request };

                    var page = Enumerable.Range(start + 1, size).Select(id => CreateItem(id, "episode")).ToArray();
                    return CreateResponse(501, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(recover ? 9 : 6));
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(transport.Object);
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
            .Verifiable(Times.Exactly(recover ? 6 : 1));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Episode, 250)
        );

        // Assert
        if (recover)
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.Select(item => item.RatingKey).ShouldBe(Enumerable.Range(1, 501));
            requests.ShouldBe([
                (0, 0),
                (0, 250),
                (250, 250),
                (250, 125),
                (250, 62),
                (312, 62),
                (374, 62),
                (436, 62),
                (498, 3),
            ]);
            received.ShouldBe([250, 312, 374, 436, 498, 501]);
        }
        else
        {
            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
            result.Has408RequestTimeout().ShouldBeTrue();
            requests.ShouldBe([(0, 0), (0, 250), (250, 250), (250, 125), (250, 62), (250, 31)]);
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
                    var query = request.ParseQueryToDictionary();
                    requests.Add(query);
                    apiVersions.Add(
                        request.Headers.TryGetValues("X-Plex-Pms-Api-Version", out var versions)
                            ? versions.Single()
                            : null
                    );
                    var start = int.Parse(query["X-Plex-Container-Start"]);
                    var size = int.Parse(query["X-Plex-Container-Size"]);
                    var available = query.ContainsKey("unwatched") ? [] : items;
                    var page = available.Skip(start).Take(size).ToArray();
                    return CreateResponse(available.Length, start, page)
                        .MediaContainerWithMetadata.ToJsonHttpResponse(request, HttpStatusCode.OK);
                }
            )
            .Verifiable(Times.Exactly(3));
        SetupFactory(library.PlexServerId, transport.Object);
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
            .ShouldBe([("0", "0", false), ("0", "2", false), ("2", "1", false)]);
        var expectedWireType = mediaType switch
        {
            PlexMediaType.Movie or PlexMediaType.OtherVideos => 1,
            PlexMediaType.TvShow => 2,
            PlexMediaType.Episode => 4,
            PlexMediaType.MusicTrack => 10,
            PlexMediaType.MusicArtist => 8,
            PlexMediaType.PhotoImage => 13,
            _ => throw new ArgumentOutOfRangeException(nameof(mediaType), mediaType, null),
        };
        requests.Select(q => q["type"]).ShouldBe(Enumerable.Repeat(expectedWireType.ToString(), 3));
        requests.Select(q => q["sort"]).ShouldBe(Enumerable.Repeat("titleSort:asc", 3));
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
            .ShouldBe([null, expectedElements, expectedElements]);
        apiVersions.ShouldBe([null, expectedVersion, expectedVersion]);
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
        var total = exhaustRetries ? 15 : 17;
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
                query["sort"].ShouldBe("titleSort:asc");
                if (size > 0)
                    query["includeOptionalElements"].ShouldBe("Stream");
                if (size == 0 && requests.Count == 1)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestTimeout));
                if (start == 0 && size == 8 && requests.Count == 3)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                if (start == 8 && (exhaustRetries || size == 8))
                    throw new Polly.Timeout.TimeoutRejectedException(TimeSpan.FromSeconds(30));
                if (start == 8 && size == 4)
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
            .Verifiable(Times.Exactly(exhaustRetries ? 1 : 6));

        // Act
        var result = await TestHandlerExecuteAsync<List<LibraryMediaItemDTO>>(
            new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.Movie, 8)
        );

        // Assert
        if (exhaustRetries)
        {
            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
            result.Errors.Count.ShouldBe(1);
            result.Has408RequestTimeout().ShouldBeTrue();
            requests.ShouldBe([(0, 0), (0, 0), (0, 8), (0, 8), (8, 7), (8, 3), (8, 1), (8, 1)]);
            received.ShouldBe([8]);
        }
        else
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            result.Errors.Count.ShouldBe(0);
            result.Value.Select(item => item.RatingKey).ShouldBe(Enumerable.Range(1, total));
            requests.ShouldBe([
                (0, 0),
                (0, 0),
                (0, 8),
                (0, 8),
                (8, 8),
                (8, 4),
                (8, 2),
                (10, 2),
                (12, 2),
                (14, 2),
                (16, 1),
            ]);
            received.ShouldBe([8, 10, 12, 14, 16, 17]);
        }
        TestCorrelator
            .GetLogEventsFromContextId(logs.Id)
            .Where(entry => entry.Level == LogEventLevel.Warning && entry.GetIntProperty("Offset") == 8)
            .Select(entry => entry.GetIntProperty("PageSize"))
            .ShouldBe(exhaustRetries ? new int?[] { 3, 1 } : [4, 2]);
        Mock.Mock<IPlexApiClientFactory>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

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
