using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Moq.Protected;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetLibrarySectionsCommandHandlerUnitTests : BaseUnitTest<GetLibrarySectionsCommandHandler>
{
    [Test]
    [Arguments(false, null, null, false)]
    [Arguments(true, null, null, true)]
    [Arguments(true, 1L, null, false)]
    [Arguments(true, 0L, 1L, false)]
    [Arguments(true, 0L, 0L, true)]
    public async Task ShouldAcceptOnlyExplicitConsistentEmptySections(
        bool hasDirectory,
        long? size,
        long? total,
        bool authoritative
    )
    {
        // Arrange
        await SetupDatabase(9302, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var container = new Dictionary<string, object?>();
        if (hasDirectory)
            container["Directory"] = Array.Empty<object>();
        if (size.HasValue)
            container["size"] = size.Value;
        if (total.HasValue)
            container["totalSize"] = total.Value;
        using var fixture = SetSectionsResponse(new { MediaContainer = container });

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBe(authoritative);
        result.Errors.Count.ShouldBe(authoritative ? 0 : 1);
        if (authoritative)
            result.Value.ShouldBeEmpty();
    }

    [Test]
    [Arguments(typeof(SocketException))]
    [Arguments(typeof(AuthenticationException))]
    [Arguments(null)]
    public async Task ShouldFailWithoutInventoryAndOnlyPreserveUnexpectedTransportExceptions(Type? innerType)
    {
        // Arrange
        await SetupDatabase(9302, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        Exception? inner =
            innerType == typeof(SocketException) ? new SocketException((int)SocketError.ConnectionRefused)
            : innerType == typeof(AuthenticationException) ? new AuthenticationException("Invalid certificate")
            : null;
        var exception = new HttpRequestException("Transport failure", inner);
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ThrowsAsync(exception);
        using var fixture = SetupTransport(transport.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ValueOrDefault.ShouldBeNull();
        result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe(502);
        result.Errors.Count.ShouldBe(2);
        if (inner is null)
            result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(exception);
        else
        {
            result.Errors.OfType<ExceptionalError>().ShouldBeEmpty();
            if (inner is SocketException)
                result.Errors.Select(x => x.Message).ShouldContain("Plex server refused the connection");
        }
    }

    [Test]
    public async Task ShouldFailWithoutInventoryAndReport502_WhenPlexTransportIsTemporarilyUnavailable()
    {
        // Arrange
        await SetupDatabase(9302, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var exception = new HttpRequestException("Transport failure", new SocketException((int)SocketError.TryAgain));
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ThrowsAsync(exception);
        using var fixture = SetupTransport(transport.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ValueOrDefault.ShouldBeNull();
        result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe(502);
        result.Errors.OfType<ExceptionalError>().ShouldBeEmpty();
        result.Errors.Select(x => x.Message).ShouldContain("Plex server could not be reached: Transport failure");
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task ShouldFailSectionFetchAndPreserveExpectedHttpStatus(HttpStatusCode status)
    {
        // Arrange
        await SetupDatabase(9302, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(() =>
            {
                var response = new HttpResponseMessage(status);
                if (status == HttpStatusCode.ServiceUnavailable)
                    response.Content = new StringContent(
                        """{"errors":[{"code":503,"status":503,"message":"Maintenance in progress"}]}""",
                        Encoding.UTF8,
                        "application/json"
                    );
                return response;
            });
        using var fixture = SetupTransport(transport.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ValueOrDefault.ShouldBeNull();
        if (status == HttpStatusCode.Unauthorized)
        {
            result.HasPlex401UnauthorizedError().ShouldBeTrue();
            result.HasError<ExceptionalError>(out _).ShouldBeFalse();
        }
        else if (status == HttpStatusCode.ServiceUnavailable)
        {
            result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe(503);
            result.HasError<ExceptionalError>().ShouldBeFalse();
            var error = result.Errors.OfType<PlexError>().Single();
            error.Code.ShouldBe(503);
            error.Status.ShouldBe(503);
            error.Message.ShouldBe("Maintenance in progress");
        }
        else
        {
            result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe(500);
        }
    }

    [Test]
    public async Task ShouldReturnAllSections_WhenPlexMixesVisibilityCodes()
    {
        // Arrange
        await SetupDatabase(9303, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var sections = new[] { Section("1", "Movies", 0), Section("2", "Series", "1"), Section("3", "Archive", 2) };

        static object Section(string key, string title, object hidden) =>
            new
            {
                key,
                title,
                type = "movie",
                language = "en",
                uuid = key,
                hidden,
            };
        using var fixture = SetSectionsResponse(new { MediaContainer = new { Directory = sections } });

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        result.Value.Select(x => (x.Key, x.Title)).ShouldBe([("1", "Movies"), ("2", "Series"), ("3", "Archive")]);
    }

    [Test]
    public async Task ShouldPreserveLiteralBackslashesOnlyInPosixPhotoRootNames()
    {
        // Arrange
        await SetupDatabase(9304, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var section = new
        {
            key = "1",
            title = "Photos",
            type = "photo",
            language = "en",
            uuid = "photos",
            Location = new[]
            {
                new { path = "/photos/Family/" },
                new { path = @"/photos/Family\" },
                new { path = @"D:\Pictures\" },
                new { path = @"//server/share/Albums\" },
                new { path = "/" },
            },
        };
        using var fixture = SetSectionsResponse(new { MediaContainer = new { Directory = new[] { section } } });

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result
            .Value.ShouldHaveSingleItem()
            .PhotoFolders.Select(x => (Path: x.SourceRootPath.ShouldNotBeNull(), x.Title))
            .OrderBy(x => x.Path)
            .ShouldBe(
                new[]
                {
                    ("/photos/Family", "Family"),
                    (@"/photos/Family\", @"Family\"),
                    ("D:/PICTURES", "Pictures"),
                    ("//SERVER/SHARE/ALBUMS", "Albums"),
                    ("/", "/"),
                }.OrderBy(x => x.Item1)
            );
    }

    [Test]
    public async Task ShouldClassifyLibraryFamiliesWithoutChangingItemTypes_WhenReadingSections()
    {
        // Arrange
        await SetupDatabase(9301, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 0;
            config.PlexTvShowLibraryCount = 0;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var sections = new[]
        {
            Section("1", "artist"),
            Section("2", "photo"),
            Section("3", "photoalbum"),
            Section("4", "movie"),
            Section("5", "show"),
            Section("6", "movie", "com.plexapp.agents.none", "Plex Video Files Scanner"),
            Section("7", "movie", "tv.plex.agents.none", "Plex Video Files"),
            Section("8", "movie", "com.plexapp.agents.none", "Plex Movie Scanner"),
        };
        using var fixture = SetSectionsResponse(new { MediaContainer = new { Directory = sections } });

        static object Section(string key, string type, string agent = "", string scanner = "") =>
            new
            {
                key,
                title = $"Library {key}",
                type,
                language = "en",
                uuid = key,
                agent,
                scanner,
            };

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result
            .Value.Select(x => (x.Key, x.Type, x.PlexServerId))
            .ShouldBe([
                ("1", PlexMediaType.MusicArtist, serverId),
                ("2", PlexMediaType.PhotoAlbum, serverId),
                ("3", PlexMediaType.PhotoAlbum, serverId),
                ("4", PlexMediaType.Movie, serverId),
                ("5", PlexMediaType.TvShow, serverId),
                ("6", PlexMediaType.OtherVideos, serverId),
                ("7", PlexMediaType.OtherVideos, serverId),
                ("8", PlexMediaType.Movie, serverId),
            ]);
    }

    private PlexApiHttpClientFixture SetSectionsResponse(object body)
    {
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
                    request.Method.ShouldBe(HttpMethod.Get);
                    request.RequestUri!.AbsolutePath.ShouldEndWith("/library/sections/all");
                    request.Headers.GetValues("X-Plex-Token").Single().ShouldNotBeNullOrWhiteSpace();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(body, options: System.Text.Json.JsonSerializerOptions.Default),
                    };
                }
            );
        return SetupTransport(transport.Object);
    }

    private PlexApiHttpClientFixture SetupTransport(HttpMessageHandler transport)
    {
        var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(transport);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>()))
            .Returns((string token, PlexApiClientOptions options) => factory.CreateClient(token, options));
        return fixture;
    }
}
