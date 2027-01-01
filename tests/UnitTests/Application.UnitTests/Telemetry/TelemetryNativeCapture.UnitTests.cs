using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Moq.Protected;
using PostHog;
using Reaparr.Identity.Contracts;

namespace Reaparr.Application.UnitTests;

public class TelemetryNativeCaptureUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldExportNativeSettingsProfilesAndOriginalExceptionChains_WhenTelemetryIsConfigured()
    {
        // Arrange
        SetAppBuildInfo(build =>
        {
            build.TelemetryHost = "https://telemetry.example.test";
            build.TelemetryProjectToken = "phc_test";
            build.InformationalVersion = "0.41.0-dev.9";
            build.BuildDate = new DateTimeOffset(2026, 11, 30, 11, 11, 52, TimeSpan.Zero);
        });
        SetAppRuntimeInfo(runtime =>
        {
            runtime.ConfiguredHostPlatform = "private-host-value";
            runtime.IsUnraidHost = true;
        });
        const string identity = "d6d3fd61-601c-4f83-999d-2e9ec6e41113";
        Mock.Mock<IUserService>().Setup(x => x.GetTelemetryId()).ReturnsAsync(identity).Verifiable(Times.Once());
        var bodies = new ConcurrentQueue<string>();
        var requests = new ConcurrentQueue<(HttpMethod Method, Uri? Uri, string? MediaType)>();
        HttpHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .Returns(
                async (HttpRequestMessage request, CancellationToken token) =>
                {
                    requests.Enqueue(
                        (request.Method, request.RequestUri, request.Content?.Headers.ContentType?.MediaType)
                    );
                    bodies.Enqueue(await request.Content!.ReadAsStringAsync(token));
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
                }
            )
            .Verifiable(Times.AtLeastOnce());
        using var httpClient = new HttpClient(HttpHandlerMock.Object);
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient).Verifiable(Times.Once());
        await using var client = new PostHogClient(
            new PostHogOptions
            {
                ProjectToken = "phc_test",
                HostUrl = new Uri("https://telemetry.example.test"),
                BeforeSend = Telemetry.SanitizeExceptionEvent,
                SuperProperties = { ["retry_count"] = 2 },
                EnableCompression = false,
            },
            httpClientFactory: factory.Object
        );
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        var settings = new UserSettings();
        settings.GeneralSettings.ActiveAccountId = 837621;
        settings.DownloadManagerSettings.DownloadSegments = 0;
        settings.DownloadManagerSettings.KeepCompletedInDownloadFolder = false;
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["09:00"] = 100, ["18:00"] = null },
            },
        };
        settings.NetworkSettings.ReverseProxyUrl = "http://192.168.1.5:5000/reaparr?section=42";
        settings.NetworkSettings.BasePath = "/private-base";
        settings.NetworkSettings.AllowedProxyIps = ["203.0.113.42"];
        settings.AuthenticationSettings.HeaderAuthentication.TrustedProxies = ["198.51.100.7"];
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("private-plex-server-name", "private-machine-identifier")
        );
        settings.IntegrationsSettings.Sonarr.SonarrApiKey = "excluded-legacy-api-key";
        using var telemetry = new Telemetry(
            client,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            Mock.Mock<IUserService>().Object,
            source,
            settings
        );
        using var activity = new Activity(
            nameof(ShouldExportNativeSettingsProfilesAndOriginalExceptionChains_WhenTelemetryIsConfigured)
        )
            .SetIdFormat(ActivityIdFormat.W3C)
            .Start();
        const string session = "0197af2c-8533-71b3-a351-80da30db084a";
        activity.SetTag(TelemetryProtocol.SessionIdTag, session);
        var formatFailure = Should.Throw<FormatException>(() =>
            int.Parse("private-input-text", System.Globalization.CultureInfo.InvariantCulture)
        );
        var exception = new AggregateException(
            CreateException(),
            new HttpRequestException(
                HttpRequestError.ConnectionError,
                "private-request-text",
                new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused),
                HttpStatusCode.ServiceUnavailable
            ),
            new JsonException("private-json-text", "$.private-field", 0, 37),
            formatFailure
        );
        exception.Data["command"] = "private-command-text";
        var seed = new Seed(1824);
        var server = FakeData.GetPlexServer(seed).Generate();
        var connection = FakeData.GetPlexServerConnections(seed, plexServerId: server.Id).Generate();
        var folder = FakeData.GetFolderPaths(seed).Generate();

        // Act
        await telemetry.InitializeAsync();
        telemetry.NotificationsCleared(0);
        telemetry.SetupCompleted();
        telemetry.ScheduleEnforcementChanged(server.Id, true, TelemetryAction.Throttled);
        telemetry.NotificationDeliveryFinished(NotificationTransport.Apprise, NotificationEvent.InstanceReady, 204);
        telemetry.NotificationDeliveryFinished(NotificationTransport.Webhook, NotificationEvent.InstanceReady, 424);
        telemetry.NotificationDeliveryFinished(NotificationTransport.Webhook, NotificationEvent.InstanceReady, null);
        telemetry.PlexServerChanged(TelemetryAction.Enabled, server.Id, server);
        telemetry.PlexConnectionChanged(TelemetryAction.Create, connection, null);
        telemetry.FolderPathChanged(folder, TelemetryAction.Update);
        telemetry.PlexLibraryChanged(server.Id, 23, PlexMediaType.Movie, folder);
        var result = Result.Try((Action)(() => throw exception), ex => new Error("Download failed").CausedBy(ex));
        telemetry.CaptureErrors(result, TelemetryActivity.Download);
        await client.FlushAsync();

        // Assert
        var events = new List<JsonElement>();
        foreach (var body in bodies)
        {
            using var batch = JsonDocument.Parse(body);
            var root = batch.RootElement;
            root.GetProperty("api_key").GetString().ShouldBe("phc_test");
            root.GetProperty("batch").ValueKind.ShouldBe(JsonValueKind.Array);
            events.AddRange(root.GetProperty("batch").EnumerateArray().Select(item => item.Clone()));
        }
        requests.ShouldNotBeEmpty();
        requests.Select(request => request.Method).ShouldAllBe(method => method == HttpMethod.Post);
        requests
            .Select(request => request.Uri)
            .ShouldAllBe(uri => uri == new Uri("https://telemetry.example.test/batch"));
        requests.Select(request => request.MediaType).ShouldAllBe(mediaType => mediaType == "application/json");
        HttpHandlerMock
            .Protected()
            .Verify(
                "SendAsync",
                Times.AtLeastOnce(),
                ItExpr.Is<HttpRequestMessage>(message =>
                    message.Method == HttpMethod.Post
                    && message.RequestUri == new Uri("https://telemetry.example.test/batch")
                    && message.Content!.Headers.ContentType!.MediaType == "application/json"
                ),
                ItExpr.IsAny<CancellationToken>()
            );
        factory.Verify();
        var profileEvent = events.Single(item =>
            item.GetProperty("event").GetString() == TelemetryProtocol.ProfileEvent
        );
        var profileProperties = profileEvent.GetProperty("properties");
        profileProperties.GetProperty(TelemetryProtocol.DistinctId).GetString().ShouldBe(identity);
        foreach (var item in events)
        {
            item.GetProperty("properties").GetProperty("$geoip_disable").GetBoolean().ShouldBeFalse();
        }
        var profile = profileProperties.GetProperty(TelemetryProtocol.PersonProperties);
        var runId = Mock.Container.Resolve<IAppRuntimeInfo>().AppRunId;
        profileProperties.GetProperty(TelemetryProtocol.ApplicationId).GetString().ShouldBe(runId);
        profile.GetProperty(TelemetryProtocol.ApplicationId).GetString().ShouldBe(runId);
        profile.GetProperty("telemetry_enabled").GetBoolean().ShouldBeTrue();
        profile.GetProperty("host_platform").GetString().ShouldBe("unraid");
        profile.GetProperty("host_platform_source").GetString().ShouldBe("detected");
        bodies.ShouldAllBe(body => !body.Contains("private-host-value"));
        profile
            .GetProperty("settings.downloadManagerSettings.keepCompletedInDownloadFolder")
            .GetBoolean()
            .ShouldBeFalse();
        profile.GetProperty("settings.downloadManagerSettings.downloadSegments").GetInt32().ShouldBe(0);
        profile
            .GetProperty("settings.downloadManagerSettings.downloadSchedule")
            .GetProperty("days")
            .GetProperty("Monday")
            .GetProperty("18:00")
            .ValueKind.ShouldBe(JsonValueKind.Null);
        profile.GetProperty("settings.networkSettings.hasReverseProxyUrl").GetBoolean().ShouldBeTrue();
        profile.GetProperty("settings.networkSettings.hasBasePath").GetBoolean().ShouldBeTrue();
        profile.GetProperty("settings.networkSettings.allowedProxyIpCount").GetInt32().ShouldBe(1);
        profile.TryGetProperty("settings.networkSettings.reverseProxyUrl", out _).ShouldBeFalse();
        profile.TryGetProperty("settings.networkSettings.basePath", out _).ShouldBeFalse();
        profile.TryGetProperty("settings.networkSettings.allowedProxyIps", out _).ShouldBeFalse();
        profile
            .GetProperty(TelemetryProfileProperty.HeaderAuthentication)
            .GetProperty("trustedProxyCount")
            .GetInt32()
            .ShouldBe(1);
        var serverSettingEntry = profile
            .GetProperty("settings.serverSettings.data")
            .EnumerateArray()
            .ShouldHaveSingleItem();
        serverSettingEntry.GetProperty("allowStreamDownloader").GetBoolean().ShouldBeFalse();
        serverSettingEntry.TryGetProperty("plexServerName", out _).ShouldBeFalse();
        serverSettingEntry.TryGetProperty("machineIdentifier", out _).ShouldBeFalse();
        profile.GetRawText().ShouldNotContain("192.168.1.5");
        profile.GetRawText().ShouldNotContain("private-base");
        profile.GetRawText().ShouldNotContain("203.0.113.42");
        profile.GetRawText().ShouldNotContain("198.51.100.7");
        profile.GetRawText().ShouldNotContain("private-plex-server-name");
        profile.GetRawText().ShouldNotContain("private-machine-identifier");
        profile.GetRawText().ShouldNotContain("excluded-legacy-api-key");
        profileProperties.GetRawText().ShouldNotContain("activeAccountId");
        profile.GetProperty("$name").GetString().ShouldNotBeNullOrWhiteSpace();
        profile
            .GetProperty(TelemetryProfileProperty.BuildTime)
            .GetProperty("informational_version")
            .GetString()
            .ShouldBe("0.41.0-dev.9");
        profile.GetProperty(TelemetryProfileProperty.HasDownloadSchedule).GetBoolean().ShouldBeTrue();
        profile.GetProperty(TelemetryProfileProperty.HasServerScheduleOverride).GetBoolean().ShouldBeFalse();
        profile.TryGetProperty("name", out _).ShouldBeFalse();
        profile.TryGetProperty("email", out _).ShouldBeFalse();
        profile.TryGetProperty("release_version", out _).ShouldBeFalse();
        profile
            .GetProperty(TelemetryProfileProperty.BuildTime)
            .GetProperty(TelemetryProperty.BuildDate)
            .GetDateTimeOffset()
            .ShouldBe(new DateTimeOffset(2026, 11, 30, 11, 11, 52, TimeSpan.Zero));
        profile
            .EnumerateObject()
            .Where(property => property.Name != TelemetryProfileProperty.Name)
            .All(property =>
                property.Name.StartsWith(TelemetryProfileProperty.SettingsPrefix, StringComparison.Ordinal)
                || property.Name
                    is TelemetryProfileProperty.Runtime
                        or TelemetryProfileProperty.BuildTime
                        or TelemetryProfileProperty.TelemetryEnabled
                        or TelemetryProfileProperty.HasDownloadSchedule
                        or TelemetryProfileProperty.HasServerScheduleOverride
                        or TelemetryProperty.HostPlatform
                        or TelemetryProperty.HostPlatformSource
                        or TelemetryProtocol.ApplicationId
            )
            .ShouldBeTrue();
        events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.SetupCompleted))
            .GetProperty("properties")
            .GetProperty(TelemetryProtocol.DistinctId)
            .GetString()
            .ShouldBe(identity);
        var enforcement = events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.ScheduleEnforcementChanged))
            .GetProperty("properties");
        enforcement.GetProperty(TelemetryProperty.Downloads.ScheduleScope).GetString().ShouldBe("server");
        enforcement.GetProperty(TelemetryProperty.Action).GetString().ShouldBe("Throttled");
        enforcement.GetProperty(TelemetryProperty.ServerId).GetInt32().ShouldBe(server.Id);
        events
            .Where(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.NotificationDeliveryFinished))
            .Select(item => item.GetProperty("properties"))
            .Select(p =>
                (
                    p.GetProperty(TelemetryProperty.Provider).GetString(),
                    p.GetProperty(TelemetryProperty.NotificationEvent).GetString(),
                    p.GetProperty(TelemetryProperty.Outcome).GetString(),
                    p.TryGetProperty(TelemetryProperty.HttpStatusCode, out var code) ? code.GetInt32() : (int?)null
                )
            )
            .OrderBy(x => x.Item4)
            .ShouldBe([
                ("Webhook", "InstanceReady", "Failed", null),
                ("Apprise", "InstanceReady", "Succeeded", 204),
                ("Webhook", "InstanceReady", "Failed", 424),
            ]);
        var business = events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.NotificationsCleared))
            .GetProperty("properties");
        business.GetProperty(TelemetryProperty.DeletedCount).GetInt32().ShouldBe(0);
        business.GetProperty(TelemetryProperty.Outcome).GetString().ShouldBe(nameof(TelemetryOutcome.NoOp));
        business.GetProperty("$app_version").GetString().ShouldBe("0.41.0-dev.9");
        business.TryGetProperty("release_version", out _).ShouldBeFalse();
        var serverProperties = events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.PlexServerChanged))
            .GetProperty("properties")
            .GetProperty(TelemetryProperty.Accounts.Server);
        serverProperties.GetProperty(TelemetryProperty.Accounts.Id).GetInt32().ShouldBe(server.Id);
        serverProperties.TryGetProperty("name", out _).ShouldBeFalse();
        serverProperties.TryGetProperty("machine_identifier", out _).ShouldBeFalse();
        var connectionProperties = events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.PlexConnectionChanged))
            .GetProperty("properties")
            .GetProperty(TelemetryProperty.Accounts.Connection);
        connectionProperties.GetProperty(TelemetryProperty.Accounts.Protocol).GetString().ShouldBe(connection.Protocol);
        connectionProperties.TryGetProperty("address", out _).ShouldBeFalse();
        connectionProperties.TryGetProperty("port", out _).ShouldBeFalse();
        connectionProperties.TryGetProperty("url", out _).ShouldBeFalse();
        var folderProperties = events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.FolderPathChanged))
            .GetProperty("properties");
        folderProperties.GetProperty(TelemetryProperty.FolderId).GetInt32().ShouldBe(folder.Id);
        folderProperties.TryGetProperty("display_name", out _).ShouldBeFalse();
        folderProperties.TryGetProperty("directory_path", out _).ShouldBeFalse();
        var destination = events
            .Single(item => item.GetProperty("event").GetString() == nameof(TelemetryEvent.PlexLibraryChanged))
            .GetProperty("properties");
        destination.GetProperty(TelemetryProperty.Libraries.DefaultDestinationId).GetInt32().ShouldBe(folder.Id);
        destination.TryGetProperty("default_destination", out _).ShouldBeFalse();
        var error = events
            .Single(item => item.GetProperty("event").GetString() == TelemetryProtocol.ExceptionEvent)
            .GetProperty("properties");
        error.GetProperty(TelemetryProtocol.TraceId).GetString().ShouldBe(activity.TraceId.ToHexString());
        error.GetProperty(TelemetryProtocol.SpanId).GetString().ShouldBe(activity.SpanId.ToHexString());
        error.GetProperty(TelemetryProtocol.SessionId).GetString().ShouldBe(session);
        error.GetProperty(TelemetryProperty.Stage).GetString().ShouldBe(nameof(TelemetryActivity.Download));
        error.GetProperty("retry_count").GetInt32().ShouldBe(2);
        error.GetProperty("caller_file").GetString().ShouldBe("TelemetryNativeCapture.UnitTests.cs");
        error
            .GetProperty("caller_member")
            .GetString()
            .ShouldBe(nameof(ShouldExportNativeSettingsProfilesAndOriginalExceptionChains_WhenTelemetryIsConfigured));
        error.GetProperty("caller_line").GetInt32().ShouldBeGreaterThan(0);
        error.GetProperty(TelemetryProperty.HttpStatusCode).GetInt32().ShouldBe(503);
        error.GetProperty(TelemetryProperty.HResult).GetInt32().ShouldBe(exception.HResult);
        error
            .GetProperty(TelemetryProperty.HttpRequestError)
            .GetString()
            .ShouldBe(nameof(HttpRequestError.ConnectionError));
        error
            .GetProperty(TelemetryProperty.SocketError)
            .GetString()
            .ShouldBe(nameof(System.Net.Sockets.SocketError.ConnectionRefused));
        error.GetProperty(TelemetryProperty.JsonLine).GetInt64().ShouldBe(0L);
        error.GetProperty(TelemetryProperty.JsonBytePosition).GetInt64().ShouldBe(37L);
        error.GetProperty(TelemetryProtocol.ExceptionType).GetString().ShouldBe(typeof(AggregateException).FullName);
        var exceptions = error.GetProperty(TelemetryProtocol.ExceptionList).EnumerateArray().ToArray();
        exceptions
            .Select(item => item.GetProperty("type").GetString())
            .ShouldContain(typeof(InvalidOperationException).FullName);
        exceptions.Select(item => item.GetProperty("type").GetString()).ShouldContain(typeof(IOException).FullName);
        exceptions
            .Select(item => item.GetProperty("type").GetString())
            .ShouldContain(typeof(HttpRequestException).FullName);
        foreach (var item in exceptions)
            item.GetProperty("value").GetString().ShouldBe(item.GetProperty("type").GetString());
        var cause = exceptions.Single(item =>
            item.GetProperty("type").GetString() == typeof(InvalidOperationException).FullName
        );
        cause.GetProperty("mechanism").GetProperty("type").GetString().ShouldBe("chained");
        cause.GetProperty("stacktrace").GetProperty("type").GetString().ShouldBe("raw");
        var frames = cause.GetProperty("stacktrace").GetProperty("frames").EnumerateArray().ToArray();
        var sourceFrame = frames.Single(frame => frame.GetProperty("function").GetString() == nameof(CreateException));
        sourceFrame.GetProperty("in_app").GetBoolean().ShouldBeTrue();
        sourceFrame.GetProperty("platform").GetString().ShouldBe("custom");
        sourceFrame.GetProperty("lang").GetString().ShouldBe("dotnet");
        var formatFrames = exceptions
            .Single(item => item.GetProperty("type").GetString() == typeof(FormatException).FullName)
            .GetProperty("stacktrace")
            .GetProperty("frames")
            .EnumerateArray()
            .ToArray();
        formatFrames.ShouldContain(frame =>
            !frame.GetProperty("in_app").GetBoolean()
            && frame.GetProperty("module").GetString()!.StartsWith("System.", StringComparison.Ordinal)
        );
        formatFrames.ShouldContain(frame => frame.GetProperty("in_app").GetBoolean());
        sourceFrame.GetProperty("filename").GetString().ShouldBe("TelemetryNativeCapture.UnitTests.cs");
        sourceFrame.GetProperty("lineno").GetInt32().ShouldBeGreaterThan(0);
        var payload = error.GetRawText();
        foreach (
            var sensitive in new[]
            {
                "root-exception-text",
                "inner-exception-text",
                "private-request-text",
                "private-command-text",
                "private-json-text",
                "private-field",
                "private-input-text",
                "$exception_message",
                "$exception_personURL",
                "abs_path",
                "pre_context",
                "context_line",
                "post_context",
            }
        )
            payload.ShouldNotContain(sensitive);
        Mock.Mock<IUserService>().Verify();
    }

    [Test]
    [Arguments(TelemetryEvent.MediaQueryFinished, TelemetryOutcome.Failed, true)]
    [Arguments(TelemetryEvent.MediaQueryFinished, TelemetryOutcome.Failed, false)]
    [Arguments(TelemetryEvent.MediaQueryFinished, TelemetryOutcome.Rejected, true)]
    [Arguments(TelemetryEvent.MediaQueryFinished, TelemetryOutcome.Cancelled, true)]
    [Arguments(TelemetryEvent.DownloadPreviewFinished, TelemetryOutcome.Failed, false)]
    [Arguments(TelemetryEvent.DownloadPreviewFinished, TelemetryOutcome.Rejected, false)]
    [Arguments(TelemetryEvent.DownloadPreviewFinished, TelemetryOutcome.Cancelled, false)]
    public async Task ShouldCaptureOnlyUnexpectedQueryFailures_WhenTheResultIsConsumed(
        TelemetryEvent eventName,
        TelemetryOutcome outcome,
        bool hasSearch
    )
    {
        // Arrange
        SetAppBuildInfo(build =>
        {
            build.TelemetryHost = "https://telemetry.example.test";
            build.TelemetryProjectToken = "phc_test";
        });
        const string identity = "ba407754-d97e-46d8-a848-b723bfab84b1";
        var exception = outcome switch
        {
            TelemetryOutcome.Failed => CreateException(),
            TelemetryOutcome.Cancelled => new OperationCanceledException(),
            _ => null,
        };
        var result = exception is null
            ? Result.Fail("Expected rejection")
            : Result.Fail(new ExceptionalError(exception));
        var operation =
            eventName == TelemetryEvent.MediaQueryFinished
                ? TelemetryActivity.MediaQuery
                : TelemetryActivity.DownloadPreview;
        var emitsBusinessEvent = eventName == TelemetryEvent.DownloadPreviewFinished || hasSearch;
        var events = new List<(string Name, Dictionary<string, object> Properties)>();
        var exceptions = new List<Exception>();
        var user = new Mock<IUserService>(MockBehavior.Strict);
        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(identity).Verifiable(Times.Once());
        var client = new Mock<IPostHogClient>(MockBehavior.Strict);
        client
            .Setup(x =>
                x.Capture(identity, It.IsAny<string>(), It.IsAny<Dictionary<string, object>>(), null, null, null)
            )
            .Callback<string, string, Dictionary<string, object>?, GroupCollection?, object?, DateTimeOffset?>(
                (_, name, properties, _, _, _) => events.Add((name, properties!))
            )
            .Returns(true)
            .Verifiable(Times.Exactly(emitsBusinessEvent ? 2 : 1));
        client
            .Setup(x =>
                x.CaptureException(
                    It.IsAny<Exception>(),
                    identity,
                    It.Is<Dictionary<string, object>>(properties =>
                        (string)properties[TelemetryProperty.Stage] == operation.ToString()
                    ),
                    null,
                    null,
                    null
                )
            )
            .Callback<Exception, string, Dictionary<string, object>?, GroupCollection?, object?, DateTimeOffset?>(
                (captured, _, _, _, _, _) => exceptions.Add(captured)
            )
            .Returns(true)
            .Verifiable(outcome == TelemetryOutcome.Failed ? Times.Once() : Times.Never());
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        using var telemetry = new Telemetry(
            client.Object,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            user.Object,
            source,
            new UserSettings()
        );
        await telemetry.InitializeAsync();
        events.Clear();
        using var activity = new Activity(
            nameof(ShouldCaptureOnlyUnexpectedQueryFailures_WhenTheResultIsConsumed)
        ).Start();

        // Act
        if (eventName == TelemetryEvent.MediaQueryFinished)
        {
            telemetry.MediaQueryFinished(
                new MediaQueryTelemetryDTO { HasQuery = hasSearch, MediaType = PlexMediaType.Movie },
                result.ToResult<PlexMediaStatisticsDTO>()
            );
        }
        else
        {
            telemetry.DownloadPreviewFinished(
                new DownloadPreviewRequest
                {
                    DownloadMedias =
                    [
                        new()
                        {
                            MediaIds = [17],
                            Type = PlexMediaType.Movie,
                            PlexServerId = 2,
                            PlexLibraryId = 3,
                            SelectionKind = null,
                            Qualities =
                            [
                                new()
                                {
                                    MediaId = 17,
                                    DataId = 4,
                                    MediaDataType = PlexMediaType.Movie,
                                    VideoQuality = VideoQuality.FullHD,
                                },
                            ],
                        },
                    ],
                },
                result,
                default
            );
        }

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Exception[] expectedExceptions = outcome == TelemetryOutcome.Failed ? [exception!] : [];
        exceptions.ShouldBe(expectedExceptions);
        events
            .Select(x => (x.Name, Outcome: (string)x.Properties[TelemetryProperty.Outcome]))
            .ShouldBe(emitsBusinessEvent ? new[] { (eventName.ToString(), outcome.ToString()) } : []);
        activity.Status.ShouldBe(
            outcome == TelemetryOutcome.Cancelled ? ActivityStatusCode.Unset : ActivityStatusCode.Error
        );
        user.Verify();
        client.Verify();
    }

    [Test]
    [Arguments(0L, null)]
    [Arguments(99_999_999L, "under_100mb")]
    [Arguments(100_000_000L, "100mb_to_1gb")]
    [Arguments(1_000_000_000L, "1gb_to_5gb")]
    [Arguments(5_000_000_000L, "5gb_plus")]
    public async Task ShouldCorrelateTransfersWithoutExposingPaths_WhenStartingActivities(long size, string? bucket)
    {
        // Arrange
        SetAppBuildInfo(build =>
        {
            build.TelemetryHost = "https://telemetry.example.test";
            build.TelemetryProjectToken = "phc_test";
        });
        const string identity = "39a5654a-3a52-4bb6-9704-a3219144c7e4";
        var downloadTask = FakeData.GetDownloadTaskMovieFile(new Seed(3043)).Generate();
        var user = new Mock<IUserService>(MockBehavior.Strict);
        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(identity).Verifiable(Times.Once());
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        using var listener = new ActivityListener();
        listener.ShouldListenTo = source.Equals;
        listener.Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        ActivitySource.AddActivityListener(listener);
        using var telemetry = new Telemetry(
            new Mock<IPostHogClient>().Object,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            user.Object,
            source,
            new UserSettings()
        );
        await telemetry.InitializeAsync();

        // Act
        downloadTask.DataTotal = size;
        using var job = source.StartActivity("Download");
        telemetry.SetDownloadJobContext(downloadTask, PlexDownloadClientType.Direct);
        job.ShouldNotBeNull().GetTagItem(TelemetryProperty.Downloads.FileSizeBucket).ShouldBe(bucket);
        using (var attempt = telemetry.StartDirectDownloadAttempt(downloadTask, 1, 2, 2, 0))
        {
            telemetry.CompleteDownloadAttempt(attempt, 12.5, 1024, 45);
            attempt.ShouldNotBeNull().GetTagItem(TelemetryProperty.Downloads.FirstProgressMilliseconds).ShouldBe(12.5);
            attempt.GetTagItem(TelemetryProperty.Downloads.TransferredBytes).ShouldBe(1024L);
            attempt.GetTagItem(TelemetryProperty.Downloads.TransferDurationMilliseconds).ShouldBe(45d);
        }
        using (var attempt = telemetry.StartDashDownloadAttempt(downloadTask, 0))
        {
            telemetry.CompleteDownloadAttempt(attempt, null, 0, 0);
            attempt.ShouldNotBeNull().GetTagItem(TelemetryProperty.Downloads.FirstProgressMilliseconds).ShouldBeNull();
            attempt.GetTagItem(TelemetryProperty.Downloads.TransferredBytes).ShouldBe(0L);
        }
        using var activity = telemetry.StartMoveDownloadFile(downloadTask, false, TelemetryRetentionReason.Destination);

        // Assert
        activity.ShouldNotBeNull().GetTagItem("source_path").ShouldBeNull();
        activity.GetTagItem("destination_path").ShouldBeNull();
        activity.GetTagItem("file_name").ShouldBeNull();
        activity.GetTagItem(TelemetryProperty.Downloads.DataTotal).ShouldBe(downloadTask.DataTotal);
        activity.GetTagItem(TelemetryProperty.TaskId).ShouldBe(downloadTask.Id);
        user.Verify();
    }

    [Test]
    public async Task ShouldPreserveTheOriginalCallSite_WhenAnyTryOverloadCatchesAnException()
    {
        // Arrange
        var failure = new IOException("Directory unavailable");

        // Act
        ResultBase[] results =
        [
            Result.Try((Action)(() => throw failure)),
            await Result.Try(() => Task.FromException(failure)),
            await Result.Try(() => ValueTask.FromException(failure)),
            Result.Try((Func<int>)(() => throw failure)),
            await Result.Try(() => Task.FromException<int>(failure)),
            await Result.Try(() => ValueTask.FromException<int>(failure)),
            Result.Try((Func<Result>)(() => throw failure)),
            await Result.Try(() => Task.FromException<Result>(failure)),
            await Result.Try(() => ValueTask.FromException<Result>(failure)),
            Result.Try((Func<Result<int>>)(() => throw failure)),
            await Result.Try(() => Task.FromException<Result<int>>(failure)),
            await Result.Try(() => ValueTask.FromException<Result<int>>(failure)),
        ];

        // Assert
        var previousLine = 0;
        foreach (var result in results)
        {
            result.IsFailed.ShouldBeTrue();
            var error = result.Errors.Single().ShouldBeOfType<ExceptionalError>();
            error.Exception.ShouldBeSameAs(failure);
            error.Metadata.ShouldBeEmpty();
            var caller = error.Caller;
            caller.File.ShouldBe("TelemetryNativeCapture.UnitTests.cs");
            caller.Member.ShouldBe(nameof(ShouldPreserveTheOriginalCallSite_WhenAnyTryOverloadCatchesAnException));
            caller.Line.ShouldBeGreaterThan(previousLine);
            previousLine = caller.Line;
        }
    }

    [Test]
    public void ShouldKeepTheInnerTryLocation_WhenCustomHandlersNestAndForwardResults()
    {
        // Arrange
        var original = new IOException("Write failed");
        var secondary = new InvalidOperationException("Cleanup failed");
        var first = Result.Try((Action)(() => throw original), WrapFailure);
        var inner = first.Errors.Single().ShouldBeOfType<ExceptionalError>();
        var originalCaller = inner.Caller;
        var independent = new ExceptionalError(new IOException("Earlier failure"));
        var independentCaller = independent.Caller;

        // Act
        var forwarded = Result.Try((Action)(() => throw secondary), ex =>
            new ExceptionalError(ex).CausedBy(inner).CausedBy(independent)
        );
        var converted = Result.Try(() => forwarded.ToResult<int>()).ToResult();

        // Assert
        converted.IsFailed.ShouldBeTrue();
        var outer = converted.Errors.Single().ShouldBeOfType<ExceptionalError>();
        outer.Exception.ShouldBeSameAs(secondary);
        outer.Caller.Line.ShouldBeGreaterThan(originalCaller.Line);
        outer.Reasons.ShouldBe(new IError[] { inner, independent });
        independent.Caller.ShouldBe(independentCaller);
        inner.Exception.ShouldBeSameAs(original);
        inner.Caller.ShouldBe(originalCaller);
        originalCaller.Member.ShouldBe(nameof(ShouldKeepTheInnerTryLocation_WhenCustomHandlersNestAndForwardResults));
        converted.ToResultDTO().Errors.Single().Reasons.ShouldAllBe(reason => reason.Metadata.Count == 0);
    }

    private static IError WrapFailure(Exception exception) => new ExceptionalError("Wrapped", exception);

    private static Exception CreateException()
    {
        try
        {
            throw new InvalidOperationException(
                "Password=root-exception-text",
                new IOException("Authorization: Basic inner-exception-text")
            );
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }
}
