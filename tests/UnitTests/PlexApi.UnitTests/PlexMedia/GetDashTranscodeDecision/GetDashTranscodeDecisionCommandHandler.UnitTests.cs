using System.Net;
using LukeHagar.PlexAPI.SDK.Models.Components;
using Moq.Protected;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.PlexApi.UnitTests;

public class GetDashTranscodeDecisionCommandHandlerUnitTests : BaseUnitTest<GetDashTranscodeDecisionCommandHandler>
{
    private GetDashTranscodeDecisionCommand CreateCommand(int plexServerId) =>
        new(plexServerId, IDbContext.PlexLibraries.Single().Id, new TranscodeDecisionRequest(56828, 71, 83));

    private IDisposable SetupFactory(
        HttpStatusCode status,
        object? body = null,
        Action<HttpRequestMessage>? inspect = null,
        bool failMetadata = false
    )
    {
        var fixture = new PlexApiHttpClientFixture(Log);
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
                    if (request.RequestUri!.AbsolutePath == "/library/metadata/56828" && !failMetadata)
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

                    inspect?.Invoke(request);
                    return body.ToJsonHttpResponse(request, status);
                }
            );
        var factory = fixture.CreateFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>()))
            .Returns((string token, PlexApiClientOptions options) => factory.CreateClient(token, options))
            .Verifiable(Times.Once());
        return fixture;
    }

    [Test]
    public async Task ShouldRejectMetadataForAnotherItem_EvenWhenMediaAndPartIdsMatch()
    {
        await SetupDatabase(4113, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var server = await IDbContext.PlexServers.SingleAsync(CancellationToken);
        var paths = new List<string>();
        using var fixture = SetupFactory(
            HttpStatusCode.OK,
            new
            {
                MediaContainer = new
                {
                    Metadata = new[]
                    {
                        new
                        {
                            ratingKey = "56829",
                            Media = new[] { new { id = 71, Part = new[] { new { id = 83 } } } },
                        },
                    },
                },
            },
            request => paths.Add(request.RequestUri!.AbsolutePath),
            failMetadata: true
        );

        var result = await Sut.ExecuteAsync(CreateCommand(server.Id), CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain("56828/71/83");
        paths.ShouldBe(["/library/metadata/56828"]);
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenPlexServerHasNoToken()
    {
        // Arrange
        await SetupDatabase(4101, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        It.IsAny<Mode>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );

        Mock.Mock<IPlexApiClientFactory>()
            .Verify(x => x.CreateClient(It.IsAny<string>(), It.IsAny<PlexApiClientOptions>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPublishInvalidationForSelectedAccount_WhenDecisionRequestReturnsPlexUnauthorized(
        bool failMetadata
    )
    {
        // Arrange
        await SetupDatabase(4103, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var plexServer = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var selectedId = await dbContext
            .PlexAccounts.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);
        await dbContext
            .PlexAccounts.Where(x => x.Id == selectedId)
            .ExecuteUpdateAsync(patch => patch.SetProperty(x => x.IsMain, false), CancellationToken);
        await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == selectedId)
            .ExecuteUpdateAsync(
                patch => patch.SetProperty(x => x.AuthToken, "selected-account-token"),
                CancellationToken
            );
        var accountServers = await dbContext
            .PlexAccountServers.Include(x => x.PlexAccount)
            .OrderBy(x => x.PlexAccountId)
            .ToListAsync(CancellationToken);
        var otherAccountServer = accountServers.Single(x => x.PlexAccountId == selectedId);
        var selectedAccountServer = accountServers.Single(x => x.PlexAccountId != selectedId);
        var removed = await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == selectedId)
            .ExecuteDeleteAsync(CancellationToken);
        removed.ShouldBe(1);
        var selectedAccountId = selectedAccountServer.PlexAccountId;
        var selectedDisplayName = selectedAccountServer.PlexAccount!.DisplayName;
        var savedAccountStates = await dbContext
            .PlexAccounts.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.IsValidated,
                x.IsEnabled,
            })
            .ToListAsync(CancellationToken);
        string? actualToken = null;
        var rejected = new List<string>();
        using var fixture = SetupFactory(
            HttpStatusCode.Unauthorized,
            inspect: request =>
            {
                rejected.Add(request.RequestUri!.AbsolutePath);
                actualToken = request.Headers.GetValues("X-Plex-Token").Single();
            },
            failMetadata: failMetadata
        );
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<PlexAccountInvalidatedNotification>(n =>
                        n.PlexAccountId == selectedAccountId && n.PlexAccountDisplayName == selectedDisplayName
                    ),
                    Mode.WaitForAll,
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(CreateCommand(plexServer.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
        savedAccountStates.ShouldBe(
            await dbContext
                .PlexAccounts.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.IsValidated,
                    x.IsEnabled,
                })
                .ToListAsync(CancellationToken)
        );
        selectedAccountServer.AuthToken.ShouldNotBe(otherAccountServer.AuthToken);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.Is<PlexAccountInvalidatedNotification>(n =>
                            n.PlexAccountId == otherAccountServer.PlexAccountId
                        ),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        actualToken.ShouldBe(selectedAccountServer.AuthToken);
        rejected.ShouldBe([failMetadata ? "/library/metadata/56828" : "/video/:/transcode/universal/decision"]);
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.RequestTimeout)]
    public async Task ShouldNotPublishInvalidation_WhenDecisionRequestReturnsNonUnauthorizedFailure(
        HttpStatusCode statusCode
    )
    {
        // Arrange
        await SetupDatabase(4104, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var plexServer = await dbContext.PlexServers.SingleAsync(CancellationToken);
        using var fixture = SetupFactory(statusCode);

        // Act
        var result = await Sut.ExecuteAsync(CreateCommand(plexServer.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.HasPlex401UnauthorizedError().ShouldBeFalse();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        It.IsAny<Mode>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotPublishInvalidation_WhenDecisionRequestIsCancelled(bool failMetadata)
    {
        // Arrange
        await SetupDatabase(4105, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var plexServer = await dbContext.PlexServers.SingleAsync(CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        using var fixture = SetupFactory(
            HttpStatusCode.OK,
            inspect: CancelOnInspect(cancellation),
            failMetadata: failMetadata
        );

        // Act
        var result = await Sut.ExecuteAsync(CreateCommand(plexServer.Id), cancellation.Token);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        It.IsAny<Mode>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
    }

    private static Action<HttpRequestMessage> CancelOnInspect(CancellationTokenSource cancellation) =>
        _ =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
        };

    [Test]
    public async Task ShouldRejectPlayback_WhenPlexReportsTooManyActiveStreamsOverHttp200()
    {
        // Arrange
        await SetupDatabase(4112, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var server = await IDbContext.PlexServers.SingleAsync(CancellationToken);
        const string reason = "You have too many active streams.";
        using var fixture = SetupFactory(
            HttpStatusCode.OK,
            new
            {
                MediaContainer = new
                {
                    size = 0,
                    generalDecisionCode = 2007,
                    generalDecisionText = reason,
                },
            }
        );

        // Act
        var result = await Sut.ExecuteAsync(CreateCommand(server.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        var error = result.Errors.Single().ShouldBeOfType<PlexError>();
        error.Code.ShouldBe(2007);
        error.Message.ShouldBe(reason);
        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenDecisionResponseIsMissingMediaContainer()
    {
        // Arrange
        await SetupDatabase(4102, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        using var fixture = SetupFactory(HttpStatusCode.OK, new MediaContainerWithDecision { MediaContainer = null });

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldContain(x => x.Message.Contains("missing MediaContainer"));

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    [Arguments(42)]
    [Arguments("42")]
    public async Task ShouldReturnMappedDecisionSummary_WhenDecisionContainsVideoAndAudioStreams(object sectionId)
    {
        // Arrange
        await SetupDatabase(4103, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var response = Newtonsoft.Json.Linq.JObject.Parse(FakePlexApiData.GetMakeDecisionMediaContainerJsonText());
        response["MediaContainer"]!["Metadata"]![0]!["librarySectionID"] = new Newtonsoft.Json.Linq.JValue(sectionId);
        using var fixture = SetupFactory(HttpStatusCode.OK, response, request =>
        {
            request.RequestUri!.AbsolutePath.ShouldBe("/video/:/transcode/universal/decision");
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            query["protocol"].ShouldBe("dash");
            query["directPlay"].ShouldBe("1");
            query["path"].ShouldBe("/library/metadata/56828");
            query["mediaIndex"].ShouldBe("0");
            query["partIndex"].ShouldBe("0");
        });

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Value.GeneralDecisionCode.ShouldBe("1001");
        result.Value.GeneralDecisionText.ShouldBe("Direct play not available; Conversion OK.");
        result.Value.TranscodeDecisionCode.ShouldBe("1001");
        result.Value.TranscodeDecisionText.ShouldBe("Direct play not available; Conversion OK.");
        result.Value.VideoDecision.ShouldBe("Copy");
        result.Value.AudioDecision.ShouldBe("Copy");
        result.Value.TranscodedQuality.ShouldBe(VideoQuality.FullHD);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldResolveQualityFromWidth_WhenStreamTitleDoesNotContainAResolution()
    {
        // Arrange
        await SetupDatabase(4104, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionMediaContainerWithWidthFallback();
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.TranscodedQuality.ShouldBe(VideoQuality.UHD_4K);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    public static IEnumerable<Func<(Action<MakeDecisionMediaContainerConfig>, VideoQuality)>> QualityCases()
    {
        yield return () =>
            (
                config =>
                {
                    config.MediaVideoResolution = "720p";
                    config.VideoStreams.Clear();
                    config.VideoStreams.Add(new MakeDecisionVideoStreamConfig { DisplayTitle = "Video Stream" });
                },
                VideoQuality.HD
            );

        yield return () =>
            (
                config =>
                {
                    config.MediaVideoResolution = "weird-resolution";
                    config.VideoStreams.Clear();
                    config.VideoStreams.Add(
                        new MakeDecisionVideoStreamConfig
                        {
                            DisplayTitle = "Video Stream",
                            ExtendedDisplayTitle = "Video Stream",
                            Width = 3840,
                            Height = 2160,
                        }
                    );
                },
                VideoQuality.UHD_4K
            );

        yield return () =>
            (
                config =>
                {
                    config.MediaVideoResolution = null;
                    config.MediaWidth = null;
                    config.MediaHeight = null;
                    config.VideoStreams.Clear();
                    config.VideoStreams.Add(
                        new MakeDecisionVideoStreamConfig
                        {
                            DisplayTitle = "Video Stream",
                            ExtendedDisplayTitle = "Video Stream",
                            Width = 1280,
                            Height = null,
                        }
                    );
                },
                VideoQuality.HD
            );

        yield return () =>
            (
                config =>
                {
                    config.MediaVideoResolution = null;
                    config.MediaWidth = null;
                    config.MediaHeight = null;
                    config.VideoStreams.Clear();
                    config.VideoStreams.Add(
                        new MakeDecisionVideoStreamConfig
                        {
                            DisplayTitle = "Video Stream",
                            ExtendedDisplayTitle = "Video Stream",
                            Width = null,
                            Height = 576,
                        }
                    );
                },
                VideoQuality.DVD
            );

        yield return () =>
            (
                config =>
                {
                    config.MediaVideoResolution = null;
                    config.MediaWidth = 640;
                    config.MediaHeight = null;
                    config.VideoStreams.Clear();
                    config.VideoStreams.Add(
                        new MakeDecisionVideoStreamConfig
                        {
                            DisplayTitle = "Video Stream",
                            ExtendedDisplayTitle = "Video Stream",
                            Width = null,
                            Height = null,
                        }
                    );
                },
                VideoQuality.nHD
            );
    }

    [Test]
    [MethodDataSource(nameof(QualityCases))]
    public async Task ShouldResolveExpectedQuality_ForDifferentDecisionPayloadShapes(
        Action<MakeDecisionMediaContainerConfig> options,
        VideoQuality expectedQuality
    )
    {
        // Arrange
        await SetupDatabase(4105, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionMediaContainer(options);
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.TranscodedQuality.ShouldBe(expectedQuality);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldChooseHighestAvailableQuality_WhenDecisionContainsMultipleVideoVariants()
    {
        // Arrange
        await SetupDatabase(4106, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionMediaContainer(config =>
        {
            config.MediaVideoResolution = "480p";
            config.VideoStreams.Clear();
            config.VideoStreams.Add(
                new MakeDecisionVideoStreamConfig
                {
                    DisplayTitle = "480p",
                    ExtendedDisplayTitle = "480p",
                    Width = 854,
                    Height = 480,
                }
            );
            config.VideoStreams.Add(
                new MakeDecisionVideoStreamConfig
                {
                    DisplayTitle = "1080p",
                    ExtendedDisplayTitle = "1080p",
                    Width = 1920,
                    Height = 1080,
                }
            );
            config.VideoStreams.Add(
                new MakeDecisionVideoStreamConfig
                {
                    DisplayTitle = "2160p",
                    ExtendedDisplayTitle = "2160p",
                    Width = 3840,
                    Height = 2160,
                }
            );
        });
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.TranscodedQuality.ShouldBe(VideoQuality.UHD_4K);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldSuggestDirectClient_WhenPlexDecidesDirectPlay()
    {
        // Arrange
        await SetupDatabase(4108, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionDirectPlayMediaContainer();
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.SuggestedClientType.ShouldBe(PlexDownloadClientType.Direct);
        result.Value.PartDecision.ShouldBe("directplay");
        result.Value.VideoDecision.ShouldBe("unknown");
        result.Value.AudioDecision.ShouldBe("unknown");
        result.Value.TranscodedQuality.ShouldBe(VideoQuality.SD);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldResolveQualityFromFactoryData_WhenDisplayTitleDoesNotMatchDimensions()
    {
        // Arrange
        await SetupDatabase(4107, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionMediaContainerWithMismatchedDisplayTitle();
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.GeneralDecisionCode.ShouldBe("1001");
        result.Value.TranscodeDecisionCode.ShouldBe("1001");
        result.Value.VideoDecision.ShouldBe("Transcode");
        result.Value.AudioDecision.ShouldBe("Transcode");
        result.Value.TranscodedQuality.ShouldBe(VideoQuality.SD);

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldNotLogTranscodeWarnings_WhenStreamDecisionsAreUnknown()
    {
        // Arrange
        await SetupDatabase(4109, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionDirectPlayMediaContainer();
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);
        using var logContext = TestCorrelator.CreateContext();

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.VideoDecision.ShouldBe("unknown");
        result.Value.AudioDecision.ShouldBe("unknown");
        var logEvents = TestCorrelator.GetLogEventsFromCurrentContext();
        logEvents.Where(x => x.Level == LogEventLevel.Warning).ShouldBeEmpty();
        logEvents.ShouldContain(x =>
            x.Level == LogEventLevel.Information && x.RenderMessage().Contains("video decision is unknown")
        );
        logEvents.ShouldContain(x =>
            x.Level == LogEventLevel.Information && x.RenderMessage().Contains("audio decision is unknown")
        );

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldNotLogTranscodeWarnings_WhenStreamDecisionsAreCopy()
    {
        // Arrange
        await SetupDatabase(4110, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionMediaContainer();
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);
        using var logContext = TestCorrelator.CreateContext();

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.VideoDecision.ShouldBe("Copy");
        result.Value.AudioDecision.ShouldBe("Copy");
        var logEvents = TestCorrelator.GetLogEventsFromCurrentContext();
        logEvents.Where(x => x.Level == LogEventLevel.Warning).ShouldBeEmpty();
        logEvents.ShouldNotContain(x => x.RenderMessage().Contains("decision is unknown"));

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldLogTranscodeWarnings_WhenStreamDecisionsAreConfirmedTranscode()
    {
        // Arrange
        await SetupDatabase(4111, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;

        var plexServer = await dbContext.PlexServers.FirstOrDefaultAsync(CancellationToken);
        plexServer.ShouldNotBeNull();

        var mediaContainer = FakePlexApiData.GetMakeDecisionMediaContainerWithMismatchedDisplayTitle();
        using var fixture = SetupFactory(HttpStatusCode.OK, mediaContainer);
        using var logContext = TestCorrelator.CreateContext();

        var command = CreateCommand(plexServer.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.VideoDecision.ShouldBe("Transcode");
        result.Value.AudioDecision.ShouldBe("Transcode");
        var logEvents = TestCorrelator.GetLogEventsFromCurrentContext();
        var warnings = logEvents.Where(x => x.Level == LogEventLevel.Warning).ToList();
        warnings.Count(x => x.RenderMessage().Contains("Video is being transcoded")).ShouldBe(1);
        warnings.Count(x => x.RenderMessage().Contains("Audio is being transcoded")).ShouldBe(1);
        logEvents.ShouldNotContain(x => x.RenderMessage().Contains("decision is unknown"));

        Mock.Mock<IPlexApiClientFactory>().Verify();
    }
}
