using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using LukeHagar.PlexAPI.SDK;
using LukeHagar.PlexAPI.SDK.Models.Components;
using LukeHagar.PlexAPI.SDK.Models.Errors;
using LukeHagar.PlexAPI.SDK.Models.Requests;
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
        var sdk = new Mock<IPlexAPI>();
        sdk.Setup(x => x.Library.GetSectionsAsync())
            .ReturnsAsync(
                new GetSectionsResponse
                {
                    StatusCode = 200,
                    RawResponse = new HttpResponseMessage(HttpStatusCode.OK),
                    Object = new GetSectionsResponseBody
                    {
                        MediaContainer = new GetSectionsMediaContainer
                        {
                            Directory = hasDirectory ? [] : null,
                            Size = size,
                            TotalSize = total,
                        },
                    },
                }
            );
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>(), It.IsAny<CancellationToken>())
            )
            .Returns(sdk.Object);

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBe(authoritative);
        result.Errors.Count.ShouldBe(authoritative ? 0 : 1);
        if (authoritative)
            result.Value.ShouldBeEmpty();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldFailWithoutInventoryAndOnlyPreserveUnexpectedTransportExceptions(bool refused)
    {
        // Arrange
        await SetupDatabase(9302, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var exception = refused
            ? new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused))
            : new HttpRequestException("TLS handshake failed", new AuthenticationException());
        var sdk = new Mock<IPlexAPI>();
        sdk.Setup(x => x.Library.GetSectionsAsync()).ThrowsAsync(exception).Verifiable(Times.Once());
        var factory = Mock.Mock<IPlexApiClientFactory>();
        factory
            .Setup(x => x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>(), CancellationToken))
            .Returns(sdk.Object)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new GetLibrarySectionsCommand(serverId), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ValueOrDefault.ShouldBeNull();
        result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe(502);
        if (refused)
        {
            result.Errors.Select(x => x.Message).ShouldContain("Plex server refused the connection");
            result.Errors.OfType<ExceptionalError>().ShouldBeEmpty();
        }
        else
            result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(exception);
        sdk.Verify();
        factory.Verify();
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.InternalServerError)]
    public async Task ShouldFailSectionFetchAndKeepOnlyUnexpectedSdkExceptions(HttpStatusCode status)
    {
        // Arrange
        await SetupDatabase(9302, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        using var response = new HttpResponseMessage(status);
        var exception = new SDKException("API error occurred", response, string.Empty);
        var sdk = new Mock<IPlexAPI>();
        sdk.Setup(x => x.Library.GetSectionsAsync()).ThrowsAsync(exception).Verifiable(Times.Once());
        var factory = Mock.Mock<IPlexApiClientFactory>();
        factory
            .Setup(x => x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>(), CancellationToken))
            .Returns(sdk.Object)
            .Verifiable(Times.Once());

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
        else
        {
            result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe(500);
            result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(exception);
        }
        sdk.Verify();
        factory.Verify();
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
        var sections = new List<LibrarySection>
        {
            new()
            {
                Key = "1",
                Title = "Music",
                Type = MediaTypeString.Artist,
                Language = "en",
                Uuid = "music",
            },
            new()
            {
                Key = "2",
                Title = "Photos",
                Type = MediaTypeString.Photo,
                Language = "en",
                Uuid = "photos",
            },
            new()
            {
                Key = "3",
                Title = "Albums",
                Type = MediaTypeString.PhotoAlbum,
                Language = "en",
                Uuid = "albums",
            },
            new()
            {
                Key = "4",
                Title = "Movies",
                Type = MediaTypeString.Movie,
                Language = "en",
                Uuid = "movies",
            },
            new()
            {
                Key = "5",
                Title = "TV",
                Type = MediaTypeString.TvShow,
                Language = "en",
                Uuid = "tv",
            },
            new()
            {
                Key = "6",
                Title = "Videos",
                Type = MediaTypeString.Movie,
                Language = "en",
                Uuid = "videos",
                Agent = "com.plexapp.agents.none",
                Scanner = "Plex Video Files Scanner",
            },
            new()
            {
                Key = "7",
                Title = "Videos 2",
                Type = MediaTypeString.Movie,
                Language = "en",
                Uuid = "videos2",
                Agent = "tv.plex.agents.none",
                Scanner = "Plex Video Files",
            },
            new()
            {
                Key = "8",
                Title = "Movies 2",
                Type = MediaTypeString.Movie,
                Language = "en",
                Uuid = "movies2",
                Agent = "com.plexapp.agents.none",
                Scanner = "Plex Movie Scanner",
            },
        };
        var sdk = new Mock<IPlexAPI>();
        sdk.Setup(x => x.Library.GetSectionsAsync())
            .ReturnsAsync(
                new GetSectionsResponse
                {
                    StatusCode = 200,
                    RawResponse = new HttpResponseMessage(HttpStatusCode.OK),
                    Object = new GetSectionsResponseBody
                    {
                        MediaContainer = new GetSectionsMediaContainer { Directory = sections },
                    },
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x =>
                x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>(), It.IsAny<CancellationToken>())
            )
            .Returns<string, PlexApiClientOptions, CancellationToken>((_, _, _) => sdk.Object)
            .Verifiable(Times.Once());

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
        MediaTypeString.Artist.ToPlexMediaType().ShouldBe(PlexMediaType.MusicArtist);
        MediaTypeString.Movie.ToPlexMediaType().ShouldBe(PlexMediaType.Movie);
        MediaTypeString.Photo.ToPlexMediaType().ShouldBe(PlexMediaType.PhotoImage);
        MediaTypeString.PhotoAlbum.ToPlexMediaType().ShouldBe(PlexMediaType.PhotoAlbum);
        sdk.Verify();
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }
}
